// <copyright file="ControlV2RemoteActions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using HNMO.Interfaces;

/// <summary>One checked port inside the answer of <c>POST /api/control/v2/connection-check</c>.</summary>
internal sealed record ControlV2PortCheck(string Name, int Port, bool Ok, string BlockedAt, string Detail);

/// <summary>The answer of <c>POST /api/control/v2/connection-check</c>.</summary>
internal sealed record ControlV2ConnectionCheck(
    bool Ok,
    DateTimeOffset CheckedAtUtc,
    string Scope,
    bool Tested,
    string? NotTestedReason,
    string? NotTestedReasonVi,
    ControlV2PortCheck Website,
    ControlV2PortCheck WebGame,
    IReadOnlyList<ControlV2PortCheck> ClientPorts);

/// <summary>What a paired device may do besides starting and stopping: messages, kicking, the start with the computer and a look at the ports.</summary>
internal static class ControlV2RemoteActions
{
    /// <summary>The longest message for the players; the game server cuts longer ones.</summary>
    public const int MaximumMessageLength = 160;

    /// <summary>The longest name of a character.</summary>
    public const int MaximumPlayerNameLength = 10;

    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Reads a text of the request.</summary>
    /// <param name="body">The request.</param>
    /// <param name="name">The name of the property.</param>
    /// <returns>The trimmed text without control characters, or an empty text.</returns>
    public static string ReadText(JsonElement body, string name)
        => body.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? new string((value.GetString() ?? string.Empty).Where(c => !char.IsControl(c)).ToArray()).Trim()
            : string.Empty;

    /// <summary>Sends a request to the admin panel of a season.</summary>
    /// <param name="http">The client.</param>
    /// <param name="baseUrl">The address of the admin panel.</param>
    /// <param name="action">The action, the last part of the path.</param>
    /// <param name="body">The request.</param>
    /// <param name="token">The token of the host.</param>
    /// <param name="logger">The logger.</param>
    /// <returns>The answer; <see langword="null"/>, if the season didn't do it.</returns>
    public static async Task<JsonElement?> CallSeasonAsync(HttpClient http, string baseUrl, string action, object body, string token, ILogger logger)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl.TrimEnd('/')}/api/internal/host-window/{action}")
            {
                Content = JsonContent.Create(body, body.GetType()),
            };
            if (token.Length > 0)
            {
                request.Headers.TryAddWithoutValidation(HostSetupSecret.HeaderName, token);
            }

            // Not the caller's own cancellation: a device which hangs up mustn't leave the action done in half of the seasons.
            using var timeout = new CancellationTokenSource(CallTimeout);
            using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<JsonElement>(timeout.Token).ConfigureAwait(false)
                : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException or JsonException)
        {
            logger.LogWarning(ex, "The action {Action} of a paired device failed.", action);
            return null;
        }
    }

    /// <summary>Looks whether the ports for the players answer on this computer.</summary>
    /// <param name="external">Whether the caller asked for a look from the internet, which only the page of the host profile does.</param>
    /// <param name="webPort">The port of the website and the web game.</param>
    /// <param name="seasons">The name and the port of every season which is switched on.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    public static async Task<ControlV2ConnectionCheck> CheckConnectionAsync(bool external, int webPort, IEnumerable<(string Name, int Port)> seasons, CancellationToken cancellationToken)
    {
        async Task<ControlV2PortCheck> CheckAsync(string name, int port)
        {
            if (external)
            {
                return new(name, port, false, "unknown", "Not tested from the internet.");
            }

            var answers = await AnswersAsync(port, cancellationToken).ConfigureAwait(false);
            return new(name, port, answers, answers ? "none" : "closed", answers ? "Answers on the host computer." : "Nothing answers on the host computer.");
        }

        var ports = seasons.ToList();
        var web = CheckAsync("Website", webPort);
        var clients = await Task.WhenAll(ports.Select(s => CheckAsync(s.Name, s.Port))).ConfigureAwait(false);
        var website = await web.ConfigureAwait(false);
        return new(
            website.Ok && clients.All(c => c.Ok),
            DateTimeOffset.UtcNow,
            external ? "external" : "local",
            !external,
            external ? "Open the host profile page of the admin panel and press \"Check from the internet\"." : null,
            external ? "Hãy mở trang Hồ sơ máy chủ trong trang quản trị rồi bấm \"Kiểm tra từ Internet\"." : null,
            website,
            website with { Name = "Web game" },
            clients);
    }

    private static async Task<bool> AnswersAsync(int port, CancellationToken cancellationToken)
    {
        if (port is < 1 or > 65535)
        {
            return false;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        using var client = new TcpClient(AddressFamily.InterNetwork);
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, port, timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is SocketException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return false;
        }
    }
}

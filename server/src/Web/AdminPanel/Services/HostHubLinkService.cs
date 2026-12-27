// <copyright file="HostHubLinkService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Result returned by <see cref="IHostHubLinkService.StartLinkAsync"/>.</summary>
/// <param name="Ok">Whether the PKCE sign-in session started cleanly.</param>
/// <param name="SessionId">Local Bridge session ID for polling.</param>
/// <param name="StartUrl">Same-origin Hub sign-in URL to open in a browser.</param>
/// <param name="PollIntervalSeconds">Minimum recommended polling interval in seconds.</param>
/// <param name="Error">Optional failure detail.</param>
public sealed record HostHubLinkStartResult(
    bool Ok,
    string? SessionId,
    string? StartUrl,
    int PollIntervalSeconds,
    string? Error);

/// <summary>Result returned by <see cref="IHostHubLinkService.PollLinkAsync"/>.</summary>
/// <param name="Status">Session state (<c>pending</c>, <c>linked</c>, <c>invalid</c>, <c>expired</c>, or <c>error</c>).</param>
/// <param name="RetryAfterSeconds">Requested cooldown before the next poll attempt.</param>
/// <param name="LinkStatus">Verified link status once <c>linked</c>.</param>
/// <param name="Error">Optional error detail.</param>
public sealed record HostHubLinkPollResult(
    string Status,
    int RetryAfterSeconds,
    HostHubLinkStatus? LinkStatus,
    string? Error);

/// <summary>Result returned by <see cref="IHostHubLinkService.UnlinkAsync"/>.</summary>
/// <param name="Ok">Whether the local link state was cleared cleanly.</param>
/// <param name="Error">Optional warning/error message.</param>
public sealed record HostHubLinkUnlinkResult(bool Ok, string? Error);

/// <summary>
/// AdminPanel-side coordinator for inspecting offline HNMO Hub account link status and driving
/// Bridge localhost <c>/api/control/hub-link/*</c> operations on the host computer.
/// </summary>
public interface IHostHubLinkService
{
    /// <summary>Returns offline-verified status directly from local Hub state without network calls.</summary>
    /// <returns>Verified <see cref="HostHubLinkStatus"/> containing no secrets.</returns>
    HostHubLinkStatus GetOfflineStatus();

    /// <summary>Queries Bridge localhost status (or falls back to offline local verification).</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The verified <see cref="HostHubLinkStatus"/>.</returns>
    Task<HostHubLinkStatus> GetStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>Starts a PKCE S256 sign-in flow with HNMO Hub via Bridge.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Start result with clickable <c>StartUrl</c> and <c>SessionId</c>.</returns>
    Task<HostHubLinkStartResult> StartLinkAsync(CancellationToken cancellationToken = default);

    /// <summary>Polls an active PKCE sign-in session via Bridge.</summary>
    /// <param name="sessionId">Active session identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Current poll status.</returns>
    Task<HostHubLinkPollResult> PollLinkAsync(string sessionId, CancellationToken cancellationToken = default);

    /// <summary>Unlinks the folder locally (and best-effort on Hub) without stopping running realms.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Unlink outcome.</returns>
    Task<HostHubLinkUnlinkResult> UnlinkAsync(CancellationToken cancellationToken = default);
}

/// <inheritdoc />
public sealed class HostHubLinkService : IHostHubLinkService
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);
    private readonly ILogger<HostHubLinkService> _logger;

    /// <summary>Initializes a new instance of the <see cref="HostHubLinkService"/> class.</summary>
    public HostHubLinkService()
        : this(null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="HostHubLinkService"/> class.</summary>
    /// <param name="logger">Optional logger for transport and protocol errors.</param>
    public HostHubLinkService(ILogger<HostHubLinkService>? logger)
    {
        this._logger = logger ?? NullLogger<HostHubLinkService>.Instance;
    }

    /// <inheritdoc />
    public HostHubLinkStatus GetOfflineStatus() => DeveloperHub.IsHostLinkedToHub();

    /// <inheritdoc />
    public async Task<HostHubLinkStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        if (!TryGetBridgeEndpoint(out var port, out var token))
        {
            return this.GetOfflineStatus();
        }

        try
        {
            using var http = new HttpClient { Timeout = RequestTimeout };
            using var req = CreateBridgeRequest(HttpMethod.Get, port, token, "/api/control/hub-link/status");
            using var resp = await http.SendAsync(req, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return this.GetOfflineStatus();
            }

            await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            return ParseStatus(doc.RootElement);
        }
        catch
        {
            return this.GetOfflineStatus();
        }
    }

    /// <inheritdoc />
    public async Task<HostHubLinkStartResult> StartLinkAsync(CancellationToken cancellationToken = default)
    {
        if (!TryGetBridgeEndpoint(out var port, out var token))
        {
            return new HostHubLinkStartResult(
                false,
                null,
                null,
                5,
                L("Launcher control service is not reachable from this panel.", "Không thể kết nối dịch vụ điều khiển launcher."));
        }

        try
        {
            using var http = new HttpClient { Timeout = RequestTimeout };
            using var req = CreateBridgeRequest(HttpMethod.Post, port, token, "/api/control/hub-link/start");
            using var resp = await http.SendAsync(req, cancellationToken).ConfigureAwait(false);
            await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = doc.RootElement;
            if (!resp.IsSuccessStatusCode)
            {
                return new HostHubLinkStartResult(false, null, null, 5, GetString(root, "error") ?? L("Unable to start HNMO Hub sign-in.", "Không thể bắt đầu đăng nhập HNMO Hub."));
            }

            return new HostHubLinkStartResult(
                true,
                GetString(root, "sessionId"),
                GetString(root, "startUrl"),
                5,
                null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            this._logger.LogWarning(ex, "Failed to start HNMO Hub account link session.");
            return new HostHubLinkStartResult(
                false,
                null,
                null,
                5,
                L("Could not reach HNMO Hub sign-in service. Please try again.", "Không thể kết nối dịch vụ đăng nhập HNMO Hub. Vui lòng thử lại."));
        }
    }

    /// <inheritdoc />
    public async Task<HostHubLinkPollResult> PollLinkAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        if (!TryGetBridgeEndpoint(out var port, out var token))
        {
            return new HostHubLinkPollResult("error", 5, null, L("Launcher control service unavailable.", "Dịch vụ điều khiển launcher không khả dụng."));
        }

        try
        {
            using var http = new HttpClient { Timeout = RequestTimeout };
            using var req = CreateBridgeRequest(HttpMethod.Post, port, token, $"/api/control/hub-link/poll?sessionId={Uri.EscapeDataString(sessionId)}");
            using var resp = await http.SendAsync(req, cancellationToken).ConfigureAwait(false);
            await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = doc.RootElement;
            var status = GetString(root, "status") ?? (resp.IsSuccessStatusCode ? "pending" : "error");
            var retry = root.TryGetProperty("retryAfterSeconds", out var rEl) && rEl.ValueKind == JsonValueKind.Number
                ? Math.Max(1, rEl.GetInt32())
                : 5;
            var error = string.Equals(status, "refused", StringComparison.OrdinalIgnoreCase)
                ? L("The HNMO Hub link request was refused. Please try again.", "Yêu cầu liên kết HNMO Hub đã bị từ chối. Hãy thử lại.")
                : GetString(root, "error");
            var linkStatus = string.Equals(status, "linked", StringComparison.OrdinalIgnoreCase)
                ? ParseStatus(root)
                : null;
            return new HostHubLinkPollResult(status, retry, linkStatus, error);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            this._logger.LogWarning(ex, "Failed to poll HNMO Hub account link session.");
            return new HostHubLinkPollResult(
                "error",
                5,
                null,
                L("Could not check HNMO Hub sign-in status. Please try again.", "Không thể kiểm tra trạng thái đăng nhập HNMO Hub. Vui lòng thử lại."));
        }
    }

    /// <inheritdoc />
    public async Task<HostHubLinkUnlinkResult> UnlinkAsync(CancellationToken cancellationToken = default)
    {
        if (!TryGetBridgeEndpoint(out var port, out var token))
        {
            DeveloperHub.ClearHostAccountLink();
            return new HostHubLinkUnlinkResult(true, null);
        }

        try
        {
            using var http = new HttpClient { Timeout = RequestTimeout };
            using var req = CreateBridgeRequest(HttpMethod.Post, port, token, "/api/control/hub-link/unlink");
            using var resp = await http.SendAsync(req, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                DeveloperHub.ClearHostAccountLink();
            }

            return new HostHubLinkUnlinkResult(true, null);
        }
        catch
        {
            DeveloperHub.ClearHostAccountLink();
            return new HostHubLinkUnlinkResult(true, null);
        }
    }

    private static bool TryGetBridgeEndpoint(out int port, out string token)
    {
        port = 0;
        token = Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN") ?? string.Empty;
        return int.TryParse(Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName), out port)
               && port is >= 1 and <= 65535
               && !string.IsNullOrWhiteSpace(token);
    }

    private static HttpRequestMessage CreateBridgeRequest(HttpMethod method, int port, string token, string relativeUrl)
    {
        var req = new HttpRequestMessage(method, $"http://127.0.0.1:{port}{relativeUrl}");
        req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", token);
        return req;
    }

    private static HostHubLinkStatus ParseStatus(JsonElement root)
    {
        var isLinked = root.TryGetProperty("isLinked", out var lEl) && lEl.ValueKind == JsonValueKind.True;
        var maskedEmail = GetString(root, "maskedEmail");
        var accountId = GetString(root, "accountId");
        var reason = GetString(root, "reason") ?? (isLinked ? "Valid" : "Not linked");
        DateTimeOffset? linkedAtUtc = root.TryGetProperty("linkedAtUtc", out var dEl)
            && dEl.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(dEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? parsed
            : null;

        var methods = new System.Collections.Generic.List<string>();
        if (root.TryGetProperty("authMethods", out var arrEl) && arrEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arrEl.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } m)
                {
                    methods.Add(m);
                }
            }
        }

        return new HostHubLinkStatus(isLinked, maskedEmail, accountId, methods, linkedAtUtc, reason);
    }

    private static string? GetString(JsonElement root, string name)
        => root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;

    private static string L(string en, string vi)
        => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;
}

// <copyright file="RunningSeasons.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Startup;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using HNMO.Interfaces;

/// <summary>
/// Asks the folder's web program which seasons run and take players now. The web program goes a browser's way every few
/// seconds (the season's server list, then the greeting of every game server); its answer is for this computer only.
/// A season which is switched on, but was refused, has crashed or was stopped, isn't in it.
/// </summary>
internal static class RunningSeasons
{
    /// <summary>An older answer says nothing about now (the web program's checks hang).</summary>
    internal static readonly TimeSpan MaximumAge = TimeSpan.FromMinutes(5);

    // Never through a proxy: it's this computer.
    private static readonly HttpClient DefaultClient = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(10),
        MaxResponseContentBufferSize = 1024 * 1024,
    };

    /// <summary>Reads the seasons which run now.</summary>
    /// <param name="settings">The host settings, for the web port when the launcher didn't pass it.</param>
    /// <param name="client">Optional <see cref="HttpClient"/> for tests.</param>
    /// <param name="cancellationToken">Ends the request.</param>
    /// <returns>The keys of the seasons which run; <c>null</c>, when it isn't known.</returns>
    public static async Task<IReadOnlySet<string>?> ReadAsync(HostSettings settings, HttpClient? client, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await (client ?? DefaultClient).GetAsync(AddressFor(settings), cancellationToken).ConfigureAwait(false);

            // 503 has the same answer: at least one season which is switched on doesn't run.
            if (response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.ServiceUnavailable))
            {
                return null;
            }

            return Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false), DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    /// <summary>Gets the seasons which run from the web program's answer.</summary>
    /// <param name="json">The answer.</param>
    /// <param name="utcNow">The time now (UTC).</param>
    /// <returns>The keys of the seasons which run; <c>null</c>, when the answer doesn't say it (damaged, too old, not checked yet).</returns>
    internal static IReadOnlySet<string>? Parse(string json, DateTime utcNow)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("lastRoundUtc", out var lastRound)
                || lastRound.ValueKind != JsonValueKind.String
                || !lastRound.TryGetDateTime(out var checkedAt)
                || utcNow - checkedAt.ToUniversalTime() > MaximumAge
                || !root.TryGetProperty("realms", out var realms)
                || realms.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var running = new HashSet<string>(StringComparer.Ordinal);
            foreach (var realm in realms.EnumerateArray())
            {
                if (realm.ValueKind != JsonValueKind.Object
                    || !realm.TryGetProperty("realm", out var key)
                    || key.ValueKind != JsonValueKind.String
                    || !realm.TryGetProperty("webReady", out var ready)
                    || ready.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    return null;
                }

                if (ready.GetBoolean() && HnmoSeasonInstance.TryParse(key.GetString(), out var season))
                {
                    running.Add(season);
                }
            }

            return running;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Uri AddressFor(HostSettings settings)
    {
        var port = int.TryParse(Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName), NumberStyles.None, CultureInfo.InvariantCulture, out var launcherPort)
            && launcherPort is >= 1 and <= 65535
                ? launcherPort
                : settings.WebPort;
        return new Uri(string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{(port is >= 1 and <= 65535 ? port : 8080)}/api/readiness"));
    }
}

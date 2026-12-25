// <copyright file="RealmPanelStates.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Net.Http;
using System.Text.Json;
using HNMO.Interfaces;

/// <summary>
/// What a season does right now, as the launcher sees it. A season that is switched on isn't always running yet: its
/// admin panel can't be opened before it is up.
/// </summary>
/// <param name="Season">The season.</param>
/// <param name="State">The launcher's state: ready, starting, restarting, stopped, failed or off.</param>
/// <param name="ElapsedSeconds">How long it has been starting.</param>
/// <param name="Waiting">Whether it is switched on and waits for its turn to start.</param>
public sealed record RealmPanelState(string Season, string State, int? ElapsedSeconds, bool Waiting = false)
{
    /// <summary>After this time the panel can be opened although the season isn't reported as ready, to look for the reason there.</summary>
    internal const int OpenAnywaySeconds = 300;

    /// <summary>Gets a value indicating whether the season's admin panel can be opened.</summary>
    public bool CanOpen => CanOpenPanel(this.State, this.ElapsedSeconds);

    /// <summary>Gets a value indicating whether the season is on its way up.</summary>
    public bool IsComingUp => this.Waiting || this.State is "starting" or "restarting";

    /// <summary>Returns whether the admin panel of a season in this state can be opened.</summary>
    /// <param name="state">The state.</param>
    /// <param name="elapsedSeconds">How long it has been starting.</param>
    /// <returns><c>true</c> if it can be opened.</returns>
    public static bool CanOpenPanel(string state, int? elapsedSeconds) =>
        state == "ready" || (state == "starting" && elapsedSeconds >= OpenAnywaySeconds);
}

/// <summary>
/// Asks the launcher for the states of the seasons, for the links to the other admin panels.
/// </summary>
public static class RealmPanelStates
{
    /// <summary>Raised when the host switched seasons on or off in this panel.</summary>
    public static event Action? Changed;

    /// <summary>Tells the season links that the switches changed.</summary>
    public static void NotifyChanged() => Changed?.Invoke();

    /// <summary>Gets the states.</summary>
    /// <returns>The states by season; <c>null</c> without a launcher or an answer, the links stay as they are then.</returns>
    public static async Task<IReadOnlyDictionary<string, RealmPanelState>?> GetAsync()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName), out var launcherPort)
            || launcherPort is < 1 or > 65535)
        {
            return null;
        }

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{Uri.UriSchemeHttp}://127.0.0.1:{launcherPort}/api/control/status");
            if (Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN") is { Length: > 0 } hostToken)
            {
                request.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", hostToken);
            }

            using var response = await http.SendAsync(request).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("realmStatuses", out var realms)
                || realms.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var result = new Dictionary<string, RealmPanelState>(StringComparer.OrdinalIgnoreCase);
            foreach (var realm in realms.EnumerateArray())
            {
                if (realm.TryGetProperty("season", out var season) && season.GetString() is { Length: > 0 } key
                    && realm.TryGetProperty("state", out var state) && state.GetString() is { Length: > 0 } text)
                {
                    int? elapsed = realm.TryGetProperty("elapsedSeconds", out var seconds) && seconds.ValueKind == JsonValueKind.Number ? seconds.GetInt32() : null;
                    result[key] = new RealmPanelState(key, text, elapsed, realm.TryGetProperty("waiting", out var waiting) && waiting.ValueKind == JsonValueKind.True);
                }
            }

            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}

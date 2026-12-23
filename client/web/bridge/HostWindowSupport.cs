// <copyright file="HostWindowSupport.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using HNMO.Integrity;
using HNMO.Interfaces;

/// <summary>Request body of <c>POST /api/control/host-window/realm-enabled</c> (host window "Starts with HNMO" switch).</summary>
internal sealed record HostWindowRealmEnabledDto(string? Season, bool Enabled);

/// <summary>One realm's "Starts with HNMO" switch as the host window shows it.</summary>
/// <param name="Season">Canonical realm key (s6, s9, classic, arena).</param>
/// <param name="Enabled">Whether the realm is enabled in the host settings (starts with HNMO).</param>
/// <param name="CanToggle">Whether flipping the switch would pass the same checks the admin panel runs.</param>
/// <param name="ReasonKey">Why the switch can't be flipped (empty when it can).</param>
/// <param name="ReasonEn">English reason text.</param>
/// <param name="ReasonVi">Vietnamese reason text.</param>
internal sealed record HostWindowRealmSwitch(string Season, bool Enabled, bool CanToggle, string? ReasonKey, string? ReasonEn, string? ReasonVi);

/// <summary>Outcome of evaluating or applying a realm switch change.</summary>
internal sealed record HostWindowRealmSwitchDecision(bool Allowed, int StatusCode, string? ReasonKey, string? ReasonEn, string? ReasonVi);

/// <summary>One address of an active network card, as input for the "Home network" address of the host window.</summary>
/// <param name="Address">The card's address.</param>
/// <param name="Type">The kind of card.</param>
/// <param name="HasGateway">Whether the card has an IPv4 default gateway (a router).</param>
internal sealed record HomeNetworkCandidate(IPAddress Address, NetworkInterfaceType Type, bool HasGateway);

/// <summary>
/// Host window (tray) support: the per-realm "Starts with HNMO" switch, checked with exactly the admin panel's Seasons
/// page rules (Data_S9 present, <see cref="HostSettingsValidator.ValidateRealmCombination(HostSettings, bool)"/> with the
/// Hub link, <see cref="ISeasonAdmissionService.EvaluateSave"/>, then <see cref="HostSettingsValidator.Validate"/>), and a
/// small time cache so the host window summary does not re-walk the save folder or the network cards on every poll.
/// </summary>
internal static class HostWindowSupport
{
    /// <summary>The realms the host window shows a switch for, in display order.</summary>
    internal static readonly string[] SwitchSeasons =
    [
        HnmoSeasonInstance.SeasonSix,
        HnmoSeasonInstance.SeasonNine,
        HnmoSeasonInstance.Classic,
        HnmoSeasonInstance.Arena,
    ];

    private static readonly ConcurrentDictionary<string, (DateTimeOffset Expires, object? Value)> Cache = new(StringComparer.Ordinal);
    private static readonly SemaphoreSlim SwitchGate = new(1, 1);

    /// <summary>Returns a cached value, or computes and caches it for <paramref name="ttl"/>.</summary>
    /// <typeparam name="T">Value type.</typeparam>
    /// <param name="key">Cache key.</param>
    /// <param name="ttl">How long the value stays fresh.</param>
    /// <param name="factory">Computes the value.</param>
    /// <param name="now">Current time (tests).</param>
    /// <returns>The cached or computed value.</returns>
    internal static T Cached<T>(string key, TimeSpan ttl, Func<T> factory, DateTimeOffset? now = null)
    {
        var at = now ?? DateTimeOffset.UtcNow;
        if (Cache.TryGetValue(key, out var entry) && entry.Expires > at && entry.Value is T hit)
        {
            return hit;
        }

        var value = factory();
        Cache[key] = (at + ttl, value);
        return value;
    }

    /// <summary>Drops every cached value (tests, and after a change the host made).</summary>
    internal static void ClearCache() => Cache.Clear();

    /// <summary>Reads the addresses of all active network cards; a card which can't be read is left out.</summary>
    /// <param name="interfaces">The network cards.</param>
    /// <returns>The candidates, in the order Windows or Linux lists them.</returns>
    internal static List<HomeNetworkCandidate> ReadHomeNetworkCandidates(IEnumerable<NetworkInterface> interfaces)
    {
        var candidates = new List<HomeNetworkCandidate>();
        foreach (var card in interfaces)
        {
            try
            {
                if (card.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }

                var type = card.NetworkInterfaceType;
                var properties = card.GetIPProperties();
                var hasGateway = properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                candidates.AddRange(properties.UnicastAddresses.Select(a => new HomeNetworkCandidate(a.Address, type, hasGateway)).ToList());
            }
            catch (Exception)
            {
                // A card can disappear or refuse while it is read; the other cards still count.
            }
        }

        return candidates;
    }

    /// <summary>
    /// Picks the address players in the same home can reach: never loopback, link-local, Tailscale or a tunnel; a card with
    /// a router first (virtual switches have none), then Ethernet/Wi-Fi, then private addresses. A public address on the
    /// network card (VPS) is allowed.
    /// </summary>
    /// <param name="candidates">The addresses of the active cards.</param>
    /// <returns>The address, or <c>null</c> when none is suitable.</returns>
    internal static IPAddress? ChooseHomeNetworkAddress(IEnumerable<HomeNetworkCandidate> candidates) => candidates
        .Where(c => c.Address.AddressFamily == AddressFamily.InterNetwork
            && !IPAddress.IsLoopback(c.Address)
            && !c.Address.Equals(IPAddress.Any)
            && c.Address.GetAddressBytes() is not [169, 254, ..]
            && !HNMO.Web.TailscaleHelper.IsTailscaleIpv4(c.Address)
            && c.Type is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp))
        .OrderByDescending(c => c.HasGateway)
        .ThenByDescending(c => c.Type is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet
            or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.Wireless80211)
        .ThenByDescending(c => c.Address.GetAddressBytes() is [10, ..] or [172, >= 16 and <= 31, ..] or [192, 168, ..])
        .FirstOrDefault()?.Address;

    /// <summary>Gets whether <paramref name="season"/> is enabled in <paramref name="settings"/>.</summary>
    /// <param name="settings">Host settings.</param>
    /// <param name="season">Canonical realm key.</param>
    /// <returns><c>true</c> when enabled.</returns>
    internal static bool IsEnabled(HostSettings settings, string season) => season switch
    {
        HnmoSeasonInstance.SeasonSix => settings.SeasonSixEnabled,
        HnmoSeasonInstance.SeasonNine => settings.SeasonNineEnabled,
        HnmoSeasonInstance.Arena => settings.ArenaEnabled,
        HnmoSeasonInstance.Classic => settings.ClassicEnabled,
        _ => false,
    };

    /// <summary>Builds the "Starts with HNMO" switch list for the summary (no port probing, no writes).</summary>
    /// <param name="current">The live host settings.</param>
    /// <param name="admission">The admission service the launcher uses.</param>
    /// <param name="running">Realms running now.</param>
    /// <param name="seasonNineDataAvailable">Whether Data_S9 ships in this install.</param>
    /// <returns>One switch per realm.</returns>
    internal static IReadOnlyList<HostWindowRealmSwitch> EvaluateSwitches(
        HostSettings current,
        ISeasonAdmissionService admission,
        IReadOnlySet<string> running,
        bool seasonNineDataAvailable,
        IReadOnlySet<string>? unknownProbeSeasons = null)
    {
        var isHubLinked = SafeIsLinked(admission);
        var unknown = unknownProbeSeasons ?? SafeUnknownProbeSeasons(admission, current, isHubLinked);
        var list = new List<HostWindowRealmSwitch>(SwitchSeasons.Length);
        foreach (var season in SwitchSeasons)
        {
            var enabled = IsEnabled(current, season);
            var proposed = WithSwitch(AdmissionCopy(current), season, !enabled);
            var decision = Evaluate(current, proposed, admission, running, seasonNineDataAvailable, isHubLinked, currentlyBoundPorts: null, checkPorts: false, unknownProbeSeasons: unknown);
            list.Add(new HostWindowRealmSwitch(season, enabled, decision.Allowed, decision.ReasonKey, decision.ReasonEn, decision.ReasonVi));
        }

        return list;
    }

    /// <summary>
    /// Checks a proposed switch change with the admin panel's Seasons page rules. Nothing is written.
    /// </summary>
    /// <param name="current">The live host settings.</param>
    /// <param name="proposed">A separate copy of the settings with the switch flipped.</param>
    /// <param name="admission">The admission service the launcher uses.</param>
    /// <param name="running">Realms running now.</param>
    /// <param name="seasonNineDataAvailable">Whether Data_S9 ships in this install.</param>
    /// <param name="isHubLinked">Whether the host folder has a verified Hub link.</param>
    /// <param name="currentlyBoundPorts">Ports HNMO itself holds (not reported as busy).</param>
    /// <param name="checkPorts">Whether to also probe port availability (as the admin panel does when saving).</param>
    /// <param name="unknownProbeSeasons">Optional canonical seasons whose pre-1.0.8 database probe failed.</param>
    /// <returns>The decision.</returns>
    internal static HostWindowRealmSwitchDecision Evaluate(
        HostSettings current,
        HostSettings proposed,
        ISeasonAdmissionService admission,
        IReadOnlySet<string> running,
        bool seasonNineDataAvailable,
        bool isHubLinked,
        IReadOnlySet<int>? currentlyBoundPorts,
        bool checkPorts,
        IReadOnlySet<string>? unknownProbeSeasons = null)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(proposed);
        ArgumentNullException.ThrowIfNull(admission);
        if (proposed.SeasonNineEnabled && !current.SeasonNineEnabled && !seasonNineDataAvailable)
        {
            return new HostWindowRealmSwitchDecision(
                false,
                StatusCodes.Status409Conflict,
                "seasonNineDataMissing",
                "The Season 9 data pack (Data/packs/s9) is not included in this installation, so Season 9 cannot be enabled.",
                "Gói dữ liệu Season 9 (Data/packs/s9) chưa có trong bản cài đặt này nên không thể bật Season 9.");
        }

        if (HostSettingsValidator.ValidateRealmCombination(proposed, isHubLinked).FirstOrDefault() is { } combo)
        {
            if (!isHubLinked
                && combo.Key == SeasonAdmissionRules.HubLinkRequiredErrorKey
                && unknownProbeSeasons is { Count: > 0 }
                && HnmoSeasonInstance.EnabledPlayableSeasons(proposed).Any(s =>
                    unknownProbeSeasons.Contains(s)
                    && (proposed.VerifiedGrandfatheredSeasons is null || !proposed.VerifiedGrandfatheredSeasons.Contains(s))))
            {
                return new HostWindowRealmSwitchDecision(
                    false,
                    StatusCodes.Status409Conflict,
                    SeasonAdmissionRules.GrandfatherProbeFailedErrorKey,
                    SeasonAdmissionRules.GrandfatherProbeFailedMessageEn,
                    SeasonAdmissionRules.GrandfatherProbeFailedMessageVi);
            }

            return new HostWindowRealmSwitchDecision(false, StatusCodes.Status409Conflict, combo.Key, combo.MessageEn, combo.MessageVi);
        }

        var admissionDecision = admission.EvaluateSave(proposed, current, running);
        if (!admissionDecision.Allowed)
        {
            if (!isHubLinked
                && admissionDecision.ReasonKey == SeasonAdmissionRules.HubLinkRequiredErrorKey
                && unknownProbeSeasons is { Count: > 0 }
                && HnmoSeasonInstance.EnabledPlayableSeasons(proposed).Any(s =>
                    unknownProbeSeasons.Contains(s)
                    && (proposed.VerifiedGrandfatheredSeasons is null || !proposed.VerifiedGrandfatheredSeasons.Contains(s))))
            {
                return new HostWindowRealmSwitchDecision(
                    false,
                    StatusCodes.Status409Conflict,
                    SeasonAdmissionRules.GrandfatherProbeFailedErrorKey,
                    SeasonAdmissionRules.GrandfatherProbeFailedMessageEn,
                    SeasonAdmissionRules.GrandfatherProbeFailedMessageVi);
            }

            return new HostWindowRealmSwitchDecision(false, StatusCodes.Status409Conflict, admissionDecision.ReasonKey, admissionDecision.ReasonEn, admissionDecision.ReasonVi);
        }

        if (checkPorts)
        {
            var errorsEn = HostSettingsValidator.Validate(proposed, checkPortAvailability: true, currentlyBoundPorts, isHubLinked, vietnamese: false);
            if (errorsEn.Count > 0)
            {
                // Ask the validator once per language so the host window gets a real Vietnamese reason, not the
                // bridge-culture (English) one twice (#753 review).
                var errorsVi = HostSettingsValidator.Validate(proposed, checkPortAvailability: true, currentlyBoundPorts, isHubLinked, vietnamese: true);
                return new HostWindowRealmSwitchDecision(
                    false,
                    StatusCodes.Status400BadRequest,
                    "settingsInvalid",
                    string.Join(" ", errorsEn),
                    errorsVi.Count > 0 ? string.Join(" ", errorsVi) : string.Join(" ", errorsEn));
            }
        }

        return new HostWindowRealmSwitchDecision(true, StatusCodes.Status200OK, null, null, null);
    }

    /// <summary>
    /// Applies a switch change the way the admin panel's Seasons page saves: same checks, <see cref="HostSettingsStore.Save"/>,
    /// then the launcher's realm sync; the previous settings are written back (and the cache dropped) when the sync
    /// refuses, fails or is cancelled. This relies on the launcher's seasons sync validating before it changes anything
    /// in memory: the rollback restores the file, not a half-applied in-memory state.
    /// </summary>
    /// <param name="settingsPath">Host settings file.</param>
    /// <param name="season">Realm key (any accepted spelling).</param>
    /// <param name="enabled">The wanted state.</param>
    /// <param name="admission">The admission service the launcher uses.</param>
    /// <param name="running">Reads the realms running now; called after the switch lock is taken, so two switch changes
    /// at once never decide on a stale list (#753 review).</param>
    /// <param name="seasonNineDataAvailable">Whether Data_S9 ships in this install.</param>
    /// <param name="sync">Starts/stops realms to match the saved settings (the launcher's seasons sync); <c>null</c> when there is no launcher.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The decision (Allowed = saved and synced).</returns>
    internal static async Task<HostWindowRealmSwitchDecision> ApplyAsync(
        string settingsPath,
        string? season,
        bool enabled,
        ISeasonAdmissionService admission,
        Func<IReadOnlySet<string>> running,
        bool seasonNineDataAvailable,
        Func<CancellationToken, Task<RealmActionOutcome>>? sync,
        CancellationToken cancellationToken)
    {
        if (!HnmoSeasonInstance.TryParse(season, out var normalized) || !SwitchSeasons.Contains(normalized, StringComparer.OrdinalIgnoreCase))
        {
            return new HostWindowRealmSwitchDecision(false, StatusCodes.Status400BadRequest, "unknownRealm", "Unknown realm.", "Realm không hợp lệ.");
        }

        await SwitchGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = HostSettingsStore.TryLoad(settingsPath);

            // More loads of the same file are the proposal and the way back, so every other setting is saved exactly as it was.
            var proposed = HostSettingsStore.TryLoad(settingsPath);
            var previous = HostSettingsStore.TryLoad(settingsPath);
            if (HostSettingsStore.IsUnreadable(settingsPath) || current?.IsOldCopy is true || proposed?.IsOldCopy is true || previous?.IsOldCopy is true)
            {
                return new HostWindowRealmSwitchDecision(false, StatusCodes.Status409Conflict, "settingsUnreadable", HostSettingsUnreadableException.En, HostSettingsUnreadableException.Vi);
            }

            if (current is null || proposed is null || previous is null)
            {
                return new HostWindowRealmSwitchDecision(
                    false,
                    StatusCodes.Status409Conflict,
                    "settingsMissing",
                    "Host settings are not set up yet. Finish setup in the admin panel first.",
                    "Chưa có cài đặt máy chủ. Hãy hoàn tất cài đặt trong trang quản trị trước.");
            }

            if (IsEnabled(current, normalized) == enabled)
            {
                return new HostWindowRealmSwitchDecision(true, StatusCodes.Status200OK, null, null, null);
            }

            WithSwitch(proposed, normalized, enabled);
            var bound = new HashSet<int> { current.WebPort, current.AdminPort, current.ConnectServerPort, current.DatabasePort };
            var decision = Evaluate(current, proposed, admission, running(), seasonNineDataAvailable, SafeIsLinked(admission), bound, checkPorts: true);
            if (!decision.Allowed)
            {
                return decision;
            }

            HostSettingsStore.Save(settingsPath, proposed);
            ClearCache();
            if (sync is null)
            {
                return decision;
            }

            void Rollback()
            {
                HostSettingsStore.Save(settingsPath, previous);
                ClearCache();
            }

            RealmActionOutcome outcome;
            try
            {
                outcome = await sync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Rollback();
                return new HostWindowRealmSwitchDecision(
                    false,
                    StatusCodes.Status503ServiceUnavailable,
                    "syncCancelled",
                    "HNMO is shutting down, so the change was not applied.",
                    "HNMO đang tắt nên thay đổi chưa được áp dụng.");
            }
            catch (Exception ex)
            {
                Rollback();
                return new HostWindowRealmSwitchDecision(false, StatusCodes.Status500InternalServerError, "syncFailed", $"Could not apply the change: {ex.Message}", $"Không thể áp dụng thay đổi: {ex.Message}");
            }

            if (!outcome.Accepted)
            {
                Rollback();
                return new HostWindowRealmSwitchDecision(false, outcome.StatusCode is >= 400 ? outcome.StatusCode : StatusCodes.Status409Conflict, outcome.MessageKey, outcome.MessageEn, outcome.MessageVi);
            }

            return decision;
        }
        finally
        {
            SwitchGate.Release();
        }
    }

    private static HostSettings AdmissionCopy(HostSettings current)
    {
        var copy = current.CloneAdmissionSnapshot();
        copy.WebPort = current.WebPort;
        copy.AdminPort = current.AdminPort;
        copy.ConnectServerPort = current.ConnectServerPort;
        copy.DatabasePort = current.DatabasePort;
        copy.ExtensionData = current.ExtensionData is { } ext ? new Dictionary<string, System.Text.Json.JsonElement>(ext) : null;
        return copy;
    }

    private static HostSettings WithSwitch(HostSettings proposed, string season, bool enabled)
    {
        switch (season)
        {
            case HnmoSeasonInstance.SeasonSix:
                proposed.SeasonSixEnabled = enabled;
                break;
            case HnmoSeasonInstance.SeasonNine:
                proposed.SeasonNineEnabled = enabled;
                break;
            case HnmoSeasonInstance.Arena:
                proposed.ArenaEnabled = enabled;
                break;
            case HnmoSeasonInstance.Classic:
                proposed.ClassicEnabled = enabled;
                break;
        }

        return proposed;
    }

    private static bool SafeIsLinked(ISeasonAdmissionService admission)
    {
        try
        {
            return admission.GetLinkStatus().IsLinked;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException)
        {
            return false;
        }
    }

    private static IReadOnlySet<string>? SafeUnknownProbeSeasons(ISeasonAdmissionService admission, HostSettings current, bool isHubLinked)
    {
        if (isHubLinked)
        {
            return null;
        }

        try
        {
            var unknown = admission.EvaluateBoot(current).UnknownProbeSeasons;
            return unknown is { Count: > 0 } ? unknown : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException)
        {
            return null;
        }
    }
}

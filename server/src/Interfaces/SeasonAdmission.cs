// <copyright file="SeasonAdmission.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Shared constants and limits for HNMO 1.0.8 single-season unlinked vs. Hub-linked all-4-season admission.</summary>
public static class SeasonAdmissionRules
{
    /// <summary>Maximum concurrent playable seasons for an unlinked host.</summary>
    public const int UnlinkedMaxSeasons = 1;

    /// <summary>Maximum concurrent playable seasons for a Hub-linked host.</summary>
    public const int LinkedMaxSeasons = 4;

    /// <summary>Down-reason tag assigned when a secondary realm is skipped due to missing Hub link.</summary>
    public const string HubLinkRequiredDownReason = "hub-link-required";

    /// <summary>Machine-readable error key returned when multi-season play requires linking an HNMO Hub account.</summary>
    public const string HubLinkRequiredErrorKey = "hubLinkRequiredForMultiSeason";

    /// <summary>Down-reason tag assigned when a realm's pre-1.0.8 database probe failed and could not be checked.</summary>
    public const string GrandfatherProbeFailedDownReason = "grandfather-probe-failed";

    /// <summary>Machine-readable error key returned when a realm's pre-1.0.8 database probe failed.</summary>
    public const string GrandfatherProbeFailedErrorKey = "grandfatherProbeFailed";

    /// <summary>Localized English denial/guidance text when unlinked hosts attempt to run multiple seasons.</summary>
    public const string HubLinkRequiredMessageEn =
        "Only 1 season can run without an HNMO Hub account link. Link your free HNMO Hub account to unlock all 4 seasons (Season 6.3, Season 9, Arena, Classic) for free.";

    /// <summary>Localized Vietnamese denial/guidance text when unlinked hosts attempt to run multiple seasons.</summary>
    public const string HubLinkRequiredMessageVi =
        "Chưa liên kết tài khoản HNMO Hub chỉ chạy được tối đa 1 season. Hãy liên kết tài khoản HNMO Hub miễn phí để mở khóa cả 4 season (Season 6.3, Season 9, Arena, Classic).";

    /// <summary>Down-reason tag assigned when a secondary realm is skipped because the Hub turned several-seasons off.</summary>
    public const string SeveralSeasonsDisabledDownReason = "several-seasons-disabled";

    /// <summary>Machine-readable error key returned when the Hub turned several-seasons off for a linked host.</summary>
    public const string SeveralSeasonsDisabledErrorKey = "severalSeasonsDisabled";

    /// <summary>Localized English guidance when the Hub turned several-seasons off for a host.</summary>
    public const string SeveralSeasonsDisabledMessageEn =
        "Running several seasons at once is turned off for this host by the HNMO Hub.";

    /// <summary>Localized Vietnamese guidance when the Hub turned several-seasons off for a host.</summary>
    public const string SeveralSeasonsDisabledMessageVi =
        "Tính năng chạy nhiều season cùng lúc đang bị HNMO Hub tắt cho máy chủ này.";

    /// <summary>Localized English guidance when a realm's database could not be checked during startup.</summary>
    public const string GrandfatherProbeFailedMessageEn =
        "The database for this realm could not be checked. Restart HNMO to check again.";

    /// <summary>Localized Vietnamese guidance when a realm's database could not be checked during startup.</summary>
    public const string GrandfatherProbeFailedMessageVi =
        "Không thể kiểm tra cơ sở dữ liệu của season này. Hãy khởi động lại HNMO để kiểm tra lại.";

    /// <summary>Gets the concurrent playable season cap for the supplied Hub link state.</summary>
    /// <param name="isHubLinked">Whether the host has a verified HNMO Hub link.</param>
    /// <returns><see cref="LinkedMaxSeasons"/> when linked; otherwise <see cref="UnlinkedMaxSeasons"/>.</returns>
    public static int MaxPlayableSeasons(bool isHubLinked) => isHubLinked ? LinkedMaxSeasons : UnlinkedMaxSeasons;

    /// <summary>
    /// Returns whether toggling <paramref name="season"/> on is disabled in UI switches under the effective
    /// multi-season rule (<paramref name="severalSeasonsAllowed"/> overriding <paramref name="isHubLinked"/>).
    /// </summary>
    /// <param name="settings">Live host settings.</param>
    /// <param name="season">Canonical season key.</param>
    /// <param name="isHubLinked">Whether the host folder has a verified HNMO Hub link.</param>
    /// <param name="severalSeasonsAllowed">Optional effective <c>several-seasons</c> flag; defaults to <paramref name="isHubLinked"/>.</param>
    /// <returns><see langword="true"/> when enabling <paramref name="season"/> is disallowed.</returns>
    public static bool IsSeasonSwitchDisabled(
        HostSettings? settings,
        string season,
        bool isHubLinked,
        bool? severalSeasonsAllowed = null)
    {
        var allowSeveral = severalSeasonsAllowed ?? isHubLinked;
        if (settings is null || allowSeveral)
        {
            return false;
        }

        if (!(isHubLinked && severalSeasonsAllowed == false)
            && settings.GrandfatheredMultiSeason
            && settings.VerifiedGrandfatheredSeasons is { Count: > 1 } verified)
        {
            return !verified.Contains(season) && !HnmoSeasonInstance.IsEnabled(settings, season);
        }

        if (season == HnmoSeasonInstance.Arena)
        {
            return !settings.ArenaEnabled;
        }

        return !HnmoSeasonInstance.IsEnabled(settings, season)
            && HnmoSeasonInstance.EnabledPlayableSeasons(settings).Count >= UnlinkedMaxSeasons;
    }
}

/// <summary>Tri-state outcome of probing a realm database for pre-1.0.8 evidence.</summary>
public enum Pre108DatabaseProbeState
{
    /// <summary>The database was checked (or does not exist / lacks schema) and no pre-1.0.8 data was found.</summary>
    NoneFound = 0,

    /// <summary>Verified pre-1.0.8 schema state and character data were found.</summary>
    OldDataFound = 1,

    /// <summary>The database check failed (connection/query/configuration error), so its state is not known.</summary>
    NotKnown = 2,
}

/// <summary>Tri-state pre-1.0.8 database probe result across all checked realms.</summary>
/// <param name="FoundSeasons">Canonical season keys with verified pre-1.0.8 data.</param>
/// <param name="UnknownSeasons">Canonical season keys whose database check failed (not known).</param>
public sealed record Pre108ProbeResult(
    IReadOnlyList<string> FoundSeasons,
    IReadOnlyList<string> UnknownSeasons)
{
    /// <summary>Gets a value indicating whether any realm's database check failed.</summary>
    public bool HasUnknown => this.UnknownSeasons.Count > 0;
}

/// <summary>Detailed result of evaluating or recording the once-only pre-1.0.8 grandfather check.</summary>
/// <param name="GrantedSeasons">Canonical grandfathered seasons admitted for this start.</param>
/// <param name="UnknownSeasons">Canonical seasons whose database check failed on this start.</param>
/// <param name="SealWritten">Whether a permanent seal record now exists on disk.</param>
public sealed record GrandfatherEvaluationResult(
    string[] GrantedSeasons,
    string[] UnknownSeasons,
    bool SealWritten);

/// <summary>Unattended boot admission plan indicating permitted playable realms.</summary>
/// <param name="Decision">The admission decision (allowed or fallback warning reason).</param>
/// <param name="PermittedSeasons">Canonical realm keys permitted to launch on this boot.</param>
/// <param name="UnknownProbeSeasons">Optional canonical realm keys whose pre-1.0.8 database probe failed on this boot.</param>
public sealed record SeasonAdmissionBootPlan(
    SeasonAdmissionDecision Decision,
    IReadOnlySet<string> PermittedSeasons,
    IReadOnlySet<string>? UnknownProbeSeasons = null);

/// <summary>Result of evaluating whether the host is allowed to save or start the configured playable seasons.</summary>
/// <param name="Allowed">Whether the configuration or start request is admitted.</param>
/// <param name="ReasonKey">Stable machine-readable reason key.</param>
/// <param name="ReasonEn">English explanation shown in AdminPanel, logs, and HTTP errors.</param>
/// <param name="ReasonVi">Vietnamese explanation shown in AdminPanel, logs, and HTTP errors.</param>
/// <param name="IsGrandfathered">Whether access was preserved for a grandfathered pre-1.0.8 multi-season host.</param>
/// <param name="EnabledCount">Count of enabled playable seasons (AdminPanel/services background S6.3 counts as 0).</param>
/// <param name="MaxAllowed">Maximum playable seasons allowed under current Hub link state.</param>
/// <param name="LinkStatus">Verified HNMO Hub link status evaluated for this decision.</param>
public sealed record SeasonAdmissionDecision(
    bool Allowed,
    string ReasonKey,
    string ReasonEn,
    string ReasonVi,
    bool IsGrandfathered = false,
    int EnabledCount = 0,
    int MaxAllowed = 1,
    HostHubLinkStatus? LinkStatus = null);

/// <summary>
/// Enforces single-season unlinked vs. Hub-linked all-4-season admission across Launcher, AdminPanel, and Setup Wizard.
/// Only a verified HNMO Hub link receipt (<see cref="HostHubLinkStatus.IsLinked"/>) unlocks more than one concurrent season.
/// AdminPanel and host background services (including background S6.3 when disabled) NEVER count toward the limit.
/// </summary>
public interface ISeasonAdmissionService
{
    /// <summary>Gets the current offline-verified HNMO Hub host link status.</summary>
    /// <returns>The verified link status.</returns>
    HostHubLinkStatus GetLinkStatus();

    /// <summary>Evaluates whether proposed <see cref="HostSettings"/> may be saved.</summary>
    /// <param name="proposed">Proposed settings to save.</param>
    /// <param name="current">Previously persisted settings, if any.</param>
    /// <param name="runningRealms">Currently running realm keys, if any.</param>
    /// <param name="overrideLinkStatus">Optional pre-resolved link status (primarily for tests).</param>
    /// <returns>Deterministic EN/VI admission decision.</returns>
    SeasonAdmissionDecision EvaluateSave(
        HostSettings proposed,
        HostSettings? current,
        IReadOnlySet<string>? runningRealms = null,
        HostHubLinkStatus? overrideLinkStatus = null);

    /// <summary>Evaluates whether starting <paramref name="targetSeason"/> (or all configured realms when null) is admitted.</summary>
    /// <param name="settings">Live host settings.</param>
    /// <param name="targetSeason">Target canonical realm key, or <c>null</c> for full multi-realm start.</param>
    /// <param name="runningRealms">Already running realm keys ("Never stop a running game").</param>
    /// <param name="overrideLinkStatus">Optional pre-resolved link status (primarily for tests).</param>
    /// <returns>Deterministic EN/VI admission decision.</returns>
    SeasonAdmissionDecision EvaluateStart(
        HostSettings settings,
        string? targetSeason = null,
        IReadOnlySet<string>? runningRealms = null,
        HostHubLinkStatus? overrideLinkStatus = null);

    /// <summary>Evaluates unattended cold boot, falling back to primary playable season if unlinked multi-season.</summary>
    /// <param name="settings">Live host settings.</param>
    /// <param name="overrideLinkStatus">Optional pre-resolved link status.</param>
    /// <returns>Boot plan listing the canonical playable seasons allowed to start without mutating disk settings.</returns>
    SeasonAdmissionBootPlan EvaluateBoot(
        HostSettings settings,
        HostHubLinkStatus? overrideLinkStatus = null)
    {
        var decision = this.EvaluateStart(settings, null, null, overrideLinkStatus);
        var permitted = decision.Allowed
            ? new HashSet<string>(HnmoSeasonInstance.EnabledPlayableSeasons(settings), StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return new SeasonAdmissionBootPlan(decision, permitted);
    }
}

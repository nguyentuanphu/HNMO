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

    /// <summary>Localized English denial/guidance text when unlinked hosts attempt to run multiple seasons.</summary>
    public const string HubLinkRequiredMessageEn =
        "Only 1 season can run without an HNMO Hub account link. Link your free HNMO Hub account to unlock all 4 seasons (Season 6.3, Season 9, Arena, Classic) for free.";

    /// <summary>Localized Vietnamese denial/guidance text when unlinked hosts attempt to run multiple seasons.</summary>
    public const string HubLinkRequiredMessageVi =
        "Chưa liên kết tài khoản HNMO Hub chỉ chạy được tối đa 1 season. Hãy liên kết tài khoản HNMO Hub miễn phí để mở khóa cả 4 season (Season 6.3, Season 9, Arena, Classic).";

    /// <summary>Down-reason tag of a realm which waits for the host's sign-in to the HNMO account.</summary>
    public const string HostLoginRequiredDownReason = "host-login-required";

    /// <summary>Error key: the next start waits for the host's sign-in.</summary>
    public const string HostLoginRequiredErrorKey = "hostLoginRequired";

    /// <summary>Error key: until the host's sign-in only one game realm may start.</summary>
    public const string HostLoginOneRealmErrorKey = "hostLoginOneRealm";

    /// <summary>English text for a start which waits for the host's sign-in.</summary>
    public const string HostLoginRequiredMessageEn =
        "The host must sign in to the HNMO account again before the game can start. Open the admin panel and press \"Sign in to renew\". All players and data are safe.";

    /// <summary>Vietnamese text for a start which waits for the host's sign-in.</summary>
    public const string HostLoginRequiredMessageVi =
        "Chủ server cần đăng nhập lại tài khoản HNMO trước khi mở game. Hãy mở trang quản trị và bấm \"Đăng nhập để gia hạn\". Người chơi và dữ liệu vẫn an toàn.";

    /// <summary>English text for a further realm which waits for the host's sign-in.</summary>
    public const string HostLoginOneRealmMessageEn =
        "Only one game realm (Season 6.3, Season 9 or Classic) can start until the host signs in to the HNMO account again. Open the admin panel and press \"Sign in to renew\".";

    /// <summary>Vietnamese text for a further realm which waits for the host's sign-in.</summary>
    public const string HostLoginOneRealmMessageVi =
        "Chỉ mở được một cụm game (Season 6.3, Season 9 hoặc Classic) cho đến khi chủ server đăng nhập lại tài khoản HNMO. Hãy mở trang quản trị và bấm \"Đăng nhập để gia hạn\".";

    /// <summary>Gets the down-reason tag of a refused start.</summary>
    /// <param name="reasonKey">The decision's reason key.</param>
    /// <returns>The tag; the key itself when it has none.</returns>
    public static string DownReasonOf(string reasonKey) => reasonKey switch
    {
        HubLinkRequiredErrorKey => HubLinkRequiredDownReason,
        HostLoginRequiredErrorKey or HostLoginOneRealmErrorKey => HostLoginRequiredDownReason,
        _ => reasonKey,
    };

    /// <summary>Gets a value indicating whether the host's sign-in is what a refused start waits for.</summary>
    /// <param name="reasonKey">The decision's reason key.</param>
    /// <returns><see langword="true"/> for the two host sign-in keys.</returns>
    public static bool IsHostLoginReason(string? reasonKey) => reasonKey is HostLoginRequiredErrorKey or HostLoginOneRealmErrorKey;

    /// <summary>Gets the concurrent playable season cap for the supplied Hub link state.</summary>
    /// <param name="isHubLinked">Whether the host has a verified HNMO Hub link.</param>
    /// <returns><see cref="LinkedMaxSeasons"/> when linked; otherwise <see cref="UnlinkedMaxSeasons"/>.</returns>
    public static int MaxPlayableSeasons(bool isHubLinked) => isHubLinked ? LinkedMaxSeasons : UnlinkedMaxSeasons;
}

/// <summary>Unattended boot admission plan indicating permitted playable realms.</summary>
/// <param name="Decision">The admission decision (allowed or fallback warning reason).</param>
/// <param name="PermittedSeasons">Canonical realm keys permitted to launch on this boot.</param>
public sealed record SeasonAdmissionBootPlan(
    SeasonAdmissionDecision Decision,
    IReadOnlySet<string> PermittedSeasons);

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

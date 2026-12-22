// <copyright file="SeasonAdmissionService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

using System.IO;
using HNMO.Interfaces;

/// <summary>
/// Enforces HNMO 1.0.8 season admission policy backed strictly by offline-verified HNMO Hub host links:
/// <list type="bullet">
///   <item><description>AdminPanel, ConnectServer, PostgreSQL, and background S6.3 (<see cref="HostSettings.SeasonSixEnabled"/> == false) never count as a season.</description></item>
///   <item><description>Unlinked hosts may run any ONE playable season (<c>s6</c>, <c>s9</c>, or <c>classic</c>).</description></item>
///   <item><description>Verified HNMO Hub host link (<see cref="HostHubLinkStatus.IsLinked"/>) unlocks all 4 concurrent seasons (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</description></item>
///   <item><description><c>arena</c> requires <c>classic</c>, or both <c>s6</c> and <c>s9</c>.</description></item>
///   <item><description>Grandfathered multi-season hosts keep running and can re-save without being blocked.</description></item>
/// </list>
/// Paid plans and local admin Google OAuth never bypass this gate.
/// </summary>
public sealed class SeasonAdmissionService : ISeasonAdmissionService
{
    /// <summary>Maximum concurrent playable seasons for an unlinked host.</summary>
    public const int UnlinkedMaxSeasons = SeasonAdmissionRules.UnlinkedMaxSeasons;

    /// <summary>Maximum concurrent playable seasons for a Hub-linked host.</summary>
    public const int LinkedMaxSeasons = SeasonAdmissionRules.LinkedMaxSeasons;

    private readonly string _stateFile;
    private readonly Func<HostHubLinkStatus>? _linkStatusReader;
    private readonly Func<string> _machineIdProvider;
    private readonly Func<string> _legacyMachineIdProvider;
    private readonly Func<string> _folderCodeProvider;
    private readonly TimeProvider _timeProvider;
    private readonly byte[]? _overridePublicKeyPem;
    private readonly Func<HostLoginStatus> _hostLoginReader;

    /// <summary>Initializes a new instance of the <see cref="SeasonAdmissionService"/> class.</summary>
    /// <param name="saveDirectory">Host <c>save</c> directory containing <c>developer-hub.json</c>.</param>
    /// <param name="linkStatusReader">Optional Hub link reader delegate (overrides disk read when provided).</param>
    /// <param name="machineIdProvider">Optional machine ID provider (tests).</param>
    /// <param name="legacyMachineIdProvider">Optional legacy machine ID provider (tests).</param>
    /// <param name="folderCodeProvider">Optional folder code provider (tests).</param>
    /// <param name="timeProvider">Optional clock override (tests).</param>
    /// <param name="hostLoginReader">Optional reader of the host sign-in renewal (tests).</param>
    public SeasonAdmissionService(
        string saveDirectory,
        Func<HostHubLinkStatus>? linkStatusReader = null,
        Func<string>? machineIdProvider = null,
        Func<string>? legacyMachineIdProvider = null,
        Func<string>? folderCodeProvider = null,
        TimeProvider? timeProvider = null,
        Func<HostLoginStatus>? hostLoginReader = null)
        : this(
            saveDirectory,
            linkStatusReader,
            machineIdProvider,
            legacyMachineIdProvider,
            folderCodeProvider,
            timeProvider,
            overridePublicKeyPem: null,
            hostLoginReader)
    {
    }

    private SeasonAdmissionService(
        string saveDirectory,
        Func<HostHubLinkStatus>? linkStatusReader,
        Func<string>? machineIdProvider,
        Func<string>? legacyMachineIdProvider,
        Func<string>? folderCodeProvider,
        TimeProvider? timeProvider,
        byte[]? overridePublicKeyPem,
        Func<HostLoginStatus>? hostLoginReader = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(saveDirectory);

        this._stateFile = Path.Combine(saveDirectory, HubFolderLimits.StateFileName);
        this._linkStatusReader = linkStatusReader;
        this._machineIdProvider = machineIdProvider ?? (() => HostMachineIdentity.MachineId);
        this._legacyMachineIdProvider = legacyMachineIdProvider ?? (() => HostMachineIdentity.LegacyMachineId);
        this._folderCodeProvider = folderCodeProvider ?? (() => FolderIdentity.CodeForSaveDirectory(saveDirectory));
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._overridePublicKeyPem = overridePublicKeyPem;
        this._hostLoginReader = hostLoginReader ?? (() => HostLoginRenewalStore.Read(saveDirectory, this._timeProvider.GetUtcNow()));
    }

    /// <summary>Creates a test instance verifying receipts with an ephemeral Ed25519 public key.</summary>
    /// <param name="saveDirectory">Host <c>save</c> directory.</param>
    /// <param name="overridePublicKeyPem">Test Ed25519 public key PEM.</param>
    /// <param name="linkStatusReader">Optional Hub link reader delegate.</param>
    /// <param name="machineIdProvider">Optional machine ID provider.</param>
    /// <param name="legacyMachineIdProvider">Optional legacy machine ID provider.</param>
    /// <param name="folderCodeProvider">Optional folder code provider.</param>
    /// <param name="timeProvider">Optional clock override.</param>
    /// <returns>Test-configured admission service.</returns>
    internal static SeasonAdmissionService CreateForTests(
        string saveDirectory,
        byte[]? overridePublicKeyPem,
        Func<HostHubLinkStatus>? linkStatusReader = null,
        Func<string>? machineIdProvider = null,
        Func<string>? legacyMachineIdProvider = null,
        Func<string>? folderCodeProvider = null,
        TimeProvider? timeProvider = null)
        => new(
            saveDirectory,
            linkStatusReader,
            machineIdProvider,
            legacyMachineIdProvider,
            folderCodeProvider,
            timeProvider,
            overridePublicKeyPem);

    /// <summary>Evaluates admission directly from explicit state without disk I/O.</summary>
    /// <param name="proposed">Proposed or active settings.</param>
    /// <param name="current">Prior settings for save-time grandfather checks (null on cold start).</param>
    /// <param name="isStart">True when evaluating a realm/all-realm start; false when evaluating settings save.</param>
    /// <param name="targetSeason">Optional target canonical season on start.</param>
    /// <param name="runningRealms">Currently running realm keys.</param>
    /// <param name="linkStatus">Verified Hub link status.</param>
    /// <returns>The admission decision with localized EN/VI reasons.</returns>
    public static SeasonAdmissionDecision EvaluateAdmission(
        HostSettings proposed,
        HostSettings? current,
        bool isStart,
        string? targetSeason,
        IReadOnlySet<string>? runningRealms,
        HostHubLinkStatus linkStatus)
    {
        ArgumentNullException.ThrowIfNull(proposed);
        ArgumentNullException.ThrowIfNull(linkStatus);

        var enabled = HnmoSeasonInstance.EnabledPlayableSeasons(proposed);
        var enabledCount = enabled.Count;
        var maxAllowed = linkStatus.IsLinked ? LinkedMaxSeasons : UnlinkedMaxSeasons;

        if (enabledCount == 0)
        {
            return new SeasonAdmissionDecision(
                false,
                "atLeastOneSeason",
                "Enable at least one playable season (Season 6.3, Season 9, or Classic).",
                "Hãy bật ít nhất một season (Season 6.3, Season 9 hoặc Classic).",
                IsGrandfathered: false,
                EnabledCount: 0,
                MaxAllowed: maxAllowed,
                LinkStatus: linkStatus);
        }

        if (proposed.ArenaEnabled && !HnmoSeasonInstance.HasArenaDependencies(proposed))
        {
            return new SeasonAdmissionDecision(
                false,
                "arenaRequiresBoth",
                "Arena requires Classic or both Season 6.3 and Season 9 to be enabled.",
                "Đấu trường (Arena) yêu cầu bật Classic hoặc cả Season 6.3 và Season 9.",
                IsGrandfathered: false,
                EnabledCount: enabledCount,
                MaxAllowed: maxAllowed,
                LinkStatus: linkStatus);
        }

        if (isStart && !string.IsNullOrWhiteSpace(targetSeason))
        {
            if (!HnmoSeasonInstance.TryParse(targetSeason, out var canonical))
            {
                return new SeasonAdmissionDecision(
                    false,
                    "unknownSeason",
                    $"Unknown season '{targetSeason}'.",
                    $"Không rõ season '{targetSeason}'.",
                    IsGrandfathered: false,
                    EnabledCount: enabledCount,
                    MaxAllowed: maxAllowed,
                    LinkStatus: linkStatus);
            }

            if (!HnmoSeasonInstance.IsEnabled(proposed, canonical))
            {
                return new SeasonAdmissionDecision(
                    false,
                    "seasonDisabled",
                    $"{DisplayName(canonical)} is turned off in host settings.",
                    $"{DisplayName(canonical)} đang tắt trong cài đặt máy chủ.",
                    IsGrandfathered: false,
                    EnabledCount: enabledCount,
                    MaxAllowed: maxAllowed,
                    LinkStatus: linkStatus);
            }
        }

        if (linkStatus.IsLinked || enabledCount <= UnlinkedMaxSeasons)
        {
            var reasonEn = linkStatus.IsLinked
                ? "All 4 seasons are unlocked by the linked HNMO Hub account."
                : "Single-season host admitted.";
            var reasonVi = linkStatus.IsLinked
                ? "Tất cả 4 season đã được mở khóa qua tài khoản HNMO Hub đã liên kết."
                : "Máy chủ 1 season được phép chạy.";
            return new SeasonAdmissionDecision(
                true,
                "allowed",
                reasonEn,
                reasonVi,
                IsGrandfathered: false,
                EnabledCount: enabledCount,
                MaxAllowed: maxAllowed,
                LinkStatus: linkStatus);
        }

        // Unlinked host with >1 playable seasons configured: only cryptographically verified grandfathered hosts keep running / re-saving.
        if (IsGrandfatheredAllowed(proposed, isStart ? null : current, runningRealms, targetSeason))
        {
            return new SeasonAdmissionDecision(
                true,
                "grandfathered",
                "Existing grandfathered multi-season configuration is preserved.",
                "Cấu hình nhiều season đã có từ trước tiếp tục được giữ nguyên.",
                IsGrandfathered: true,
                EnabledCount: enabledCount,
                MaxAllowed: maxAllowed,
                LinkStatus: linkStatus);
        }

        return new SeasonAdmissionDecision(
            false,
            SeasonAdmissionRules.HubLinkRequiredErrorKey,
            SeasonAdmissionRules.HubLinkRequiredMessageEn,
            SeasonAdmissionRules.HubLinkRequiredMessageVi,
            IsGrandfathered: false,
            EnabledCount: enabledCount,
            MaxAllowed: UnlinkedMaxSeasons,
            LinkStatus: linkStatus);
    }

    /// <inheritdoc />
    public HostHubLinkStatus GetLinkStatus()
    {
        if (this._linkStatusReader is not null)
        {
            return this._linkStatusReader();
        }

        return this._overridePublicKeyPem is not null
            ? HostAccountLinkStore.ReadStatusWithTestKey(
                this._stateFile,
                this._machineIdProvider(),
                this._legacyMachineIdProvider(),
                this._folderCodeProvider(),
                this._timeProvider.GetUtcNow(),
                this._overridePublicKeyPem)
            : HostAccountLinkStore.ReadStatus(
                this._stateFile,
                this._machineIdProvider(),
                this._legacyMachineIdProvider(),
                this._folderCodeProvider(),
                this._timeProvider.GetUtcNow());
    }

    /// <inheritdoc />
    public SeasonAdmissionDecision EvaluateSave(
        HostSettings proposed,
        HostSettings? current,
        IReadOnlySet<string>? runningRealms = null,
        HostHubLinkStatus? overrideLinkStatus = null)
        => EvaluateAdmission(proposed, current, isStart: false, targetSeason: null, runningRealms, overrideLinkStatus ?? this.GetLinkStatus());

    /// <inheritdoc />
    public SeasonAdmissionDecision EvaluateStart(
        HostSettings settings,
        string? targetSeason = null,
        IReadOnlySet<string>? runningRealms = null,
        HostHubLinkStatus? overrideLinkStatus = null)
        => ApplyHostLogin(
            EvaluateAdmission(settings, settings, isStart: true, targetSeason, runningRealms, overrideLinkStatus ?? this.GetLinkStatus()),
            settings,
            targetSeason,
            runningRealms,
            this._hostLoginReader());

    /// <inheritdoc />
    public SeasonAdmissionBootPlan EvaluateBoot(
        HostSettings settings,
        HostHubLinkStatus? overrideLinkStatus = null)
        => ApplyHostLogin(EvaluateUnattendedBoot(settings, overrideLinkStatus ?? this.GetLinkStatus()), settings, this._hostLoginReader());

    /// <summary>
    /// Applies the host sign-in renewal to a start: restricted means one game realm and no Arena, the start lock means no
    /// start. It only ever answers a start; what runs already is not its business.
    /// </summary>
    /// <param name="decision">The decision of the other rules.</param>
    /// <param name="settings">The host settings.</param>
    /// <param name="targetSeason">The realm to start; none: every enabled realm which does not run.</param>
    /// <param name="runningRealms">The realms running now.</param>
    /// <param name="hostLogin">The renewal's state.</param>
    /// <returns>The decision.</returns>
    public static SeasonAdmissionDecision ApplyHostLogin(
        SeasonAdmissionDecision decision,
        HostSettings settings,
        string? targetSeason,
        IReadOnlySet<string>? runningRealms,
        HostLoginStatus hostLogin)
    {
        ArgumentNullException.ThrowIfNull(decision);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(hostLogin);
        if (!decision.Allowed || !hostLogin.IsRestricted)
        {
            return decision;
        }

        var running = new HashSet<string>(runningRealms ?? new HashSet<string>(), StringComparer.OrdinalIgnoreCase);
        List<string> starting;
        if (HnmoSeasonInstance.TryParse(targetSeason, out var target) && !string.IsNullOrWhiteSpace(targetSeason))
        {
            running.Remove(target);
            starting = [target];
        }
        else
        {
            starting = [.. HnmoSeasonInstance.EnabledPlayableSeasons(settings).Where(season => !running.Contains(season))];
        }

        if (starting.Count == 0)
        {
            return decision;
        }

        if (hostLogin.IsStartLocked)
        {
            return HostLoginRefusal(decision, SeasonAdmissionRules.HostLoginRequiredErrorKey);
        }

        return starting.Contains(HnmoSeasonInstance.Arena) || starting.Count + running.Count > 1
            ? HostLoginRefusal(decision, SeasonAdmissionRules.HostLoginOneRealmErrorKey)
            : decision;
    }

    /// <summary>
    /// Applies the host sign-in renewal to a boot. Restricted boots the primary realm alone. Under the start lock the
    /// primary realm's program still starts, with its game closed, so the admin panel can take the host's sign-in.
    /// </summary>
    /// <param name="plan">The plan of the other rules.</param>
    /// <param name="settings">The host settings.</param>
    /// <param name="hostLogin">The renewal's state.</param>
    /// <returns>The plan.</returns>
    public static SeasonAdmissionBootPlan ApplyHostLogin(SeasonAdmissionBootPlan plan, HostSettings settings, HostLoginStatus hostLogin)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(hostLogin);
        if (!hostLogin.IsRestricted || plan.PermittedSeasons.Count == 0 || (!hostLogin.IsStartLocked && plan.PermittedSeasons.Count == 1))
        {
            return plan;
        }

        return new SeasonAdmissionBootPlan(
            HostLoginRefusal(plan.Decision, hostLogin.IsStartLocked ? SeasonAdmissionRules.HostLoginRequiredErrorKey : SeasonAdmissionRules.HostLoginOneRealmErrorKey),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { HnmoSeasonInstance.GetPrimaryPlayableSeason(settings) });
    }

    private static SeasonAdmissionDecision HostLoginRefusal(SeasonAdmissionDecision decision, string reasonKey)
    {
        var locked = reasonKey == SeasonAdmissionRules.HostLoginRequiredErrorKey;
        return decision with
        {
            Allowed = false,
            ReasonKey = reasonKey,
            ReasonEn = locked ? SeasonAdmissionRules.HostLoginRequiredMessageEn : SeasonAdmissionRules.HostLoginOneRealmMessageEn,
            ReasonVi = locked ? SeasonAdmissionRules.HostLoginRequiredMessageVi : SeasonAdmissionRules.HostLoginOneRealmMessageVi,
        };
    }

    /// <summary>
    /// Evaluates unattended boot cleanly: Hub-linked, 1-season, and grandfathered multi-season hosts boot all
    /// configured seasons; unlinked non-grandfathered multi-season hosts fall back to the primary playable season
    /// without mutating settings on disk, while marking secondary realms skipped.
    /// </summary>
    /// <param name="settings">Loaded host settings.</param>
    /// <param name="linkStatus">Verified Hub link status.</param>
    /// <returns>Deterministic boot plan with permitted canonical realm keys.</returns>
    public static SeasonAdmissionBootPlan EvaluateUnattendedBoot(HostSettings settings, HostHubLinkStatus linkStatus)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(linkStatus);

        var decision = EvaluateAdmission(settings, settings, isStart: true, targetSeason: null, runningRealms: null, linkStatus);
        if (decision.Allowed)
        {
            return new SeasonAdmissionBootPlan(
                decision,
                new HashSet<string>(HnmoSeasonInstance.EnabledPlayableSeasons(settings), StringComparer.OrdinalIgnoreCase));
        }

        if (string.Equals(decision.ReasonKey, SeasonAdmissionRules.HubLinkRequiredErrorKey, StringComparison.Ordinal))
        {
            var primary = HnmoSeasonInstance.GetPrimaryPlayableSeason(settings);
            return new SeasonAdmissionBootPlan(
                decision,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { primary });
        }

        return new SeasonAdmissionBootPlan(decision, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Isolated grandfathered multi-season entitlement check ("never stop a running game"; existing pre-1.0.8
    /// multi-season hosts keep running and can re-save without adding newly unlinked expansion realms).
    /// Non-grandfathered unlinked hosts that lose their Hub link keep already-running realms up until restart
    /// or turn-off, but are NOT granted start/restart/multi-season-save bypass.
    /// </summary>
    /// <param name="proposed">Proposed or active settings.</param>
    /// <param name="current">Previously saved settings on save (or active settings).</param>
    /// <param name="runningRealms">Currently running realm keys (unused for bypass when not grandfathered).</param>
    /// <param name="targetSeason">Optional target realm being started (unused for bypass when not grandfathered).</param>
    /// <returns><c>true</c> if the grandfathered rule admits the operation.</returns>
    /// <summary>
    /// Isolated grandfathered multi-season entitlement check ("never stop a running game"; existing pre-1.0.8
    /// multi-season hosts keep running, can re-save, and can re-enable seasons from their signed original grandfathered set
    /// without adding newly unlinked expansion realms).
    /// Non-grandfathered unlinked hosts, tampered JSON flags, or missing/invalid HMAC proofs are strictly denied.
    /// </summary>
    /// <param name="proposed">Proposed or active settings.</param>
    /// <param name="current">Previously saved settings on save (or active settings).</param>
    /// <param name="runningRealms">Currently running realm keys (unused for bypass when not grandfathered).</param>
    /// <param name="targetSeason">Optional target realm being started.</param>
    /// <returns><c>true</c> if the verified grandfathered rule admits the operation.</returns>
    internal static bool IsGrandfatheredAllowed(
        HostSettings proposed,
        HostSettings? current,
        IReadOnlySet<string>? runningRealms,
        string? targetSeason)
    {
        _ = runningRealms;
        if (!HostSettingsStore.IsGrandfatheredAllowedFor(proposed, targetSeason))
        {
            return false;
        }

        if (current is not null)
        {
            return HostSettingsStore.IsGrandfatheredAllowedFor(current)
                && proposed.VerifiedGrandfatheredSeasons is { Count: > 1 } verifiedProposed
                && current.VerifiedGrandfatheredSeasons is { Count: > 1 } verifiedCurrent
                && verifiedProposed.All(verifiedCurrent.Contains)
                && HnmoSeasonInstance.EnabledPlayableSeasons(proposed).All(verifiedProposed.Contains);
        }

        return true;
    }

    private static string DisplayName(string canonical) => canonical switch
    {
        HnmoSeasonInstance.SeasonSix => "Season 6.3",
        HnmoSeasonInstance.SeasonNine => "Season 9",
        HnmoSeasonInstance.Arena => "Arena",
        HnmoSeasonInstance.Classic => "Classic 0.97d",
        _ => canonical,
    };
}

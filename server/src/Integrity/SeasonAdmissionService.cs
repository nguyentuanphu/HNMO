// <copyright file="SeasonAdmissionService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

using System.IO;
using System.Threading;
using HNMO.Interfaces;

/// <summary>
/// Enforces HNMO 1.0.8 season admission policy backed strictly by offline-verified HNMO Hub host links:
/// <list type="bullet">
///   <item><description>AdminPanel, ConnectServer, PostgreSQL, and background S6.3 (<see cref="HostSettings.SeasonSixEnabled"/> == false) never count as a season.</description></item>
///   <item><description>Unlinked hosts may run any ONE playable season (<c>s6</c>, <c>s9</c>, or <c>classic</c>).</description></item>
///   <item><description>Verified HNMO Hub host link (<see cref="HostHubLinkStatus.IsLinked"/>) unlocks all 4 concurrent seasons (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</description></item>
///   <item><description><c>arena</c> requires one other season (<c>s6</c>, <c>s9</c>, or <c>classic</c>).</description></item>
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

    private readonly string _saveDirectory;
    private readonly string _stateFile;
    private readonly Func<HostHubLinkStatus>? _linkStatusReader;
    private readonly Func<string> _machineIdProvider;
    private readonly Func<string> _legacyMachineIdProvider;
    private readonly Func<string> _folderCodeProvider;
    private readonly TimeProvider _timeProvider;
    private readonly byte[]? _overridePublicKeyPem;

    /// <summary>Initializes a new instance of the <see cref="SeasonAdmissionService"/> class.</summary>
    /// <param name="saveDirectory">Host <c>save</c> directory containing <c>developer-hub.json</c>.</param>
    /// <param name="linkStatusReader">Optional Hub link reader delegate (overrides disk read when provided).</param>
    /// <param name="machineIdProvider">Optional machine ID provider (tests).</param>
    /// <param name="legacyMachineIdProvider">Optional legacy machine ID provider (tests).</param>
    /// <param name="folderCodeProvider">Optional folder code provider (tests).</param>
    /// <param name="timeProvider">Optional clock override (tests).</param>
    public SeasonAdmissionService(
        string saveDirectory,
        Func<HostHubLinkStatus>? linkStatusReader = null,
        Func<string>? machineIdProvider = null,
        Func<string>? legacyMachineIdProvider = null,
        Func<string>? folderCodeProvider = null,
        TimeProvider? timeProvider = null)
        : this(
            saveDirectory,
            linkStatusReader,
            machineIdProvider,
            legacyMachineIdProvider,
            folderCodeProvider,
            timeProvider,
            overridePublicKeyPem: null)
    {
    }

    private SeasonAdmissionService(
        string saveDirectory,
        Func<HostHubLinkStatus>? linkStatusReader,
        Func<string>? machineIdProvider,
        Func<string>? legacyMachineIdProvider,
        Func<string>? folderCodeProvider,
        TimeProvider? timeProvider,
        byte[]? overridePublicKeyPem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(saveDirectory);

        this._saveDirectory = saveDirectory;
        this._stateFile = Path.Combine(saveDirectory, HubFolderLimits.StateFileName);
        this._linkStatusReader = linkStatusReader;
        this._machineIdProvider = machineIdProvider ?? (() => HostMachineIdentity.MachineId);
        this._legacyMachineIdProvider = legacyMachineIdProvider ?? (() => HostMachineIdentity.LegacyMachineId);
        this._folderCodeProvider = folderCodeProvider ?? (() => FolderIdentity.TryReadCodeForSaveDirectory(saveDirectory) ?? string.Empty);
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._overridePublicKeyPem = overridePublicKeyPem;
    }

    /// <summary>Gets or sets the wait between two tries to read a held state file at a start (tests make it short).</summary>
    internal static TimeSpan StartReadWait { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Machine-readable error key returned when the Hub turned several-seasons off for a linked host.</summary>
    public const string SeveralSeasonsDisabledErrorKey = SeasonAdmissionRules.SeveralSeasonsDisabledErrorKey;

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
    /// <param name="unknownProbeSeasons">Optional canonical seasons whose pre-1.0.8 database probe failed.</param>
    /// <returns>The admission decision with localized EN/VI reasons.</returns>
    public static SeasonAdmissionDecision EvaluateAdmission(
        HostSettings proposed,
        HostSettings? current,
        bool isStart,
        string? targetSeason,
        IReadOnlySet<string>? runningRealms,
        HostHubLinkStatus linkStatus,
        IReadOnlySet<string>? unknownProbeSeasons = null,
        bool? severalSeasonsAllowed = null)
    {
        ArgumentNullException.ThrowIfNull(proposed);
        ArgumentNullException.ThrowIfNull(linkStatus);

        var enabled = HnmoSeasonInstance.EnabledPlayableSeasons(proposed);
        var enabledCount = enabled.Count;
        var allowSeveralSeasons = severalSeasonsAllowed ?? linkStatus.IsLinked;
        var maxAllowed = allowSeveralSeasons ? LinkedMaxSeasons : UnlinkedMaxSeasons;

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
                "Arena needs one other season on: Season 6.3, Season 9 or Classic.",
                "Đấu trường (Arena) cần bật thêm một season khác: Season 6.3, Season 9 hoặc Classic.",
                IsGrandfathered: false,
                EnabledCount: enabledCount,
                MaxAllowed: maxAllowed,
                LinkStatus: linkStatus);
        }

        if (!isStart && !proposed.HasAnyVisibleEnabledSeason())
        {
            return new SeasonAdmissionDecision(
                false,
                HostSettings.LastVisibleSeasonErrorKey,
                HostSettings.LastVisibleSeasonMessageEn,
                HostSettings.LastVisibleSeasonMessageVi,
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

        var admittedSeasons = new HashSet<string>(enabled, StringComparer.OrdinalIgnoreCase);
        if (isStart && runningRealms is not null)
        {
            foreach (var realm in runningRealms)
            {
                if (HnmoSeasonInstance.TryParse(realm, out var canonicalRunning))
                {
                    admittedSeasons.Add(canonicalRunning);
                }
            }
        }

        if (allowSeveralSeasons || admittedSeasons.Count <= UnlinkedMaxSeasons)
        {
            var reasonEn = allowSeveralSeasons
                ? "All 4 seasons are unlocked by the HNMO Hub."
                : "Single-season host admitted.";
            var reasonVi = allowSeveralSeasons
                ? "Tất cả 4 season đã được mở khóa qua HNMO Hub."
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

        // Hub switch explicitly turned off several-seasons for a linked host: do not stop running seasons, refuse new start/save.
        if (linkStatus.IsLinked && severalSeasonsAllowed == false)
        {
            return new SeasonAdmissionDecision(
                false,
                SeveralSeasonsDisabledErrorKey,
                SeasonAdmissionRules.SeveralSeasonsDisabledMessageEn,
                SeasonAdmissionRules.SeveralSeasonsDisabledMessageVi,
                IsGrandfathered: false,
                EnabledCount: enabledCount,
                MaxAllowed: UnlinkedMaxSeasons,
                LinkStatus: linkStatus);
        }

        // Unlinked host with >1 playable seasons configured or running: only cryptographically verified grandfathered hosts keep running / re-saving.
        if (IsGrandfatheredAllowed(proposed, isStart ? null : current, isStart ? runningRealms : null, targetSeason))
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

        if (unknownProbeSeasons is { Count: > 0 })
        {
            var failedTarget = isStart
                && !string.IsNullOrWhiteSpace(targetSeason)
                && unknownProbeSeasons.Contains(targetSeason);
            var failedSave = !isStart && enabled.Any(s =>
                unknownProbeSeasons.Contains(s)
                && (proposed.VerifiedGrandfatheredSeasons is null || !proposed.VerifiedGrandfatheredSeasons.Contains(s)));
            if (failedTarget || failedSave)
            {
                return new SeasonAdmissionDecision(
                    false,
                    SeasonAdmissionRules.GrandfatherProbeFailedErrorKey,
                    SeasonAdmissionRules.GrandfatherProbeFailedMessageEn,
                    SeasonAdmissionRules.GrandfatherProbeFailedMessageVi,
                    IsGrandfathered: false,
                    EnabledCount: enabledCount,
                    MaxAllowed: UnlinkedMaxSeasons,
                    LinkStatus: linkStatus);
            }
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

        if (!File.Exists(this._stateFile))
        {
            return new HostHubLinkStatus(false, null, null, [], null, "Not linked");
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
    {
        var linkStatus = overrideLinkStatus ?? this.GetLinkStatus();
        var allowSeveral = this.IsSeveralSeasonsAllowed(linkStatus.IsLinked);
        return EvaluateAdmission(
            proposed,
            current,
            isStart: false,
            targetSeason: null,
            runningRealms,
            linkStatus,
            this.ResolveUnknownProbeSeasons(),
            allowSeveral);
    }

    /// <inheritdoc />
    public SeasonAdmissionDecision EvaluateStart(
        HostSettings settings,
        string? targetSeason = null,
        IReadOnlySet<string>? runningRealms = null,
        HostHubLinkStatus? overrideLinkStatus = null)
    {
        var linkStatus = overrideLinkStatus ?? this.GetLinkStatusForStart();
        var allowSeveral = this.IsSeveralSeasonsAllowed(linkStatus.IsLinked);
        return EvaluateAdmission(
            settings,
            settings,
            isStart: true,
            targetSeason,
            runningRealms,
            linkStatus,
            this.ResolveUnknownProbeSeasons(),
            allowSeveral);
    }

    /// <inheritdoc />
    public SeasonAdmissionBootPlan EvaluateBoot(
        HostSettings settings,
        HostHubLinkStatus? overrideLinkStatus = null)
    {
        var linkStatus = overrideLinkStatus ?? this.GetLinkStatusForStart();
        var allowSeveral = this.IsSeveralSeasonsAllowed(linkStatus.IsLinked);
        return EvaluateUnattendedBoot(settings, linkStatus, this.ResolveUnknownProbeSeasons(), allowSeveral);
    }

    private bool IsSeveralSeasonsAllowed(bool isLinked)
        => SavedHostRules.IsSeveralSeasonsAllowed(
            this._saveDirectory,
            isLinked,
            this._timeProvider.GetUtcNow(),
            this._machineIdProvider(),
            this._legacyMachineIdProvider(),
            this._overridePublicKeyPem);

    // At a start another program can hold the state file for some seconds (a virus scanner, a backup). Without waiting, a
    // linked host would get one season only until the next start.
    private HostHubLinkStatus GetLinkStatusForStart()
    {
        var status = this.GetLinkStatus();
        for (var attempt = 0; attempt < 10 && status.Reason == HostAccountLinkStore.UnreadableReason; attempt++)
        {
            Thread.Sleep(StartReadWait);
            status = this.GetLinkStatus();
        }

        return status;
    }

    /// <summary>
    /// Evaluates unattended boot cleanly: Hub-linked, 1-season, and grandfathered multi-season hosts boot all
    /// configured seasons; unlinked non-grandfathered multi-season hosts fall back to the primary playable season
    /// without mutating settings on disk, while marking secondary realms skipped. Realms whose pre-1.0.8
    /// database probe failed (<paramref name="unknownProbeSeasons"/>) are excluded for this boot with a
    /// probe-failure reason rather than the Hub season limit.
    /// </summary>
    /// <param name="settings">Loaded host settings.</param>
    /// <param name="linkStatus">Verified Hub link status.</param>
    /// <param name="unknownProbeSeasons">Optional canonical seasons whose pre-1.0.8 database probe failed.</param>
    /// <returns>Deterministic boot plan with permitted canonical realm keys.</returns>
    public static SeasonAdmissionBootPlan EvaluateUnattendedBoot(
        HostSettings settings,
        HostHubLinkStatus linkStatus,
        IReadOnlySet<string>? unknownProbeSeasons = null,
        bool? severalSeasonsAllowed = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(linkStatus);

        var allowSeveral = severalSeasonsAllowed ?? linkStatus.IsLinked;
        var unknown = !allowSeveral && unknownProbeSeasons is { Count: > 0 }
            ? new HashSet<string>(unknownProbeSeasons, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var decision = EvaluateAdmission(settings, settings, isStart: true, targetSeason: null, runningRealms: null, linkStatus, unknown, severalSeasonsAllowed);
        var enabledSeasons = HnmoSeasonInstance.EnabledPlayableSeasons(settings);
        if (decision.Allowed)
        {
            var excludeUnknown = !allowSeveral && enabledSeasons.Count > UnlinkedMaxSeasons;
            var permitted = excludeUnknown
                ? new HashSet<string>(enabledSeasons.Where(s => !unknown.Contains(s)), StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(enabledSeasons, StringComparer.OrdinalIgnoreCase);
            if (excludeUnknown && permitted.Count < enabledSeasons.Count)
            {
                decision = new SeasonAdmissionDecision(
                    false,
                    SeasonAdmissionRules.GrandfatherProbeFailedErrorKey,
                    SeasonAdmissionRules.GrandfatherProbeFailedMessageEn,
                    SeasonAdmissionRules.GrandfatherProbeFailedMessageVi,
                    IsGrandfathered: decision.IsGrandfathered,
                    EnabledCount: decision.EnabledCount,
                    MaxAllowed: decision.MaxAllowed,
                    LinkStatus: decision.LinkStatus);
            }

            return new SeasonAdmissionBootPlan(decision, permitted, excludeUnknown ? unknown : null);
        }

        if (string.Equals(decision.ReasonKey, SeasonAdmissionRules.HubLinkRequiredErrorKey, StringComparison.Ordinal)
            || string.Equals(decision.ReasonKey, SeveralSeasonsDisabledErrorKey, StringComparison.Ordinal))
        {
            var allowGrandfathered = !string.Equals(decision.ReasonKey, SeveralSeasonsDisabledErrorKey, StringComparison.Ordinal);
            var withoutLink = HnmoSeasonInstance.SeasonsWithoutHubLink(settings, allowGrandfathered);
            var permitted = new HashSet<string>(withoutLink.Where(s => !unknown.Contains(s)), StringComparer.OrdinalIgnoreCase);
            if (permitted.Count == 0
                && !settings.GrandfatheredMultiSeason
                && enabledSeasons.FirstOrDefault(s => !unknown.Contains(s)) is { } other)
            {
                permitted.Add(other);
            }

            if (permitted.Count == 0 && unknown.Count > 0)
            {
                decision = new SeasonAdmissionDecision(
                    false,
                    SeasonAdmissionRules.GrandfatherProbeFailedErrorKey,
                    SeasonAdmissionRules.GrandfatherProbeFailedMessageEn,
                    SeasonAdmissionRules.GrandfatherProbeFailedMessageVi,
                    IsGrandfathered: false,
                    EnabledCount: decision.EnabledCount,
                    MaxAllowed: decision.MaxAllowed,
                    LinkStatus: decision.LinkStatus);
            }

            return new SeasonAdmissionBootPlan(decision, permitted, unknown);
        }

        return new SeasonAdmissionBootPlan(decision, new HashSet<string>(StringComparer.OrdinalIgnoreCase), unknown);
    }

    private IReadOnlySet<string>? ResolveUnknownProbeSeasons()
    {
        var unknown = GrandfatherSealStore.GetLastUnknownSeasons(this._saveDirectory);
        return unknown.Length > 0
            ? new HashSet<string>(unknown, StringComparer.OrdinalIgnoreCase)
            : null;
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
    /// <param name="runningRealms">Currently running realm keys checked against the verified grandfathered set on start.</param>
    /// <param name="targetSeason">Optional target realm being started.</param>
    /// <returns><c>true</c> if the verified grandfathered rule admits the operation.</returns>
    internal static bool IsGrandfatheredAllowed(
        HostSettings proposed,
        HostSettings? current,
        IReadOnlySet<string>? runningRealms,
        string? targetSeason)
    {
        if (!HostSettingsStore.IsGrandfatheredAllowedFor(proposed, targetSeason))
        {
            return false;
        }

        if (runningRealms is not null && proposed.VerifiedGrandfatheredSeasons is { Count: > 1 } verifiedForRunning)
        {
            foreach (var realm in runningRealms)
            {
                if (HnmoSeasonInstance.TryParse(realm, out var canonicalRunning)
                    && !verifiedForRunning.Contains(canonicalRunning))
                {
                    return false;
                }
            }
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

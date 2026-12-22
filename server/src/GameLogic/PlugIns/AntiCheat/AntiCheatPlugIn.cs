// <copyright file="AntiCheatPlugIn.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AntiCheat;

using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// Server-side anti-cheat enforcement &amp; violation audit plug-in (per-IP multi-client limits, attack cadence checks, safe-zone audit).
/// Off until enabled in Admin Panel (<c>/anti-cheat</c>).
/// </summary>
[PlugIn]
[Display(Name = "Anti-Cheat Authority & Audit", Description = "Per-IP connection cap, agility-aware attack rate authority, safe-zone audit, and violation log.")]
[Guid("7A18C4E9-5D3B-4B8F-9C21-38D6B9E10F44")]
public sealed class AntiCheatPlugIn :
    IFeaturePlugIn,
    ISupportCustomConfiguration<AntiCheatConfiguration>,
    ISupportDefaultCustomConfiguration,
    IPlayerStateChangedPlugIn,
    IAttackSpeedCheckPlugIn
{
    private readonly ConditionalWeakTable<Player, PlayerAttackTracker> _trackers = new();
    private readonly TimeProvider _timeProvider;
    private AntiCheatAuditStore? _auditStore;

    /// <summary>Initializes a new instance of the <see cref="AntiCheatPlugIn"/> class.</summary>
    public AntiCheatPlugIn()
        : this(TimeProvider.System)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="AntiCheatPlugIn"/> class with a deterministic <see cref="TimeProvider"/> for testing.</summary>
    /// <param name="timeProvider">Time provider.</param>
    internal AntiCheatPlugIn(TimeProvider timeProvider)
    {
        this._timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public AntiCheatConfiguration? Configuration { get; set; }

    /// <summary>
    /// Records a blocked safe-zone attack attempt when the active plug-in is configured to audit them.
    /// </summary>
    /// <param name="player">Attacking player.</param>
    /// <param name="skill">Optional skill attempted.</param>
    public static void RecordSafeZoneAttempt(Player player, Skill? skill)
    {
        if (player?.GameContext is not { } context)
        {
            return;
        }

        var instance = context.PlugInManager.GetActivePlugInsOf<IAttackSpeedCheckPlugIn>()
            .OfType<AntiCheatPlugIn>()
            .FirstOrDefault();
        if (instance?.Configuration is not { Enabled: true, LogSafeZoneAttempts: true } cfg)
        {
            return;
        }

        instance.GetStore(cfg).Append(
            new AntiCheatViolationEntry
            {
                OccurredAtUtc = instance._timeProvider.GetUtcNow().UtcDateTime,
                Account = player.Account?.LoginName ?? player.LoginServerRegistration ?? string.Empty,
                Character = player.SelectedCharacter?.Name ?? string.Empty,
                IpAddress = AntiCheatEngine.NormalizeIp((player as IHasIpAddress)?.IpAddress),
                ViolationType = "SafeZoneAttack",
                Details = skill is null
                    ? "Melee attack attempted inside safezone."
                    : $"Skill #{skill.Number} ({skill.Name}) attempted inside safezone.",
                ActionTaken = "Blocked",
            },
            cfg.MaxAuditEntries);
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new AntiCheatConfiguration();

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (this.Configuration is not { Enabled: true } cfg)
        {
            return;
        }

        if (currentState != PlayerState.Authenticated || previousState != PlayerState.LoginScreen)
        {
            return;
        }

        var ip = AntiCheatEngine.NormalizeIp((player as IHasIpAddress)?.IpAddress);
        var limitsPath = LoginLimitsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        var loginLimits = System.IO.File.Exists(limitsPath)
            ? LoginLimitsStore.Load(limitsPath)
            : new LoginLimitsSettings
            {
                MaxWindowsPerIp = cfg.MaxConnectionsPerIp,
                MaxWindowsPerPc = 0,
                ExemptHostPc = cfg.ExemptLoopbackFromIpLimit,
                OverLimitMode = cfg.IpLimitLogOnly ? "log" : "block",
            };

        var machineId = (player as IHasClientMachineId)?.ClientMachineId?.Trim();
        var concurrentOthers = 0;
        var concurrentSamePc = 0;
        await player.GameContext.ForEachPlayerAsync(other =>
        {
            if (!ReferenceEquals(other, player)
                && (other.Account is not null || other.LoginServerRegistration is not null)
                && other.PlayerState.CurrentState != PlayerState.Initial
                && other.PlayerState.CurrentState != PlayerState.LoginScreen
                && other.PlayerState.CurrentState != PlayerState.Disconnected
                && other.PlayerState.CurrentState != PlayerState.Finished)
            {
                if (string.Equals(AntiCheatEngine.NormalizeIp((other as IHasIpAddress)?.IpAddress), ip, StringComparison.Ordinal))
                {
                    concurrentOthers++;
                }

                if (!string.IsNullOrWhiteSpace(machineId)
                    && string.Equals((other as IHasClientMachineId)?.ClientMachineId?.Trim(), machineId, StringComparison.OrdinalIgnoreCase))
                {
                    concurrentSamePc++;
                }
            }

            return Task.CompletedTask;
        }).ConfigureAwait(false);

        var decision = LoginLimitsStore.Evaluate(loginLimits, ip, machineId, concurrentOthers, concurrentSamePc);
        if (decision.Exceeded)
        {
            var isPcLimit = decision.ReasonEn.Contains("PC", StringComparison.OrdinalIgnoreCase);
            this.GetStore(cfg).Append(
                new AntiCheatViolationEntry
                {
                    OccurredAtUtc = this._timeProvider.GetUtcNow().UtcDateTime,
                    Account = player.Account?.LoginName ?? player.LoginServerRegistration ?? string.Empty,
                    Character = string.Empty,
                    IpAddress = ip,
                    ViolationType = isPcLimit ? "PcLimit" : "IpLimit",
                    Details = isPcLimit
                        ? $"Concurrent PC sessions ({concurrentSamePc + 1}) exceeded limit ({decision.EffectiveLimit})."
                        : $"Concurrent sessions ({concurrentOthers + 1}) exceeded limit ({decision.EffectiveLimit}).",
                    ActionTaken = decision.Allowed ? AntiCheatEngine.LoggedOnlyAction : "Disconnected",
                },
                cfg.MaxAuditEntries);

            if (!decision.Allowed)
            {
                LoginLimitsStore.RecordBlocked();
                var isVi = player.Culture.TwoLetterISOLanguageName == "vi";
                await player.ShowBlueMessageAsync(isVi ? decision.ReasonVi : decision.ReasonEn).ConfigureAwait(false);
                await player.DisconnectAsync().ConfigureAwait(false);
                return;
            }
        }

        await this.EvaluateMultiWindowCorrelationAsync(player, loginLimits).ConfigureAwait(false);
    }

    /// <summary>
    /// Notifies the active <see cref="AntiCheatPlugIn"/> of an incoming client packet during active play
    /// to detect sustained packet/action floods (flag-only, never disconnects).
    /// </summary>
    /// <param name="player">The player sending the packet.</param>
    /// <returns>A task.</returns>
    public static ValueTask NotifyClientPacketAsync(Player? player)
    {
        if (player?.GameContext is not { } context)
        {
            return ValueTask.CompletedTask;
        }

        var instance = context.PlugInManager.GetActivePlugInsOf<IAttackSpeedCheckPlugIn>()
            .OfType<AntiCheatPlugIn>()
            .FirstOrDefault();
        return instance is null ? ValueTask.CompletedTask : instance.RecordClientPacketAsync(player);
    }

    /// <summary>
    /// Records a client packet/action for Check 2 (sustained packet/action flood detection).
    /// Flag-only: never bans, mutes, or disconnects.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>A task.</returns>
    public async ValueTask RecordClientPacketAsync(Player player)
    {
        if (player is null
            || this.Configuration is not { Enabled: true, DetectPacketFlood: true } cfg
            || AntiCheatEngine.IsExemptFromUnattendedLoop(player))
        {
            return;
        }

        var nowUtc = this._timeProvider.GetUtcNow().UtcDateTime;
        var tracker = this._trackers.GetOrCreateValue(player);
        (bool IsFlagged, string Reason) floodEval;
        var shouldLog = false;

        lock (tracker.Lock)
        {
            floodEval = AntiCheatEngine.EvaluatePacketFlood(
                cfg,
                nowUtc,
                ref tracker.PacketWindowStartUtc,
                ref tracker.PacketCountInWindow,
                ref tracker.ConsecutiveOverLimitWindows);

            if (floodEval.IsFlagged
                && (tracker.LastPacketFloodFlagUtc is null
                    || (nowUtc - tracker.LastPacketFloodFlagUtc.Value).TotalMinutes >= Math.Max(1, cfg.BotLikeCooldownMinutes)))
            {
                tracker.LastPacketFloodFlagUtc = nowUtc;
                shouldLog = true;
            }
        }

        if (shouldLog)
        {
            await this.RecordPlayFlagAsync(player, "PacketFlood", floodEval.Reason, nowUtc).ConfigureAwait(false);
            await this.EvaluateMultiWindowCorrelationAsync(player).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Evaluates Check 4 (per-computer multi-window correlation using <c>ClientMachineId</c> and <c>MaxWindowsPerPc</c>).
    /// Flag-only: never bans, mutes, or disconnects.
    /// </summary>
    /// <param name="player">The player to evaluate.</param>
    /// <param name="loginLimitsOverride">Optional preloaded login limits settings.</param>
    /// <returns>A task.</returns>
    public async ValueTask EvaluateMultiWindowCorrelationAsync(Player player, LoginLimitsSettings? loginLimitsOverride = null)
    {
        if (player is null
            || this.Configuration is not { Enabled: true, DetectMultiWindowCorrelation: true } cfg)
        {
            return;
        }

        var machineId = (player as IHasClientMachineId)?.ClientMachineId?.Trim();
        if (string.IsNullOrWhiteSpace(machineId))
        {
            return;
        }

        var loginLimits = loginLimitsOverride ?? LoadLoginLimitsOrDefault(cfg);
        var nowUtc = this._timeProvider.GetUtcNow().UtcDateTime;
        var cooldownMinutes = Math.Max(1, cfg.BotLikeCooldownMinutes);
        var samePcCount = 1;
        var flaggedPeers = 0;

        await player.GameContext.ForEachPlayerAsync(other =>
        {
            if (!ReferenceEquals(other, player)
                && (other.Account is not null || other.LoginServerRegistration is not null)
                && other.PlayerState.CurrentState != PlayerState.Initial
                && other.PlayerState.CurrentState != PlayerState.LoginScreen
                && other.PlayerState.CurrentState != PlayerState.Disconnected
                && other.PlayerState.CurrentState != PlayerState.Finished
                && string.Equals((other as IHasClientMachineId)?.ClientMachineId?.Trim(), machineId, StringComparison.OrdinalIgnoreCase))
            {
                samePcCount++;
                if (this._trackers.TryGetValue(other, out var peerTracker))
                {
                    lock (peerTracker.Lock)
                    {
                        if (peerTracker.HasRecentBotLikeFlag(nowUtc, cooldownMinutes))
                        {
                            flaggedPeers++;
                        }
                    }
                }
            }

            return Task.CompletedTask;
        }).ConfigureAwait(false);

        var eval = AntiCheatEngine.EvaluateMultiWindowCorrelation(cfg, machineId, samePcCount, loginLimits.MaxWindowsPerPc, flaggedPeers);
        if (!eval.IsFlagged)
        {
            return;
        }

        var tracker = this._trackers.GetOrCreateValue(player);
        var shouldLog = false;
        lock (tracker.Lock)
        {
            if (tracker.LastMultiWindowFlagUtc is null
                || (nowUtc - tracker.LastMultiWindowFlagUtc.Value).TotalMinutes >= cooldownMinutes)
            {
                tracker.LastMultiWindowFlagUtc = nowUtc;
                shouldLog = true;
            }
        }

        if (shouldLog)
        {
            var pcContext = BuildPcContext(machineId, samePcCount, loginLimits.MaxWindowsPerPc);
            await this.RecordPlayFlagAsync(player, "MultiWindowCorrelation", eval.Reason, nowUtc, pcContext).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask AttackCheatCheckAsync(Player player, Skill? skill, SpeedHackCheckEventArgs eventArgs)
    {
        if (this.Configuration is not { Enabled: true } cfg || player.Attributes is null)
        {
            return;
        }

        var nowTimestamp = this._timeProvider.GetTimestamp();
        var nowUtc = this._timeProvider.GetUtcNow().UtcDateTime;
        var tracker = this._trackers.GetOrCreateValue(player);
        var attackSpeed = Math.Max(player.Attributes[Stats.AttackSpeed], player.Attributes[Stats.MagicSpeed]);
        var agility = player.Attributes[Stats.TotalAgility];

        double? elapsedMs = null;
        (bool IsViolation, string ViolationType, string Reason, bool OverThreshold) eval;
        (bool IsFlagged, string Reason) botEval = default;
        (bool IsFlagged, string Reason) loopEval = default;
        var shouldLogBotFlag = false;
        var shouldLogLoopFlag = false;
        var strikeCount = 0;
        var isExemptFromUnattendedLoop = AntiCheatEngine.IsExemptFromUnattendedLoop(player);
        lock (tracker.Lock)
        {
            if (tracker.LastAttackTimestamp != 0)
            {
                elapsedMs = this._timeProvider.GetElapsedTime(tracker.LastAttackTimestamp, nowTimestamp).TotalMilliseconds;
                tracker.RecentIntervalsMs.Add(elapsedMs.Value);
                var maxKeep = Math.Max(4, cfg.BotLikeSampleWindow);
                while (tracker.RecentIntervalsMs.Count > maxKeep)
                {
                    tracker.RecentIntervalsMs.RemoveAt(0);
                }

                if (!isExemptFromUnattendedLoop)
                {
                    tracker.UnattendedLoopIntervalsMs.Add(elapsedMs.Value);
                    var maxLoopKeep = Math.Clamp(cfg.UnattendedLoopSampleWindow, 10, 500);
                    while (tracker.UnattendedLoopIntervalsMs.Count > maxLoopKeep)
                    {
                        tracker.UnattendedLoopIntervalsMs.RemoveAt(0);
                    }
                }
            }

            tracker.LastAttackTimestamp = nowTimestamp;
            eval = AntiCheatEngine.EvaluateAttack(cfg, elapsedMs, attackSpeed, agility, tracker.StrikesUtc, nowUtc);
            strikeCount = tracker.StrikesUtc.Count;

            if (!eval.IsViolation)
            {
                var cooldownMinutes = Math.Max(1, cfg.BotLikeCooldownMinutes);
                botEval = AntiCheatEngine.EvaluateBotLikeCadence(cfg, tracker.RecentIntervalsMs);
                if (botEval.IsFlagged
                    && (tracker.LastBotLikeFlagUtc is null
                        || (nowUtc - tracker.LastBotLikeFlagUtc.Value).TotalMinutes >= cooldownMinutes))
                {
                    tracker.LastBotLikeFlagUtc = nowUtc;
                    shouldLogBotFlag = true;
                }

                loopEval = AntiCheatEngine.EvaluateUnattendedLoop(
                    cfg,
                    isExemptFromUnattendedLoop,
                    nowUtc,
                    ref tracker.UnattendedLoopStartUtc,
                    tracker.UnattendedLoopIntervalsMs);
                if (loopEval.IsFlagged
                    && (tracker.LastUnattendedLoopFlagUtc is null
                        || (nowUtc - tracker.LastUnattendedLoopFlagUtc.Value).TotalMinutes >= cooldownMinutes))
                {
                    tracker.LastUnattendedLoopFlagUtc = nowUtc;
                    shouldLogLoopFlag = true;
                }
            }
        }

        if (shouldLogBotFlag)
        {
            await this.RecordPlayFlagAsync(player, "RoboticCadence", botEval.Reason ?? string.Empty, nowUtc, auditViolationType: "BotLikePlay").ConfigureAwait(false);
        }

        if (shouldLogLoopFlag)
        {
            await this.RecordPlayFlagAsync(player, "UnattendedLoop", loopEval.Reason ?? string.Empty, nowUtc).ConfigureAwait(false);
        }

        if (shouldLogBotFlag || shouldLogLoopFlag)
        {
            await this.EvaluateMultiWindowCorrelationAsync(player).ConfigureAwait(false);
        }

        if (!eval.IsViolation)
        {
            return;
        }

        // The too-fast attack itself is dropped (as every violation); the strike limit only logs (owner decision 5 Dec 2026).
        eventArgs.Severity = SpeedHackViolationSeverity.Soft;
        this.GetStore(cfg).Append(
            new AntiCheatViolationEntry
            {
                OccurredAtUtc = nowUtc,
                Account = player.Account?.LoginName ?? player.LoginServerRegistration ?? string.Empty,
                Character = player.SelectedCharacter?.Name ?? string.Empty,
                IpAddress = AntiCheatEngine.NormalizeIp((player as IHasIpAddress)?.IpAddress),
                ViolationType = eval.ViolationType,
                Details = skill is null ? eval.Reason : $"Skill #{skill.Number}: {eval.Reason}",
                ActionTaken = eval.OverThreshold ? AntiCheatEngine.OverThresholdAction : AntiCheatEngine.LoggedOnlyAction,
            },
            cfg.MaxAuditEntries);

        if (eval.OverThreshold && strikeCount == cfg.StrikesBeforeDisconnect)
        {
            // Reaching the limit is recorded once per crossing (the anti-cheat log keeps every strike): in the Activity Log
            // and as a message to the GMs online. The player stays connected.
            var character = player.SelectedCharacter?.Name ?? string.Empty;
            var account = player.Account?.LoginName ?? string.Empty;
            var window = Math.Max(1, cfg.StrikeWindowMinutes);
            ActivityLog.ActivityLogPlugIn.Get(player.GameContext)?.RecordAntiCheat(player, eval.ViolationType, $"{strikeCount} violations in {window} min (limit {cfg.StrikesBeforeDisconnect}); logged only, not disconnected. {eval.Reason}");
            await NotifyGameMastersAsync(
                player.GameContext,
                $"[Anti-cheat] {character} ({account}): {strikeCount} {eval.ViolationType} violations in {window} min. Logged only, not disconnected.",
                $"[Chống gian lận] {character} ({account}): {strikeCount} lần vi phạm {eval.ViolationType} trong {window} phút. Chỉ ghi lại, không ngắt kết nối.").ConfigureAwait(false);
        }
    }

    /// <summary>Tells the game masters who are online (each in their language).</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="english">The English text.</param>
    /// <param name="vietnamese">The Vietnamese text.</param>
    /// <returns>A task.</returns>
    internal static async ValueTask NotifyGameMastersAsync(IGameContext gameContext, string english, string vietnamese)
    {
        foreach (var gm in (await gameContext.GetPlayersAsync().ConfigureAwait(false)).Where(p => p.SelectedCharacter?.CharacterStatus == CharacterStatus.GameMaster))
        {
            var isVi = gm.Culture.TwoLetterISOLanguageName == "vi";
            await gm.ShowBlueMessageAsync(isVi ? vietnamese : english).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Overload forwarding attack speed check without a specific skill context.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="eventArgs">The event args to mark a violation.</param>
    /// <returns>A task representing the asynchronous check.</returns>
    public ValueTask AttackCheatCheckAsync(Player player, SpeedHackCheckEventArgs eventArgs) =>
        this.AttackCheatCheckAsync(player, null, eventArgs);

    private AntiCheatAuditStore GetStore(AntiCheatConfiguration cfg) =>
        this._auditStore ??= AntiCheatAuditStore.Open(cfg.FileName);

    private static LoginLimitsSettings LoadLoginLimitsOrDefault(AntiCheatConfiguration cfg)
    {
        var limitsPath = LoginLimitsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        return System.IO.File.Exists(limitsPath)
            ? LoginLimitsStore.Load(limitsPath)
            : new LoginLimitsSettings
            {
                MaxWindowsPerIp = cfg.MaxConnectionsPerIp,
                MaxWindowsPerPc = 0,
                ExemptHostPc = cfg.ExemptLoopbackFromIpLimit,
                OverLimitMode = cfg.IpLimitLogOnly ? "log" : "block",
            };
    }

    private static string BuildPcContext(string? machineId, int samePcCount, int maxWindowsPerPc)
    {
        if (string.IsNullOrWhiteSpace(machineId))
        {
            return string.Empty;
        }

        var limitText = maxWindowsPerPc > 0 ? maxWindowsPerPc.ToString() : "∞";
        return $"{samePcCount}/{limitText} windows";
    }

    private async ValueTask RecordPlayFlagAsync(
        Player player,
        string signal,
        string details,
        DateTime nowUtc,
        string? pcContext = null,
        string? auditViolationType = null)
    {
        if (this.Configuration is not { } cfg)
        {
            return;
        }

        var character = player.SelectedCharacter?.Name ?? string.Empty;
        var account = player.Account?.LoginName ?? player.LoginServerRegistration ?? string.Empty;
        var ip = AntiCheatEngine.NormalizeIp((player as IHasIpAddress)?.IpAddress);
        var machineId = (player as IHasClientMachineId)?.ClientMachineId?.Trim() ?? string.Empty;
        var resolvedPcContext = pcContext ?? (string.IsNullOrWhiteSpace(machineId) ? string.Empty : machineId);
        var violationType = auditViolationType ?? signal;

        var store = this.GetStore(cfg);
        store.Append(
            new AntiCheatViolationEntry
            {
                OccurredAtUtc = nowUtc,
                Account = account,
                Character = character,
                IpAddress = ip,
                ViolationType = violationType,
                Details = details,
                ActionTaken = AntiCheatEngine.LoggedOnlyAction,
            },
            cfg.MaxAuditEntries);

        store.RecordPlayFlag(
            new AntiCheatPlayFlagEntry
            {
                Account = account,
                Character = character,
                IpAddress = ip,
                ClientMachineId = machineId,
                PcContext = resolvedPcContext,
                Signal = signal,
                Details = details,
                HitCount = 1,
                FirstFlaggedAtUtc = nowUtc,
                LastFlaggedAtUtc = nowUtc,
            },
            cfg.MaxAuditEntries);

        ActivityLog.ActivityLogPlugIn.Get(player.GameContext)?.RecordAntiCheat(player, violationType, $"{details} Flag-only, not disconnected.");
        await NotifyGameMastersAsync(
            player.GameContext,
            $"[Anti-cheat] {character} ({account}): flagged ({signal}) - logged only, not disconnected.",
            $"[Chống gian lận] {character} ({account}): có dấu hiệu ({signal}) - chỉ ghi lại, không ngắt kết nối.").ConfigureAwait(false);
    }

    private sealed class PlayerAttackTracker
    {
        public DateTime PacketWindowStartUtc;

        public int PacketCountInWindow;

        public int ConsecutiveOverLimitWindows;

        public DateTime? UnattendedLoopStartUtc;

        public object Lock { get; } = new();

        public long LastAttackTimestamp { get; set; }

        public List<DateTime> StrikesUtc { get; } = [];

        public List<double> RecentIntervalsMs { get; } = [];

        public DateTime? LastBotLikeFlagUtc { get; set; }

        public DateTime? LastPacketFloodFlagUtc { get; set; }

        public List<double> UnattendedLoopIntervalsMs { get; } = [];

        public DateTime? LastUnattendedLoopFlagUtc { get; set; }

        public DateTime? LastMultiWindowFlagUtc { get; set; }

        public bool HasRecentBotLikeFlag(DateTime nowUtc, int cooldownMinutes)
            => IsRecent(this.LastBotLikeFlagUtc, nowUtc, cooldownMinutes)
               || IsRecent(this.LastPacketFloodFlagUtc, nowUtc, cooldownMinutes)
               || IsRecent(this.LastUnattendedLoopFlagUtc, nowUtc, cooldownMinutes);

        private static bool IsRecent(DateTime? timestamp, DateTime nowUtc, int cooldownMinutes)
            => timestamp.HasValue && (nowUtc - timestamp.Value).TotalMinutes < cooldownMinutes;
    }
}

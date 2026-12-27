// <copyright file="AntiCheatPlugIn.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AntiCheat;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Server-side anti-cheat enforcement &amp; violation audit plug-in (per-IP multi-client limits, attack cadence checks, safe-zone audit).
/// Off until enabled in Admin Panel (<c>/anti-cheat</c>).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.AntiCheatPlugIn_Name), Description = nameof(PlugInResources.AntiCheatPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7A18C4E9-5D3B-4B8F-9C21-38D6B9E10F44")]
public sealed class AntiCheatPlugIn :
    IFeaturePlugIn,
    ISupportCustomConfiguration<AntiCheatConfiguration>,
    ISupportDefaultCustomConfiguration,
    IPlayerStateChangedPlugIn,
    IAttackSpeedCheckPlugIn
{
    private readonly ConditionalWeakTable<Player, PlayerAttackTracker> _trackers = new();

    /// <summary>The game servers of this realm whose players were seen, for counting the windows of one computer.</summary>
    private readonly ConcurrentDictionary<byte, IGameContext> _contexts = new();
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
        var loginLimits = LoadLoginLimitsOrDefault(cfg);
        var machineId = MachineIdOf(player);
        var concurrentOthers = 0;
        await player.GameContext.ForEachPlayerAsync(other =>
        {
            if (IsOtherLoggedInPlayer(player, other)
                && string.Equals(AntiCheatEngine.NormalizeIp((other as IHasIpAddress)?.IpAddress), ip, StringComparison.Ordinal))
            {
                concurrentOthers++;
            }

            return Task.CompletedTask;
        }).ConfigureAwait(false);

        var pcUsage = await this.GetPcUsageAsync(player, loginLimits).ConfigureAwait(false);
        var concurrentSamePc = Math.Max(0, pcUsage.Windows - 1);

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

        await this.EvaluateMultiWindowCorrelationAsync(player, pcUsage).ConfigureAwait(false);
    }

    /// <summary>
    /// Counts an incoming client packet of a logged-in player for the flood check (flag-only, never disconnects).
    /// This runs for every packet before it's handled: it allocates nothing, reads no file and never throws.
    /// </summary>
    /// <param name="player">The player sending the packet.</param>
    /// <returns>A task, already completed unless the player is flagged right now.</returns>
    public static ValueTask NotifyClientPacketAsync(Player player)
    {
        try
        {
            if (player.GameContext.PlugInManager.GetActivePlugInsOf<IAttackSpeedCheckPlugIn>() is not IList<IAttackSpeedCheckPlugIn> plugIns)
            {
                return ValueTask.CompletedTask;
            }

            for (var i = 0; i < plugIns.Count; i++)
            {
                if (plugIns[i] is AntiCheatPlugIn antiCheat)
                {
                    return antiCheat.RecordClientPacketAsync(player);
                }
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            // The host switched a plug-in off at this moment.
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Counts a client packet of a player and flags the player when the flood lasts (flag-only, never disconnects).
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>A task, already completed unless the player is flagged right now.</returns>
    public ValueTask RecordClientPacketAsync(Player player)
    {
        if (this.Configuration is not { Enabled: true, DetectPacketFlood: true } cfg)
        {
            return ValueTask.CompletedTask;
        }

        var tracker = this._trackers.GetOrCreateValue(player);
        AntiCheatFlagResult result;
        lock (tracker.Lock)
        {
            result = AntiCheatEngine.EvaluatePacketFlood(cfg, this.GetMilliseconds(), tracker.PacketFlood);
            if (!result.IsFlagged || !tracker.TryFlag(AntiCheatSignal.PacketFlood, this.GetMilliseconds(), cfg))
            {
                return ValueTask.CompletedTask;
            }
        }

        return this.RecordPlayFlagAsync(player, cfg, AntiCheatSignal.PacketFlood, result);
    }

    /// <summary>
    /// Flags a player whose computer has more game windows online than the host allows (flag-only, never disconnects).
    /// </summary>
    /// <param name="player">The player who just logged in.</param>
    /// <param name="usage">The game windows of the player's computer.</param>
    /// <returns>A task.</returns>
    internal async ValueTask EvaluateMultiWindowCorrelationAsync(Player player, PcUsage usage)
    {
        if (this.Configuration is not { } cfg)
        {
            return;
        }

        var result = AntiCheatEngine.EvaluateMultiWindowCorrelation(cfg, usage);
        if (!result.IsFlagged)
        {
            return;
        }

        var tracker = this._trackers.GetOrCreateValue(player);
        lock (tracker.Lock)
        {
            if (!tracker.TryFlag(AntiCheatSignal.MultiWindow, this.GetMilliseconds(), cfg))
            {
                return;
            }
        }

        await this.RecordPlayFlagAsync(player, cfg, AntiCheatSignal.MultiWindow, result, usage).ConfigureAwait(false);
    }

    /// <summary>
    /// Counts the game windows which are online from the player's computer, on every game server of this realm.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="limits">The host's login limits.</param>
    /// <returns>The windows; none when the client didn't say which computer it runs on.</returns>
    internal async ValueTask<PcUsage> GetPcUsageAsync(Player player, LoginLimitsSettings limits)
    {
        if (MachineIdOf(player) is not { } machineId)
        {
            return default;
        }

        KnownGameContextRegistry.TryRegister(this._contexts, player.GameContext, out _);
        var others = 0;
        var flaggedPeers = 0;
        var nowMs = this.GetMilliseconds();
        foreach (var context in this._contexts.Values.Where(KnownGameContextRegistry.IsContextActive).Append(player.GameContext).Distinct())
        {
            await context.ForEachPlayerAsync(other =>
            {
                if (IsOtherLoggedInPlayer(player, other) && string.Equals(MachineIdOf(other), machineId, StringComparison.OrdinalIgnoreCase))
                {
                    others++;
                    if (this._trackers.TryGetValue(other, out var peer) && peer.HasRecentBotLikeFlag(nowMs, this.Configuration?.BotLikeCooldownMinutes ?? 1))
                    {
                        flaggedPeers++;
                    }
                }

                return Task.CompletedTask;
            }).ConfigureAwait(false);
        }

        // The login limits decide who has no limit (the host's own computer, address exceptions, the feature switched off).
        var isOverLimit = LoginLimitsStore.Evaluate(limits, (player as IHasIpAddress)?.IpAddress, machineId, 0, others).Exceeded;
        return new PcUsage(others + 1, limits.MaxWindowsPerPc, flaggedPeers, isOverLimit);
    }

    /// <inheritdoc />
    public async ValueTask AttackCheatCheckAsync(Player player, Skill? skill, SpeedHackCheckEventArgs eventArgs)
    {
        if (this.Configuration is not { Enabled: true } cfg || player.Attributes is null)
        {
            return;
        }

        if (TestModeGameSpeed.IsExemptFromSpeedChecks(player))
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
        var cadence = AntiCheatFlagResult.None;
        var loop = AntiCheatFlagResult.None;
        var strikeCount = 0;
        var isPlayedByTheGame = AntiCheatEngine.IsPlayedByTheGame(player);
        lock (tracker.Lock)
        {
            if (tracker.LastAttackTimestamp is { } lastAttack)
            {
                elapsedMs = this._timeProvider.GetElapsedTime(lastAttack, nowTimestamp).TotalMilliseconds;
            }

            tracker.LastAttackTimestamp = nowTimestamp;
            eval = AntiCheatEngine.EvaluateAttack(cfg, elapsedMs, attackSpeed, agility, tracker.StrikesUtc, nowUtc);
            strikeCount = tracker.StrikesUtc.Count;

            if (!eval.IsViolation && HostFeatureSource.IsAllowed(HostFeatureKeys.AdvancedAntiCheat))
            {
                var nowMs = this.GetMilliseconds();
                cadence = tracker.EvaluateCadence(cfg, isPlayedByTheGame, elapsedMs);
                if (cadence.IsFlagged && !tracker.TryFlag(AntiCheatSignal.RoboticCadence, nowMs, cfg))
                {
                    cadence = AntiCheatFlagResult.None;
                }

                loop = AntiCheatEngine.EvaluateUnattendedLoop(cfg, isPlayedByTheGame, nowMs, elapsedMs, tracker.UnattendedLoop);
                if (loop.IsFlagged && !tracker.TryFlag(AntiCheatSignal.UnattendedLoop, nowMs, cfg))
                {
                    loop = AntiCheatFlagResult.None;
                }
            }
        }

        if (cadence.IsFlagged)
        {
            await this.RecordPlayFlagAsync(player, cfg, AntiCheatSignal.RoboticCadence, cadence).ConfigureAwait(false);
        }

        if (loop.IsFlagged)
        {
            await this.RecordPlayFlagAsync(player, cfg, AntiCheatSignal.UnattendedLoop, loop).ConfigureAwait(false);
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

    /// <summary>Tells the game masters who are online (each in their language), when this host has the alerts.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="english">The English text.</param>
    /// <param name="vietnamese">The Vietnamese text.</param>
    /// <returns>A task.</returns>
    internal static async ValueTask NotifyGameMastersAsync(IGameContext gameContext, string english, string vietnamese)
    {
        if (!HostFeatureSource.IsAllowed(HostFeatureKeys.AdvancedAntiCheat))
        {
            return;
        }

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
        // Without that file, or when it can't be read, the values of this plug-in count: a host's "block" isn't dropped.
        return LoginLimitsStore.TryLoad(LoginLimitsStore.ResolveDefaultPath(AppContext.BaseDirectory))
            ?? new LoginLimitsSettings
            {
                MaxWindowsPerIp = cfg.MaxConnectionsPerIp,
                MaxWindowsPerPc = 0,
                ExemptHostPc = cfg.ExemptLoopbackFromIpLimit,
                OverLimitMode = cfg.IpLimitLogOnly ? "log" : "block",
                PcOverLimitMode = "log",
            };
    }

    private static string? MachineIdOf(Player player)
        => (player as IHasClientMachineId)?.ClientMachineId?.Trim() is { Length: > 0 } id ? id : null;

    private static bool IsOtherLoggedInPlayer(Player player, Player other)
        => !ReferenceEquals(other, player)
           && (other.Account is not null || other.LoginServerRegistration is not null)
           && other.PlayerState.CurrentState.IsLoggedIn();

    /// <summary>Gets the milliseconds of a clock which doesn't jump when the computer's time is set.</summary>
    private long GetMilliseconds()
        => (long)(this._timeProvider.GetTimestamp() / (double)this._timeProvider.TimestampFrequency * 1000.0);

    /// <summary>
    /// Writes a flag down for the host: the review list, the anti-cheat log, the Activity Log and a message to the game
    /// masters online. Nothing happens to the player, also not when the list can't be saved.
    /// </summary>
    private async ValueTask RecordPlayFlagAsync(Player player, AntiCheatConfiguration cfg, string signal, AntiCheatFlagResult result, PcUsage? knownUsage = null)
    {
        try
        {
            var usage = knownUsage ?? await this.GetPcUsageAsync(player, LoadLoginLimitsOrDefault(cfg)).ConfigureAwait(false);
            var nowUtc = this._timeProvider.GetUtcNow().UtcDateTime;
            var character = player.SelectedCharacter?.Name ?? string.Empty;
            var account = player.Account?.LoginName ?? player.LoginServerRegistration ?? string.Empty;
            var ip = AntiCheatEngine.NormalizeIp((player as IHasIpAddress)?.IpAddress);

            // The anti-cheat log knows the attack rhythm as "BotLikePlay" since 1.0.8.
            var violationType = signal == AntiCheatSignal.RoboticCadence ? "BotLikePlay" : signal;
            var store = this.GetStore(cfg);
            store.Append(
                new AntiCheatViolationEntry
                {
                    OccurredAtUtc = nowUtc,
                    Account = account,
                    Character = character,
                    IpAddress = ip,
                    ViolationType = violationType,
                    Details = result.Reason,
                    ActionTaken = AntiCheatEngine.LoggedOnlyAction,
                },
                cfg.MaxAuditEntries);
            store.RecordPlayFlag(
                new AntiCheatPlayFlagEntry
                {
                    Account = account,
                    Character = character,
                    IpAddress = ip,
                    ClientMachineId = MachineIdOf(player) ?? string.Empty,
                    PcWindows = usage.Windows,
                    PcMaxWindows = usage.MaxWindows,
                    PcFlaggedPeers = usage.FlaggedPeers,
                    Signal = signal,
                    Details = result.Reason,
                    DetailsVi = result.ReasonVi,
                    LastFlaggedAtUtc = nowUtc,
                },
                cfg.MaxAuditEntries);

            ActivityLog.ActivityLogPlugIn.Get(player.GameContext)?.RecordAntiCheat(player, violationType, $"{result.Reason} Flagged for review only, not disconnected.");
            await NotifyGameMastersAsync(
                player.GameContext,
                $"[Anti-cheat] {character} ({account}): {AntiCheatSignal.NameOf(signal, false)}. Flagged for review only, not disconnected.",
                $"[Chống gian lận] {character} ({account}): {AntiCheatSignal.NameOf(signal, true)}. Chỉ đánh dấu để xem lại, không ngắt kết nối.").ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // The packet or attack which raised the flag must still be handled.
            player.Logger.LogError(ex, "Couldn't write down the anti-cheat flag {Signal}.", signal);
        }
    }

    /// <summary>What the checks remember of one player; it goes away with the player object.</summary>
    private sealed class PlayerAttackTracker
    {
        private readonly List<double> _recentIntervalsMs = [];

        private readonly Dictionary<string, long> _lastFlagMs = [];

        public object Lock { get; } = new();

        public long? LastAttackTimestamp { get; set; }

        public List<DateTime> StrikesUtc { get; } = [];

        public PacketFloodState PacketFlood { get; } = new();

        public UnattendedLoopState UnattendedLoop { get; } = new();

        /// <summary>Adds the time since the last attack and looks at the attack rhythm.</summary>
        public AntiCheatFlagResult EvaluateCadence(AntiCheatConfiguration cfg, bool isPlayedByTheGame, double? elapsedMs)
        {
            if (!cfg.DetectBotLikePlay || isPlayedByTheGame)
            {
                this._recentIntervalsMs.Clear();
                return AntiCheatFlagResult.None;
            }

            if (elapsedMs is { } elapsed)
            {
                this._recentIntervalsMs.Add(elapsed);
                var maxKeep = Math.Clamp(cfg.BotLikeSampleWindow, 4, 100);
                if (this._recentIntervalsMs.Count > maxKeep)
                {
                    this._recentIntervalsMs.RemoveRange(0, this._recentIntervalsMs.Count - maxKeep);
                }
            }

            return AntiCheatEngine.EvaluateBotLikeCadence(cfg, this._recentIntervalsMs);
        }

        /// <summary>Whether a signal may be written down now, or was a short time ago (the cooldown).</summary>
        public bool TryFlag(string signal, long nowMs, AntiCheatConfiguration cfg)
        {
            if (this._lastFlagMs.TryGetValue(signal, out var last) && nowMs - last < CooldownMs(cfg.BotLikeCooldownMinutes))
            {
                return false;
            }

            this._lastFlagMs[signal] = nowMs;
            return true;
        }

        public bool HasRecentBotLikeFlag(long nowMs, int cooldownMinutes)
        {
            lock (this.Lock)
            {
                return this._lastFlagMs.Any(f => f.Key != AntiCheatSignal.MultiWindow && nowMs - f.Value < CooldownMs(cooldownMinutes));
            }
        }

        private static long CooldownMs(int minutes) => Math.Clamp(minutes, 1, 1440) * 60_000L;
    }
}

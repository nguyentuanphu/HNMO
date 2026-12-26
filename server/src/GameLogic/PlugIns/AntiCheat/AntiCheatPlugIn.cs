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
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.PlugIns;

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
        if (!decision.Exceeded)
        {
            return;
        }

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

        if (decision.Allowed)
        {
            // Log only: a GM looks at the audit log; the player keeps playing.
            return;
        }

        LoginLimitsStore.RecordBlocked();
        var isVi = player.Culture.TwoLetterISOLanguageName == "vi";
        await player.ShowBlueMessageAsync(isVi ? decision.ReasonVi : decision.ReasonEn).ConfigureAwait(false);
        await player.DisconnectAsync().ConfigureAwait(false);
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
        (bool IsFlagged, string Reason) botEval = default;
        var shouldLogBotFlag = false;
        var strikeCount = 0;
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
            }

            tracker.LastAttackTimestamp = nowTimestamp;
            eval = AntiCheatEngine.EvaluateAttack(cfg, elapsedMs, attackSpeed, agility, tracker.StrikesUtc, nowUtc);
            strikeCount = tracker.StrikesUtc.Count;

            if (!eval.IsViolation && HostFeatureSource.IsAllowed(HostFeatureKeys.AdvancedAntiCheat))
            {
                botEval = AntiCheatEngine.EvaluateBotLikeCadence(cfg, tracker.RecentIntervalsMs);
                if (botEval.IsFlagged
                    && (tracker.LastBotLikeFlagUtc is null
                        || (nowUtc - tracker.LastBotLikeFlagUtc.Value).TotalMinutes >= Math.Max(1, cfg.BotLikeCooldownMinutes)))
                {
                    tracker.LastBotLikeFlagUtc = nowUtc;
                    shouldLogBotFlag = true;
                }
            }
        }

        if (shouldLogBotFlag)
        {
            var character = player.SelectedCharacter?.Name ?? string.Empty;
            var account = player.Account?.LoginName ?? string.Empty;
            this.GetStore(cfg).Append(
                new AntiCheatViolationEntry
                {
                    OccurredAtUtc = nowUtc,
                    Account = account,
                    Character = character,
                    IpAddress = AntiCheatEngine.NormalizeIp((player as IHasIpAddress)?.IpAddress),
                    ViolationType = "BotLikePlay",
                    Details = botEval.Reason ?? string.Empty,
                    ActionTaken = AntiCheatEngine.LoggedOnlyAction,
                },
                cfg.MaxAuditEntries);
            ActivityLog.ActivityLogPlugIn.Get(player.GameContext)?.RecordAntiCheat(player, "BotLikePlay", $"{botEval.Reason} Flag-only, not disconnected.");
            await NotifyGameMastersAsync(
                player.GameContext,
                $"[Anti-cheat] {character} ({account}): flagged for bot-like play (logged only, not disconnected).",
                $"[Chống gian lận] {character} ({account}): có dấu hiệu chơi như bot (chỉ ghi lại, không ngắt kết nối).").ConfigureAwait(false);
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

    private sealed class PlayerAttackTracker
    {
        public object Lock { get; } = new();

        public long LastAttackTimestamp { get; set; }

        public List<DateTime> StrikesUtc { get; } = [];

        public List<double> RecentIntervalsMs { get; } = [];

        public DateTime? LastBotLikeFlagUtc { get; set; }
    }
}

// <copyright file="S6EventsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.S6Events;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.DropRules;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.EventRewards;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Season 6 event &amp; token exchange plug-in (disabled by default): Last Man Standing scheduled PvP elimination,
/// Cherry Blossom Spirit exchange (<c>/blossom</c>), and Delgado Lucky Coin registration (<c>/luckycoin</c>).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.S6EventsPlugIn_Name), Description = nameof(PlugInResources.S6EventsPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8D5A31E9-72C4-4A18-9F6B-3E2D4C5A6B71")]
public sealed class S6EventsPlugIn :
    IPeriodicTaskPlugIn,
    IPlayerTalkToNpcPlugIn,
    IAttackableGotKilledPlugIn,
    IExtraKillDrop,
    IPlayerStateChangedPlugIn,
    IPlayerKillPenaltyExemptionPlugIn,
    ISupportCustomConfiguration<S6EventsConfiguration>,
    ISupportDefaultCustomConfiguration,
    IDisabledByDefault
{
    /// <summary>The kind of the waiting item/Zen reward rows of this plugin (see <see cref="EventRewardLedger"/>).</summary>
    internal const string WaitingRewardKind = "s6-event-reward";

    /// <summary>GrantedBy identifier recorded on CashShopCoinGrant records.</summary>
    public const string GrantedBy = "HNMO S6 Events";

    /// <summary>Monster definition number of Erohim (wave 3 Special Raid boss of Loren Deep).</summary>
    internal const short LorenDeepBossNumber = 295;

    private static readonly HashSet<int> GoldenMonsterNumbers = [.. new MountChain.MountChainConfiguration().GoldenMonsterNumbers];

    private readonly object _roundLock = new();
    private readonly ConcurrentDictionary<Player, int> _lmsContestants = new();

    /// <summary>The entry fee each contestant of the current registration paid, to refund it when the round is cancelled.</summary>
    private readonly ConcurrentDictionary<Player, int> _lmsPaidFees = new();
    private readonly ConcurrentDictionary<Monster, byte> _lorenMobs = new();
    private LmsPhase _lmsPhase = LmsPhase.Idle;
    private DateTime _phaseDeadlineUtc = DateTime.MinValue;

    /// <summary>The time of the next run, for each game server: they share this instance.</summary>
    private readonly PerServerSchedule _schedule = new();

    private IGameContext? _lmsHostContext;
    private IGameContext? _lorenHostContext;
    private string _activeRoundId = string.Empty;
    private bool _lorenActive;
    private LorenDeepEngine.AssaultType _lorenType;
    private int _lorenWave;
    private string _lorenRunId = string.Empty;
    private DateTime _lorenStartedUtc = DateTime.MinValue;
    private DateTime _lorenDeadlineUtc = DateTime.MinValue;
    private S6EventsStore? _store;
    private int _tickRunning;

    /// <summary>Live phase of the Last Man Standing event.</summary>
    public enum LmsPhase
    {
        /// <summary>No event currently open.</summary>
        Idle = 0,

        /// <summary>Registration open via <c>/lms</c>.</summary>
        Registration = 1,

        /// <summary>Combat round active.</summary>
        Fighting = 2,
    }

    /// <inheritdoc />
    public S6EventsConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the clock of the Christmas event; the tests set it.</summary>
    internal Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;

    /// <summary>Gets or sets the Season 9 realm check (tests); defaults to <see cref="HnmoSeasonInstance.IsSeasonNine"/>.</summary>
    internal Func<bool> IsSeasonNineRealm { get; set; } = static () => HnmoSeasonInstance.IsSeasonNine;

    /// <summary>Gets a value indicating whether an LMS registration or combat round is live.</summary>
    public bool IsLmsActive => this._lmsPhase != LmsPhase.Idle;

    /// <summary>Gets current LMS phase.</summary>
    public LmsPhase CurrentLmsPhase => this._lmsPhase;

    /// <summary>Gets count of currently surviving LMS contestants.</summary>
    public int CurrentContestantCount => this._lmsContestants.Count;

    /// <summary>Gets a value indicating whether a Loren Deep assault event is currently active.</summary>
    public bool IsLorenDeepActive => this._lorenActive;

    /// <summary>Gets active <see cref="S6EventsPlugIn"/> from <paramref name="gameContext"/>, if enabled in plug-in manager.</summary>
    /// <param name="gameContext">Game context.</param>
    /// <returns>Active instance or <c>null</c>.</returns>
    public static S6EventsPlugIn? Get(IGameContext gameContext) =>
        gameContext.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<S6EventsPlugIn>().FirstOrDefault();

    /// <summary>Immediately starts a Loren Deep assault event from the Admin Panel if enabled.</summary>
    /// <param name="gameContexts">Running game server contexts.</param>
    /// <returns>Status code (<c>Ok</c>, <c>AlreadyRunning</c>, <c>Disabled</c>, <c>ChannelOff</c>).</returns>
    public static async ValueTask<string> TriggerLorenDeepNowAsync(IEnumerable<IGameContext> gameContexts)
    {
        var contexts = gameContexts.ToList();
        if (contexts.Select(Get).FirstOrDefault(p => p?.Configuration is { Enabled: true, LorenDeepEnabled: true })?.Configuration is not { } cfg)
        {
            return "Disabled";
        }

        if (contexts.Any(c => Get(c) is { } other && other._lorenActive))
        {
            return "AlreadyRunning";
        }

        if (EventChannels.PickHost(contexts, cfg.GameServerId) is not { } ctx || Get(ctx) is not { } plugin)
        {
            return "ChannelOff";
        }

        await plugin.StartLorenDeepAsync(ctx, cfg, DateTime.UtcNow).ConfigureAwait(false);
        return "Ok";
    }

    /// <summary>Immediately opens LMS registration from the Admin Panel if enabled.</summary>
    /// <param name="gameContexts">Running game server contexts.</param>
    /// <returns>Status code (<c>Ok</c>, <c>AlreadyRunning</c>, <c>Disabled</c>, <c>ChannelOff</c>).</returns>
    public static async ValueTask<string> TriggerLmsNowAsync(IEnumerable<IGameContext> gameContexts)
    {
        var contexts = gameContexts.ToList();
        if (contexts.Select(Get).FirstOrDefault(p => p?.Configuration is { Enabled: true, LmsEnabled: true })?.Configuration is not { } cfg)
        {
            return "Disabled";
        }

        if (contexts.Any(c => Get(c) is { } other && other._lmsPhase != LmsPhase.Idle))
        {
            return "AlreadyRunning";
        }

        if (EventChannels.PickHost(contexts, cfg.GameServerId) is not { } ctx || Get(ctx) is not { } plugin)
        {
            return "ChannelOff";
        }

        await plugin.StartLmsRegistrationAsync(ctx, cfg).ConfigureAwait(false);
        return "Ok";
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new S6EventsConfiguration();

    /// <inheritdoc />
    public void ForceStart() => this._schedule.ForceStart();

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        if (this.Configuration is not { Enabled: true } cfg || (!cfg.LmsEnabled && !cfg.LorenDeepEnabled))
        {
            return;
        }

        var role = EventChannels.RoleOf(gameContext, cfg.GameServerId);
        var ownsLms = this._lmsPhase != LmsPhase.Idle && IsRunningHost(gameContext, this._lmsHostContext, role);
        var ownsLoren = this._lorenActive && IsRunningHost(gameContext, this._lorenHostContext, role);
        if (role == EventChannels.Role.None && !ownsLms && !ownsLoren)
        {
            return;
        }

        if (!this._schedule.TryStartRun(gameContext, TimeSpan.FromSeconds(5)))
        {
            return;
        }

        if (Interlocked.Exchange(ref this._tickRunning, 1) == 1)
        {
            return;
        }

        var nowUtc = DateTime.UtcNow;
        try
        {
            if (cfg.LmsEnabled)
            {
                if (this._lmsPhase == LmsPhase.Idle)
                {
                    var slotKey = S6EventsEngine.ResolveDueScheduleSlot(cfg.LmsDailyTimes, cfg.TimeZone, nowUtc);
                    if (slotKey is not null && this.IsHeldHere(gameContext, cfg, "lms", slotKey) && this.GetStore(cfg).TryClaimScheduleSlot(slotKey))
                    {
                        await this.StartLmsRegistrationAsync(gameContext, cfg).ConfigureAwait(false);
                        this._lmsHostContext = gameContext;
                    }
                }
                else if (ownsLms && this._lmsPhase == LmsPhase.Registration && nowUtc >= this._phaseDeadlineUtc)
                {
                    await this.BeginLmsFightOrCancelAsync(gameContext, cfg).ConfigureAwait(false);
                }
                else if (ownsLms && this._lmsPhase == LmsPhase.Fighting)
                {
                    await this.RemoveLmsLeaversAsync(cfg).ConfigureAwait(false);
                    await this.CheckLmsCompletionAsync(gameContext, cfg, timedOut: nowUtc >= this._phaseDeadlineUtc).ConfigureAwait(false);
                }

                if (this._lmsPhase == LmsPhase.Idle)
                {
                    this._lmsHostContext = null;
                }
            }

            if (cfg.LorenDeepEnabled)
            {
                await this.TickLorenDeepAsync(gameContext, cfg, nowUtc, ownsLoren).ConfigureAwait(false);
            }
        }
        finally
        {
            Interlocked.Exchange(ref this._tickRunning, 0);
        }
    }

    /// <inheritdoc />
    /// <remarks>Killing the other contestants is what the round is about, so it makes nobody a murderer.</remarks>
    public void CheckExemption(Player attacker, Player defender, PlayerKillPenaltyExemptionArgs eventArgs)
    {
        if (this._lmsPhase == LmsPhase.Fighting
            && this.Configuration is { Enabled: true, LmsEnabled: true } cfg
            && this._lmsContestants.ContainsKey(attacker)
            && this._lmsContestants.ContainsKey(defender)
            && IsInArena(attacker, cfg)
            && IsInArena(defender, cfg))
        {
            eventArgs.IsExempted = true;
        }
    }

    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (eventArgs.HasBeenHandled || this.Configuration is not { Enabled: true } cfg || npc.Definition is null)
        {
            return;
        }

        if (!ClassicRules.Active && !Arena.ArenaRules.Active && cfg.CherryBlossomEnabled && npc.Definition.Number == cfg.CherryBlossomNpcNumber)
        {
            await this.ExchangeTokensAsync(player, cfg, isCherryBlossom: true, requestedCount: 0).ConfigureAwait(false);
            eventArgs.HasBeenHandled = true;
            eventArgs.LeavesDialogOpen = false;
        }
        else if (!ClassicRules.Active && !Arena.ArenaRules.Active && cfg.LuckyCoinEnabled && npc.Definition.Number == cfg.LuckyCoinNpcNumber)
        {
            await this.ExchangeTokensAsync(player, cfg, isCherryBlossom: false, requestedCount: 0).ConfigureAwait(false);
            eventArgs.HasBeenHandled = true;
            eventArgs.LeavesDialogOpen = false;
        }
        else if (cfg.MiningEnabled && npc.Definition.Number is 605 or 606 or 607)
        {
            await this.PerformMiningAttemptAsync(player, cfg, (MiningTwinkleType)npc.Definition.Number, stage: 1).ConfigureAwait(false);
            eventArgs.HasBeenHandled = true;
            eventArgs.LeavesDialogOpen = false;
        }
        else if (cfg.XMasEnabled && npc.Definition.Number == 467)
        {
            await this.HandleXMasCommandAsync(player).ConfigureAwait(false);
            eventArgs.HasBeenHandled = true;
            eventArgs.LeavesDialogOpen = false;
        }
        else if (cfg.XMasEnabled && npc.Definition.Number is >= 468 and <= 475)
        {
            if (await this.IsXMasOpenAsync(player, cfg).ConfigureAwait(false))
            {
                await this.ApplySantaBuffAsync(player, cfg, npc.Definition.Number).ConfigureAwait(false);
            }

            eventArgs.HasBeenHandled = true;
            eventArgs.LeavesDialogOpen = false;
        }
    }

    /// <inheritdoc />
    /// <remarks>A Lucky Coin of a golden monster, else a MuRummy card piece (Season 9 only), with the chances of the settings.</remarks>
    public Item? RollExtraDrop(IGameContext gameContext, MonsterDefinition monster, IRandomizer randomizer)
        => this.RollLuckyCoin(gameContext, monster, randomizer) ?? this.RollCardPiece(gameContext, randomizer);

    /// <summary>Rolls a Lucky Coin, when the monster is a golden one. Classic 0.97d has no such coin.</summary>
    private TemporaryItem? RollLuckyCoin(IGameContext gameContext, MonsterDefinition monster, IRandomizer randomizer)
        => this.Configuration is { Enabled: true, LuckyCoinEnabled: true, LuckyCoinDropRatePer10k: > 0 } cfg
           && !ClassicRules.Active
           && !Arena.ArenaRules.Active
           && GoldenMonsterNumbers.Contains(monster.Number)
           && randomizer.NextInt(0, 10_000) < cfg.LuckyCoinDropRatePer10k
           && gameContext.Configuration.Items.FirstOrDefault(i => i.Group == cfg.LuckyCoinItemGroup && i.Number == cfg.LuckyCoinItemNumber) is { IsActive: true } coin
            ? new TemporaryItem { Definition = coin, Durability = 1 }
            : null;

    private TemporaryItem? RollCardPiece(IGameContext gameContext, IRandomizer randomizer)
        => this.IsSeasonNineRealm()
           && this.Configuration is { Enabled: true, MuRummyEnabled: true, MuRummyCardPieceDropRatePer10k: > 0 } cfg
           && randomizer.NextInt(0, 10_000) < cfg.MuRummyCardPieceDropRatePer10k
           && gameContext.Configuration.Items.FirstOrDefault(i => i.Group == 14 && i.Number == 215) is { IsActive: true } cardPieceDef
            ? new TemporaryItem { Definition = cardPieceDef, Durability = 1 }
            : null;

    /// <inheritdoc />
    public async ValueTask AttackableGotKilledAsync(IAttackable killed, IAttacker? killer)
    {
        if (this.Configuration is not { Enabled: true } cfg)
        {
            return;
        }

        if (killed is Monster killedMonster
            && killedMonster.CurrentMap is { } map
            && killer.GetResponsiblePlayer() is { } monsterKiller
            && this.RollExtraDrop(monsterKiller.GameContext, killedMonster.Definition, Rand.GetRandomizer()) is { } dropped)
        {
            var isCardPiece = dropped.Definition is { Group: 14, Number: 215 };
            var routedToEventBag = false;
            if (isCardPiece
                && EventInventory.EventInventoryStore.IsActiveForPlayer(monsterKiller)
                && monsterKiller.SelectedCharacter is { } eiChar
                && eiChar.Id != Guid.Empty
                && monsterKiller.Account is { } eiAccount
                && eiAccount.GetId() is var eiAccountId
                && eiAccountId != Guid.Empty)
            {
                var eiRes = await EventInventory.EventInventoryStore.AddItemAsync(
                    monsterKiller.GameContext.PersistenceContextProvider,
                    monsterKiller.GameContext.Configuration,
                    eiAccountId,
                    eiChar.Id,
                    dropped,
                    source: "mu_rummy",
                    gameContext: monsterKiller.GameContext).ConfigureAwait(false);
                if (eiRes.Succeeded || string.Equals(eiRes.Error, "uncertain", StringComparison.OrdinalIgnoreCase))
                {
                    if (!eiRes.Succeeded)
                    {
                        monsterKiller.Logger.LogError("Event Inventory drop for {Player} (MuRummy card piece) returned uncertain; not dropping on the ground to avoid duplication.", monsterKiller.Name);
                    }

                    routedToEventBag = true;
                }
            }

            if (!routedToEventBag)
            {
                var origin = isCardPiece ? "MuRummy card piece" : "Lucky Coin";
                ItemTraceHelper.RecordFloorDrop(dropped, HNMO.Interfaces.ItemOriginKinds.Event, origin, map.Definition?.Name.ValueInNeutralLanguage, killedMonster.Definition.Designation.ValueInNeutralLanguage);
                var owners = monsterKiller.Party?.PartyList.AsEnumerable() ?? monsterKiller.GetAsEnumerable();
                await map.AddAsync(new DroppedItem(dropped, killedMonster.Position, map, null, owners)).ConfigureAwait(false);
            }
        }

        if (killed is Monster lorenMob
            && this._lorenActive
            && this._lorenMobs.TryRemove(lorenMob, out _)
            && cfg.LorenDeepEnabled
            && lorenMob.Definition.Number == LorenDeepBossNumber
            && killer.GetResponsiblePlayer() is { } lorenBossSlayer
            && !Bots.BotFairnessRules.IsBot(lorenBossSlayer))
        {
            var lorenRunId = string.IsNullOrEmpty(this._lorenRunId)
                ? Guid.NewGuid().ToString("N")[..12]
                : this._lorenRunId;
            await EventExtraPrizeService.GrantForEventAsync(
                lorenBossSlayer.GameContext,
                cfg.LorenDeepExtraPrize,
                "s6-lorendeep",
                lorenRunId,
                [lorenBossSlayer],
                [lorenBossSlayer],
                hasSeparateWinner: false,
                "Loren Deep Boss (Erohim)",
                "Boss Xâm Lăng Loren Deep (Erohim)").ConfigureAwait(false);
        }

        if (!cfg.LmsEnabled || this._lmsPhase != LmsPhase.Fighting)
        {
            return;
        }

        if (killed is not Player victim || !this._lmsContestants.TryRemove(victim, out _))
        {
            return;
        }

        if (killer.GetResponsiblePlayer() is { } killerPlayer && this._lmsContestants.ContainsKey(killerPlayer))
        {
            this._lmsContestants.AddOrUpdate(killerPlayer, 1, (_, count) => count + 1);
        }

        await this.SendLocalizedBlueAsync(
            victim,
            "You have been eliminated from Last Man Standing!",
            "Bạn đã bị loại khỏi Chiến Trường Sinh Tử (LMS)!").ConfigureAwait(false);
        await this.WarpBackToSafezoneAsync(victim, cfg).ConfigureAwait(false);
        await this.CheckLmsCompletionAsync(victim.GameContext, cfg, timedOut: false).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (this.Configuration is not { Enabled: true } cfg)
        {
            return;
        }

        if (currentState == PlayerState.EnteredWorld)
        {
            await this.DeliverWaitingGoodsAsync(player, cfg, announce: true).ConfigureAwait(false);
            return;
        }

        if (currentState.IsDisconnectedOrFinished() && this._lmsContestants.TryRemove(player, out _))
        {
            // A contestant who leaves gives up the entry, like at the gate of a mini game.
            this._lmsPaidFees.TryRemove(player, out _);

            if (this._lmsPhase == LmsPhase.Fighting)
            {
                await this.CheckLmsCompletionAsync(player.GameContext, cfg, timedOut: false).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Handles <c>/lms</c> chat command (registration or live status).</summary>
    /// <param name="player">Issuing player.</param>
    /// <returns>A task representing the command execution.</returns>
    public async ValueTask HandleLmsCommandAsync(Player player)
    {
        if (this.Configuration is not { Enabled: true, LmsEnabled: true } cfg)
        {
            await this.SendLocalizedBlueAsync(player, "Last Man Standing is not enabled.", "Chiến Trường Sinh Tử chưa được bật.").ConfigureAwait(false);
            return;
        }

        if (this._lmsPhase == LmsPhase.Idle)
        {
            if (await this.TellOtherChannelAsync(player, other => other.IsLmsActive).ConfigureAwait(false))
            {
                return;
            }

            var next = string.Join(", ", cfg.LmsDailyTimes);
            await this.SendLocalizedBlueAsync(
                player,
                $"Last Man Standing is closed. Daily times ({cfg.TimeZone}): {next}.",
                $"Chiến Trường Sinh Tử đang đóng. Lịch hàng ngày ({cfg.TimeZone}): {next}.").ConfigureAwait(false);
            return;
        }

        if (this._lmsPhase == LmsPhase.Fighting)
        {
            await this.SendLocalizedBlueAsync(
                player,
                $"Last Man Standing is already in progress ({this._lmsContestants.Count} survivors left).",
                $"Chiến Trường Sinh Tử đang diễn ra (còn {this._lmsContestants.Count} người sống sót).").ConfigureAwait(false);
            return;
        }

        if (!player.IsAlive || player.BackupInventory is not null || player.DuelRoom is not null || player.CurrentMiniGame is not null)
        {
            await this.SendLocalizedBlueAsync(
                player,
                "Cannot enter Last Man Standing while dead, trading/mixing, in a duel, or in a mini-game.",
                "Không thể vào Chiến Trường Sinh Tử khi đang chết, giao dịch/ép đồ, đấu tay đôi hoặc trong sự kiện khác.").ConfigureAwait(false);
            return;
        }

        var level = Math.Max(
            (int)(player.Attributes?[Attributes.Stats.TotalLevel] ?? 0),
            (int)(player.Attributes?[Attributes.Stats.Level] ?? 0));
        if (level < cfg.LmsMinLevel)
        {
            await this.SendLocalizedBlueAsync(
                player,
                $"You need at least level {cfg.LmsMinLevel} to enter Last Man Standing.",
                $"Cần đạt ít nhất cấp {cfg.LmsMinLevel} để tham gia Chiến Trường Sinh Tử.").ConfigureAwait(false);
            return;
        }

        if (this._lmsContestants.ContainsKey(player))
        {
            await this.SendLocalizedBlueAsync(player, "You are already registered for Last Man Standing.", "Bạn đã đăng ký Chiến Trường Sinh Tử rồi.").ConfigureAwait(false);
            return;
        }

        if (cfg.LmsEntryFeeZen > 0)
        {
            if (!player.TryRemoveMoney(cfg.LmsEntryFeeZen))
            {
                await this.SendLocalizedBlueAsync(
                    player,
                    $"Need {cfg.LmsEntryFeeZen:N0} Zen to join Last Man Standing.",
                    $"Cần {cfg.LmsEntryFeeZen:N0} Zen để vào Chiến Trường Sinh Tử.").ConfigureAwait(false);
                return;
            }

            await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
            this._lmsPaidFees[player] = cfg.LmsEntryFeeZen;
        }

        this._lmsContestants.TryAdd(player, 0);
        await this.WarpToArenaAsync(player, cfg).ConfigureAwait(false);
        await this.SendLocalizedBlueAsync(
            player,
            $"Entered Last Man Standing! Contestants waiting: {this._lmsContestants.Count}.",
            $"Đã vào Chiến Trường Sinh Tử! Số người tham gia: {this._lmsContestants.Count}.").ConfigureAwait(false);
    }

    /// <summary>Performs a Cherry Blossom (<c>isCherryBlossom == true</c>) or Lucky Coin exchange for <paramref name="player"/>.</summary>
    /// <param name="player">Requesting player.</param>
    /// <param name="isCherryBlossom">True for Cherry Blossom, false for Delgado Lucky Coin.</param>
    /// <param name="requestedCount">Optional explicit tier quantity (0 = auto highest affordable).</param>
    /// <returns>True when an exchange succeeded and items were consumed.</returns>
    public async ValueTask<bool> HandleExchangeCommandAsync(Player player, bool isCherryBlossom, int requestedCount)
    {
        if (this.Configuration is not { Enabled: true } cfg)
        {
            await this.SendLocalizedBlueAsync(player, "Season 6 exchanges are disabled on this server.", "Tính năng đổi thưởng Season 6 đang tắt.").ConfigureAwait(false);
            return false;
        }

        return await this.ExchangeTokensAsync(player, cfg, isCherryBlossom, requestedCount).ConfigureAwait(false);
    }

    /// <summary>Handles <c>/loren</c> command reporting Loren Deep schedule and wave state.</summary>
    /// <param name="player">Issuing player.</param>
    /// <returns>A task representing the command handling.</returns>
    public async ValueTask HandleLorenCommandAsync(Player player)
    {
        if (this.Configuration is not { Enabled: true, LorenDeepEnabled: true } cfg)
        {
            await this.SendLocalizedBlueAsync(player, "Loren Deep is disabled on this server.", "Sự kiện Loren Deep chưa được bật.").ConfigureAwait(false);
            return;
        }

        if (this._lorenActive)
        {
            var typeEn = this._lorenType == LorenDeepEngine.AssaultType.SpecialRaid ? "Special Raid" : "Common Assault";
            var typeVi = this._lorenType == LorenDeepEngine.AssaultType.SpecialRaid ? "Tập Kích Đặc Biệt" : "Tổng Tấn Công";
            await this.SendLocalizedBlueAsync(
                player,
                $"Loren Deep active ({typeEn}) — Wave {this._lorenWave}/3 on Valley of Loren!",
                $"Loren Deep đang diễn ra ({typeVi}) — Đợt {this._lorenWave}/3 tại Thung Lũng Loren!").ConfigureAwait(false);
            return;
        }

        if (await this.TellOtherChannelAsync(player, other => other.IsLorenDeepActive).ConfigureAwait(false))
        {
            return;
        }

        var next = string.Join(", ", cfg.LorenDeepDailyTimes);
        await this.SendLocalizedBlueAsync(
            player,
            $"Loren Deep schedule ({cfg.TimeZone}): {next}.",
            $"Lịch Loren Deep ({cfg.TimeZone}): {next}.").ConfigureAwait(false);
    }

    /// <summary>Handles <c>/mine repair</c>; without it, tells the player to talk to a mine.</summary>
    /// <param name="player">Player.</param>
    /// <param name="command">Raw command text.</param>
    /// <returns>True if handled.</returns>
    public async ValueTask<bool> HandleMineCommandAsync(Player player, string command)
    {
        if (this.Configuration is not { Enabled: true, MiningEnabled: true } cfg)
        {
            await this.SendLocalizedBlueAsync(player, "Mining System is disabled on this server.", "Hệ thống Đào Khoáng đang tắt.").ConfigureAwait(false);
            return false;
        }

        var tokens = (command ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length > 1 && string.Equals(tokens[1], "repair", StringComparison.OrdinalIgnoreCase))
        {
            return await this.RepairPandoraPickAsync(player, cfg).ConfigureAwait(false);
        }

        // The size and the stage belong to the mine, so mining itself only starts by talking to it.
        await this.SendLocalizedBlueAsync(
            player,
            "Talk to a mine to dig. Use /mine repair to repair the Pandora Pick.",
            "Hãy nói chuyện với mỏ để đào. Dùng /mine repair để sửa Cuốc Pandora.").ConfigureAwait(false);
        return false;
    }

    /// <summary>Returns whether the player's UI culture is Vietnamese.</summary>
    /// <param name="player">Player.</param>
    /// <returns>True when Vietnamese.</returns>
    public static bool IsVietnamese(Player player) =>
        string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);

    /// <summary>Handles <c>HnmoMuRummyCommand</c> (<c>F5 6C</c>) and sends <c>HnmoMuRummyState</c> (<c>F5 6D</c>).</summary>
    /// <param name="player">Player.</param>
    /// <param name="json">JSON command payload.</param>
    /// <returns>True when command mutated game/inventory state.</returns>
    public async ValueTask<bool> HandleRummyPacketAsync(Player player, string? json)
    {
        string action = "status";
        int[]? slots = null;
        int? expectedRevision = null;
        var invalidJson = false;

        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                invalidJson = true;
            }
            else
            {
                if (root.TryGetProperty("action", out var actionProp) && actionProp.ValueKind == JsonValueKind.String)
                {
                    action = (actionProp.GetString() ?? "status").Trim().ToLowerInvariant();
                }

                if (root.TryGetProperty("rev", out var revProp) && revProp.ValueKind == JsonValueKind.Number && revProp.TryGetInt32(out var revVal))
                {
                    expectedRevision = revVal;
                }

                if (root.TryGetProperty("slots", out var slotsProp) && slotsProp.ValueKind == JsonValueKind.Array)
                {
                    var list = new List<int>(3);
                    foreach (var item in slotsProp.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out var idx))
                        {
                            invalidJson = true;
                            break;
                        }

                        list.Add(idx);
                    }

                    slots = list.ToArray();
                }
            }
        }
        catch (JsonException)
        {
            invalidJson = true;
        }

        if (!this.IsSeasonNineRealm() || this.Configuration is not { Enabled: true, MuRummyEnabled: true } cfg)
        {
            var disabledMsg = IsVietnamese(player) ? "Sự kiện Mu Rummy đang tắt." : "Mu Rummy is disabled on this server.";
            await SendMuRummyStatePacketAsync(player, action, ok: false, enabled: false, error: "disabled", disabledMsg, cfg: null, game: null, reward: null).ConfigureAwait(false);
            return false;
        }

        if (invalidJson)
        {
            var charNameInvalid = player.SelectedCharacter?.Name ?? string.Empty;
            var currentInvalid = this.GetStore(cfg).GetMuRummyGame(charNameInvalid);
            var invalidMsg = IsVietnamese(player) ? "Yêu cầu Mu Rummy không hợp lệ." : "Invalid Mu Rummy request.";
            await SendMuRummyStatePacketAsync(player, action, ok: false, enabled: true, error: "invalid", invalidMsg, cfg, currentInvalid, reward: null).ConfigureAwait(false);
            return false;
        }

        var outcome = await this.ExecuteRummyActionAsync(player, cfg, action, slots, expectedRevision).ConfigureAwait(false);
        var current = this.GetStore(cfg).GetMuRummyGame(player.SelectedCharacter?.Name ?? string.Empty);
        var message = IsVietnamese(player) ? outcome.MessageVi : outcome.MessageEn;
        await SendMuRummyStatePacketAsync(player, action, outcome.Ok, enabled: true, outcome.Error, message, cfg, current, outcome.Reward).ConfigureAwait(false);
        return outcome.Mutated;
    }

    /// <summary>Handles <c>/rummy</c> subcommands: combine, start, status, match i j k, throw i, finish.</summary>
    /// <param name="player">Player.</param>
    /// <param name="command">Raw command text.</param>
    /// <returns>True when command mutated game/inventory state.</returns>
    public async ValueTask<bool> HandleRummyCommandAsync(Player player, string command)
    {
        if (!this.IsSeasonNineRealm() || this.Configuration is not { Enabled: true, MuRummyEnabled: true } cfg)
        {
            await this.SendLocalizedBlueAsync(player, "Mu Rummy is disabled on this server.", "Sự kiện Mu Rummy đang tắt.").ConfigureAwait(false);
            return false;
        }

        var tokens = (command ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var sub = tokens.Length > 1 ? tokens[1].ToLowerInvariant() : "status";
        int[]? slots = null;
        if (sub == "match")
        {
            if (tokens.Length < 5
                || !int.TryParse(tokens[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var i0)
                || !int.TryParse(tokens[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var i1)
                || !int.TryParse(tokens[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var i2))
            {
                await this.SendLocalizedBlueAsync(player, "Usage: /rummy match <1..5> <1..5> <1..5>", "Cú pháp: /rummy match <1..5> <1..5> <1..5>").ConfigureAwait(false);
                return false;
            }

            slots = [i0, i1, i2];
        }
        else if (sub == "throw")
        {
            if (tokens.Length < 3 || !int.TryParse(tokens[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var card))
            {
                await this.SendLocalizedBlueAsync(player, "Usage: /rummy throw <1..5>", "Cú pháp: /rummy throw <1..5>").ConfigureAwait(false);
                return false;
            }

            slots = [card];
        }

        var outcome = await this.ExecuteRummyActionAsync(player, cfg, sub, slots, expectedRevision: null).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(outcome.MessageEn))
        {
            await this.SendLocalizedBlueAsync(player, outcome.MessageEn, outcome.MessageVi).ConfigureAwait(false);
        }

        if (outcome.SendChatStatus && this.GetStore(cfg).GetMuRummyGame(player.SelectedCharacter?.Name ?? string.Empty) is { } active)
        {
            await this.SendRummyStatusAsync(player, active).ConfigureAwait(false);
        }

        return outcome.Mutated;
    }

    private static async ValueTask SendMuRummyStatePacketAsync(
        Player player,
        string action,
        bool ok,
        bool enabled,
        string? error,
        string message,
        S6EventsConfiguration? cfg,
        MuRummyGameState? game,
        string? reward)
    {
        var pieces = S6EventsEngine.CountStackedItems(player.Inventory, 14, 215);
        var decks = S6EventsEngine.CountStackedItems(player.Inventory, 14, 216);
        var hand = game is null
            ? Array.Empty<object>()
            : game.Hand.Select(c => (object)new { color = (int)c.Color, number = (int)c.Number }).ToArray();
        var payload = JsonSerializer.Serialize(new
        {
            action,
            ok,
            enabled,
            error,
            message,
            pieces,
            requiredPieces = cfg?.MuRummyRequiredPieces ?? 24,
            decks,
            active = game is not null,
            rev = game?.Revision ?? 0,
            score = game?.Score ?? 0,
            deckLeft = game?.Deck.Count ?? 0,
            rewardScoreFirst = cfg?.MuRummyRewardScoreFirst ?? 250,
            rewardScoreSecond = cfg?.MuRummyRewardScoreSecond ?? 400,
            hand,
            reward,
        });
        await player.InvokeViewPlugInAsync<IHnmoS9ServerFeaturesViewPlugIn>(p => p.ShowMuRummyStateAsync(payload)).ConfigureAwait(false);
    }

    private async ValueTask<(bool Ok, bool Mutated, string? Error, string MessageEn, string MessageVi, string? Reward, bool SendChatStatus)> ExecuteRummyActionAsync(
        Player player,
        S6EventsConfiguration cfg,
        string sub,
        int[]? slots,
        int? expectedRevision)
    {
        var charName = player.SelectedCharacter?.Name ?? string.Empty;
        var store = this.GetStore(cfg);

        switch (sub)
        {
            case "combine":
            {
                var pieces = S6EventsEngine.CountUsableStackedItems(player, 14, 215);
                if (pieces < cfg.MuRummyRequiredPieces)
                {
                    await PlayerActions.Items.ItemCosts.TellLockedAsync(player, i => i.Definition is { Group: 14, Number: 215 }).ConfigureAwait(false);
                    return (
                        false,
                        false,
                        "insufficient_pieces",
                        $"Need {cfg.MuRummyRequiredPieces} Card Pieces (have {pieces}).",
                        $"Cần {cfg.MuRummyRequiredPieces} Mảnh bài (hiện có {pieces}).",
                        null,
                        false);
                }

                if (!S6EventsEngine.IsItemAvailable(player.GameContext, 14, 216, 1))
                {
                    player.Logger.LogWarning("S6 events: the card deck is unavailable in this realm; the pieces aren't taken.");
                    return (
                        false,
                        false,
                        "consume_failed",
                        "The card deck is not available on this server.",
                        "Bộ bài hiện không có trên server này.",
                        null,
                        false);
                }

                var (piecesTaken, boundPieces) = await S6EventsEngine.TryConsumeStackedItemsKeepingBoundAsync(player, 14, 215, cfg.MuRummyRequiredPieces).ConfigureAwait(false);
                if (!piecesTaken)
                {
                    return (
                        false,
                        false,
                        "consume_failed",
                        "Could not consume Card Pieces.",
                        "Không thể trừ Mảnh bài.",
                        null,
                        false);
                }

                await this.DeliverRewardAsync(
                    player.GameContext,
                    player,
                    player.Account?.LoginName ?? string.Empty,
                    charName,
                    0,
                    0,
                    CashShopCoinType.WCoinC,
                    14,
                    216,
                    0,
                    1,
                    $"Card Deck combined from {cfg.MuRummyRequiredPieces} Card Pieces",
                    $"Ghép Bộ bài Rummy từ {cfg.MuRummyRequiredPieces} Mảnh bài",
                    cfg,
                    $"s6-rummy-deck-{Guid.NewGuid():N}",
                    boundPieces).ConfigureAwait(false);
                return (
                    true,
                    true,
                    null,
                    $"Combined {cfg.MuRummyRequiredPieces} Card Pieces into 1 Card Deck!",
                    $"Đã ghép {cfg.MuRummyRequiredPieces} Mảnh bài thành 1 Bộ bài Rummy!",
                    null,
                    false);
            }

            case "start":
            {
                if (store.GetMuRummyGame(charName) is not null)
                {
                    return (true, false, null, string.Empty, string.Empty, null, true);
                }

                var (deckTaken, boundDeck) = await S6EventsEngine.TryConsumeStackedItemsKeepingBoundAsync(player, 14, 216, 1).ConfigureAwait(false);
                if (!deckTaken)
                {
                    return (
                        false,
                        false,
                        "no_deck",
                        "Need 1 Card Deck (14-216) to start Mu Rummy (/rummy combine).",
                        "Cần 1 Bộ bài Rummy (14-216) để bắt đầu (/rummy combine).",
                        null,
                        false);
                }

                // K3: the game's reward comes at "finish"; a bound deck is kept in a saved marker until then.
                // A game started with a free deck is free: a marker left from before (a crash, or a game reset by the
                // host) is closed first.
                PlayerActions.Items.BoundItemInheritance.TakePending(RummyBoundKey(player));
                PlayerActions.Items.BoundItemInheritance.AddPending(RummyBoundKey(player), boundDeck, "MuRummy");

                var fresh = MuRummyEngine.CreateNewGame(max => Rand.NextInt(0, max));
                store.SaveMuRummyGame(charName, fresh);
                return (true, true, null, "Mu Rummy started!", "Đã bắt đầu ván Mu Rummy!", null, true);
            }

            case "match":
            {
                var game = store.GetMuRummyGame(charName);
                if (game is null)
                {
                    return (
                        false,
                        false,
                        "no_game",
                        "No active Mu Rummy game. Type /rummy start.",
                        "Chưa có ván Mu Rummy nào. Gõ /rummy start.",
                        null,
                        false);
                }

                if (expectedRevision is { } rev && rev != game.Revision)
                {
                    return (
                        false,
                        false,
                        "stale_revision",
                        "Hand state changed; refreshed from server.",
                        "Trạng thái bài đã thay đổi; đã làm mới từ server.",
                        null,
                        false);
                }

                if (slots is not { Length: 3 }
                    || slots[0] == slots[1] || slots[0] == slots[2] || slots[1] == slots[2]
                    || slots[0] < 1 || slots[0] > game.Hand.Count
                    || slots[1] < 1 || slots[1] > game.Hand.Count
                    || slots[2] < 1 || slots[2] > game.Hand.Count)
                {
                    return (
                        false,
                        false,
                        "invalid_slots",
                        "Select 3 distinct valid card slots.",
                        "Hãy chọn 3 ô bài hợp lệ khác nhau.",
                        null,
                        false);
                }

                var pts = MuRummyEngine.TryPlayMeld(game, slots[0] - 1, slots[1] - 1, slots[2] - 1);
                if (pts <= 0)
                {
                    return (
                        false,
                        false,
                        "invalid_meld",
                        "Selected cards do not form a valid meld.",
                        "3 lá bài đã chọn chưa tạo thành bộ hợp lệ.",
                        null,
                        false);
                }

                store.SaveMuRummyGame(charName, game);
                return (
                    true,
                    true,
                    null,
                    $"Meld matched for +{pts} pts! Total score: {game.Score}.",
                    $"Ăn bộ +{pts} điểm! Tổng điểm: {game.Score}.",
                    null,
                    true);
            }

            case "throw":
            {
                var game = store.GetMuRummyGame(charName);
                if (game is null)
                {
                    return (false, false, "no_game", "No active Mu Rummy game. Type /rummy start.", "Chưa có ván Mu Rummy nào. Gõ /rummy start.", null, false);
                }

                if (expectedRevision is { } rev && rev != game.Revision)
                {
                    return (false, false, "stale_revision", "Hand state changed; refreshed from server.", "Trạng thái bài đã thay đổi; đã làm mới từ server.", null, false);
                }

                if (slots is not { Length: 1 } || !MuRummyEngine.TryDiscard(game, slots[0] - 1))
                {
                    return (false, false, "invalid_slots", "Select 1 card to throw away.", "Hãy chọn 1 lá bài để bỏ.", null, false);
                }

                store.SaveMuRummyGame(charName, game);
                return (true, true, null, $"Card thrown away. Cards left in the deck: {game.Deck.Count}.", $"Đã bỏ lá bài. Bài còn lại: {game.Deck.Count}.", null, true);
            }

            case "finish":
            {
                var game = store.GetMuRummyGame(charName);
                if (game is null)
                {
                    return (
                        false,
                        false,
                        "no_game",
                        "No active Mu Rummy game.",
                        "Chưa có ván Mu Rummy đang chơi.",
                        null,
                        false);
                }

                var finalScore = game.Score;
                var gameId = string.IsNullOrWhiteSpace(game.GameId) ? Guid.NewGuid().ToString("N") : game.GameId;
                var rummyBoundKey = RummyBoundKey(player);
                var boundGame = PlayerActions.Items.BoundItemInheritance.Keep(PlayerActions.Items.BoundItemInheritance.FindBound(rummyBoundKey), "MuRummy");
                var reward = MuRummyEngine.ResolveReward(finalScore, cfg.MuRummyRewardScoreFirst, cfg.MuRummyRewardScoreSecond, Rand.NextDouble());
                await this.DeliverRewardAsync(
                    player.GameContext,
                    player,
                    player.Account?.LoginName ?? string.Empty,
                    charName,
                    reward.Zen,
                    0,
                    CashShopCoinType.WCoinC,
                    reward.ItemGroup,
                    reward.ItemNumber,
                    reward.ItemLevel,
                    reward.ItemCount,
                    reward.ReasonEn,
                    reward.ReasonVi,
                    cfg,
                    $"s6-rummy-fin-{gameId}",
                    boundGame).ConfigureAwait(false);
                if (!HNMO.GameLogic.PlugIns.Arena.ArenaRules.Active && !ClassicRules.Active)
                {
                    await EventExtraPrizeService.GrantForEventAsync(
                        player.GameContext,
                        cfg.MuRummyExtraPrize,
                        "s6-rummy",
                        gameId,
                        [player],
                        [player],
                        hasSeparateWinner: false,
                        "Mu Rummy",
                        "Mu Rummy").ConfigureAwait(false);
                }

                PlayerActions.Items.BoundItemInheritance.TakePending(rummyBoundKey);
                store.SaveMuRummyGame(charName, null);
                var rewardText = IsVietnamese(player) ? reward.ReasonVi : reward.ReasonEn;
                return (
                    true,
                    true,
                    null,
                    $"Mu Rummy finished (Score {finalScore}) -> Reward: {reward.ReasonEn}!",
                    $"Kết thúc Mu Rummy (Điểm {finalScore}) -> Phần thưởng: {reward.ReasonVi}!",
                    rewardText,
                    false);
            }

            default:
            {
                var game = store.GetMuRummyGame(charName);
                if (game is null)
                {
                    var pieces = S6EventsEngine.CountStackedItems(player.Inventory, 14, 215);
                    return (
                        true,
                        false,
                        null,
                        $"Mu Rummy: {pieces}/{cfg.MuRummyRequiredPieces} Card Pieces. Use /rummy combine or /rummy start.",
                        $"Mu Rummy: có {pieces}/{cfg.MuRummyRequiredPieces} Mảnh bài. Dùng /rummy combine hoặc /rummy start.",
                        null,
                        false);
                }

                return (true, false, null, string.Empty, string.Empty, null, true);
            }
        }
    }

    /// <summary>Handles <c>/xmas</c> or Snowman (467) talk for Christmas seasonal gift and buff.</summary>
    /// <param name="player">Player.</param>
    /// <returns>True when gift was claimed.</returns>
    public async ValueTask<bool> HandleXMasCommandAsync(Player player)
    {
        if (this.Configuration is not { Enabled: true, XMasEnabled: true } cfg)
        {
            await this.SendLocalizedBlueAsync(player, "XMas event is disabled on this server.", "Sự kiện Giáng Sinh đang tắt.").ConfigureAwait(false);
            return false;
        }

        if (!await this.IsXMasOpenAsync(player, cfg).ConfigureAwait(false))
        {
            return false;
        }

        var resets = (int)(player.Attributes?[Stats.Resets] ?? 0);
        if (resets < cfg.XMasMinReset)
        {
            await this.SendLocalizedBlueAsync(
                player,
                $"Need at least {cfg.XMasMinReset} Reset(s) for Santa gifts.",
                $"Cần tối thiểu {cfg.XMasMinReset} lần Reset để nhận quà Giáng Sinh.").ConfigureAwait(false);
            return false;
        }

        var charName = player.SelectedCharacter?.Name ?? string.Empty;
        var day = this.LocalNow(cfg).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (!this.GetStore(cfg).TryClaimXMasGift(charName, cfg.XMasGiftCooldownMinutes, this.UtcNow(), player.Account?.LoginName ?? string.Empty, day, cfg.XMasGiftsPerAccountPerDay, out _, out var limitReached))
        {
            if (limitReached)
            {
                await this.SendLocalizedBlueAsync(
                    player,
                    $"Your account already got its {cfg.XMasGiftsPerAccountPerDay} Santa gift(s) of today.",
                    $"Tài khoản của bạn đã nhận đủ {cfg.XMasGiftsPerAccountPerDay} quà Giáng Sinh hôm nay.").ConfigureAwait(false);
                return false;
            }

            await this.SendLocalizedBlueAsync(
                player,
                $"Santa gift is on cooldown ({cfg.XMasGiftCooldownMinutes} min).",
                $"Quà Giáng Sinh đang hồi ({cfg.XMasGiftCooldownMinutes} phút).").ConfigureAwait(false);
            return false;
        }

        await this.ApplySantaBuffAsync(player, cfg, 474).ConfigureAwait(false);
        var gift = XMasSantaEngine.PickSnowmanGift(Rand.NextDouble());
        await this.DeliverRewardAsync(
            player.GameContext,
            player,
            player.Account?.LoginName ?? string.Empty,
            charName,
            gift.Zen,
            0,
            CashShopCoinType.WCoinC,
            gift.ItemGroup,
            gift.ItemNumber,
            gift.ItemLevel,
            gift.ItemCount,
            gift.ReasonEn,
            gift.ReasonVi,
            cfg,
            $"s6-xmas-{Guid.NewGuid():N}").ConfigureAwait(false);
        if (!HNMO.GameLogic.PlugIns.Arena.ArenaRules.Active && !ClassicRules.Active)
        {
            await EventExtraPrizeService.GrantForEventAsync(
                player.GameContext,
                cfg.XMasExtraPrize,
                "s6-xmas",
                Guid.NewGuid().ToString("N"),
                [player],
                [player],
                hasSeparateWinner: false,
                "Christmas Snowman Gift",
                "Quà Giáng Sinh (Người Tuyết)").ConfigureAwait(false);
        }
        await this.SendLocalizedBlueAsync(
            player,
            $"Snowman Gift claimed -> {gift.ReasonEn}!",
            $"Đã nhận Quà Người Tuyết -> {gift.ReasonVi}!").ConfigureAwait(false);
        return true;
    }

    private DateTime LocalNow(S6EventsConfiguration cfg)
        => TimeZoneInfo.ConvertTimeFromUtc(this.UtcNow(), Timetable.TimetableEngine.ResolveTimeZone(cfg.TimeZone));

    private async ValueTask<bool> IsXMasOpenAsync(Player player, S6EventsConfiguration cfg)
    {
        if (S6EventsEngine.IsInYearlyPeriod(cfg.XMasFirstDay, cfg.XMasLastDay, this.LocalNow(cfg)))
        {
            return true;
        }

        await this.SendLocalizedBlueAsync(
            player,
            $"The XMas event runs from {cfg.XMasFirstDay} to {cfg.XMasLastDay} (month-day).",
            $"Sự kiện Giáng Sinh diễn ra từ {cfg.XMasFirstDay} đến {cfg.XMasLastDay} (tháng-ngày).").ConfigureAwait(false);
        return false;
    }

    /// <summary>Applies timed buff from Little Santa NPC (468..475).</summary>
    /// <param name="player">Player.</param>
    /// <param name="cfg">Active configuration.</param>
    /// <param name="npcNumber">NPC ID (468..475).</param>
    /// <returns>Task.</returns>
    internal async ValueTask ApplySantaBuffAsync(Player player, S6EventsConfiguration cfg, short npcNumber)
    {
        var kind = (npcNumber % 3) switch
        {
            0 => XMasBuffKind.SantaHealing,
            1 => XMasBuffKind.SantaProtection,
            _ => XMasBuffKind.BlessingOfChristmas,
        };
        var level = (int)(player.Attributes?[Stats.Level] ?? 1);
        var duration = TimeSpan.FromSeconds(Math.Clamp(cfg.XMasBuffDurationSeconds, 60, 86400));
        var def = player.GameContext.Configuration.MagicEffects?.FirstOrDefault(e => e.Number == (byte)kind)
            ?? new MagicEffectDefinition { Number = (byte)kind, Name = kind.ToString(), StopByDeath = true, SendDuration = true };
        var powerUps = XMasSantaEngine.BuildBuffPowerUps(kind, level);
        await player.MagicEffectList.AddEffectAsync(new MagicEffect(duration, def, powerUps)).ConfigureAwait(false);

        var (en, vi) = kind switch
        {
            XMasBuffKind.SantaHealing => ("Santa Healing (+500 Max Life) applied!", "Đã nhận Chúc Phúc Hồi Sinh (+500 Sinh Lực tối đa)!"),
            XMasBuffKind.SantaProtection => ("Santa Protection (+500 Max Mana) applied!", "Đã nhận Bảo Hộ Giáng Sinh (+500 Mana tối đa)!"),
            _ => ("Blessing of Christmas (+Damage & Defense) applied!", "Đã nhận Phép Lành Giáng Sinh (+Sát thương & Phòng thủ)!"),
        };
        await this.SendLocalizedBlueAsync(player, en, vi).ConfigureAwait(false);
    }

    /// <summary>Executes one Mining System attempt using Pandora Pick (0-41).</summary>
    internal async ValueTask<bool> PerformMiningAttemptAsync(Player player, S6EventsConfiguration cfg, MiningTwinkleType twinkle, int stage)
    {
        if (player.Inventory is not { } inventory)
        {
            return false;
        }

        var pick = inventory.Items.FirstOrDefault(i => i.Definition is { Group: 0, Number: 41 });
        if (pick is null)
        {
            await this.SendLocalizedBlueAsync(player, "Equip or carry Pandora Pick (0-41) to mine.", "Cần mang theo Cuốc Pandora (0-41) để đào khoáng.").ConfigureAwait(false);
            return false;
        }

        var dec = MiningSystemEngine.GetDurabilityCost(twinkle);
        if (pick.Durability < dec)
        {
            await this.SendLocalizedBlueAsync(player, $"Pandora Pick needs {dec} durability (has {(int)pick.Durability}). Use /mine repair.", $"Cuốc Pandora cần {dec} độ bền (hiện còn {(int)pick.Durability}). Dùng /mine repair để sửa.").ConfigureAwait(false);
            return false;
        }

        pick.Durability -= dec;
        await player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(pick, true)).ConfigureAwait(false);

        // K3 (owner decision 12 Dec 2026): the pick is a tool, not an input; jewels mined with a bound pick are free.

        var denom = Math.Max(1, cfg.MiningChanceDenominator);
        var rate = MiningSystemEngine.GetStageSuccessRate(cfg, twinkle, stage);
        if (Rand.NextInt(0, denom) >= rate)
        {
            await this.SendLocalizedBlueAsync(player, $"Mining ({twinkle}, Stage {stage}) yielded no jewels.", $"Đào khoáng ({twinkle}, Tầng {stage}) chưa trúng ngọc.").ConfigureAwait(false);
            return false;
        }

        var jackpot = stage == 5 && Rand.NextInt(0, denom) < MiningSystemEngine.GetPandoraJackpotRate(cfg, twinkle);
        var totalBless = MiningSystemEngine.GetRewardBlessTotal(twinkle, stage, jackpot);
        foreach (var reward in MiningSystemEngine.BuildBlessPayoutItems(totalBless))
        {
            await this.DeliverRewardAsync(
                player.GameContext,
                player,
                player.Account?.LoginName ?? string.Empty,
                player.SelectedCharacter?.Name ?? string.Empty,
                0,
                0,
                CashShopCoinType.WCoinC,
                reward.ItemGroup,
                reward.ItemNumber,
                reward.ItemLevel,
                reward.ItemCount,
                reward.ReasonEn,
                reward.ReasonVi,
                cfg,
                $"s6-mine-{Guid.NewGuid():N}").ConfigureAwait(false);
        }

        if (!HNMO.GameLogic.PlugIns.Arena.ArenaRules.Active && !ClassicRules.Active)
        {
            await EventExtraPrizeService.GrantForEventAsync(
                player.GameContext,
                cfg.MiningExtraPrize,
                "s6-mining",
                Guid.NewGuid().ToString("N"),
                [player],
                [player],
                hasSeparateWinner: false,
                "Pandora Mining",
                "Đào Khoáng Pandora").ConfigureAwait(false);
        }

        if (jackpot)
        {
            var winner = player.SelectedCharacter?.Name ?? "Miner";
            await this.BroadcastGoldenAsync(
                player.GameContext,
                $"[Mining] {winner} struck Pandora Jackpot: {totalBless} Jewel of Bless!",
                $"[Đào Khoáng] {winner} trúng Nổ Hũ Pandora: {totalBless} Ngọc Ước Nguyện!").ConfigureAwait(false);
        }
        else
        {
            await this.SendLocalizedBlueAsync(
                player,
                $"Mining succeeded ({twinkle}, Stage {stage}) -> {totalBless} Jewel of Bless!",
                $"Đào khoáng thành công ({twinkle}, Tầng {stage}) -> Nhận {totalBless} Ngọc Ước Nguyện!").ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Starts Loren Deep waves and schedules wave 2/3.</summary>
    internal async ValueTask StartLorenDeepAsync(IGameContext gameContext, S6EventsConfiguration cfg, DateTime nowUtc)
    {
        this._lorenHostContext = gameContext;
        this._lorenType = LorenDeepEngine.SelectAssaultType(cfg.LorenDeepCommonAssaultWeight, cfg.LorenDeepSpecialRaidWeight, Rand.NextDouble());
        this._lorenWave = 1;
        this._lorenRunId = Guid.NewGuid().ToString("N")[..12];
        this._lorenStartedUtc = nowUtc;
        this._lorenDeadlineUtc = nowUtc.AddMinutes(Math.Clamp(cfg.LorenDeepDurationMinutes, 5, 120));
        this._lorenActive = true;

        var typeEn = this._lorenType == LorenDeepEngine.AssaultType.SpecialRaid ? "Special Raid" : "Common Assault";
        var typeVi = this._lorenType == LorenDeepEngine.AssaultType.SpecialRaid ? "Tập Kích Đặc Biệt" : "Tổng Tấn Công";
        await EventChannels.AnnounceAsync(
            gameContext,
            $"Loren Deep ({typeEn}) has begun in Valley of Loren — Wave 1!",
            $"Loren Deep ({typeVi}) đã bắt đầu tại Thung Lũng Loren — Đợt 1!").ConfigureAwait(false);
        await this.SpawnLorenWaveAsync(gameContext, cfg, 1).ConfigureAwait(false);
    }

    /// <summary>Transitions LMS from Registration into Fighting (or cancels if under min contestants).</summary>
    /// <param name="gameContext">Game context.</param>
    /// <param name="cfg">Active configuration.</param>
    /// <returns>A task representing the state transition.</returns>
    internal async ValueTask BeginLmsFightOrCancelAsync(IGameContext gameContext, S6EventsConfiguration cfg)
    {
        await this.RemoveLmsLeaversAsync(cfg).ConfigureAwait(false);
        if (this._lmsContestants.Count < Math.Max(2, cfg.LmsMinPlayers))
        {
            this._lmsPhase = LmsPhase.Idle;
            var contestants = this._lmsContestants.Keys.ToList();
            this._lmsContestants.Clear();
            await EventChannels.AnnounceAsync(
                gameContext,
                "Last Man Standing cancelled due to insufficient contestants.",
                "Chiến Trường Sinh Tử bị hủy do chưa đủ số người tham gia.").ConfigureAwait(false);

            // Like a mini game which can't start, the round gives the entry fee back, and the
            // contestants don't stay behind in the arena they were warped into.
            foreach (var contestant in contestants)
            {
                if (this._lmsPaidFees.TryRemove(contestant, out var fee) && fee > 0 && contestant.TryAddMoney(fee))
                {
                    await contestant.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
                }

                await this.WarpBackToSafezoneAsync(contestant, cfg).ConfigureAwait(false);
            }

            this._lmsPaidFees.Clear();
            return;
        }

        this._lmsPaidFees.Clear();
        this._lmsPhase = LmsPhase.Fighting;
        this._phaseDeadlineUtc = DateTime.UtcNow.AddMinutes(Math.Clamp(cfg.LmsDurationMinutes, 1, 60));
        await EventChannels.AnnounceAsync(
            gameContext,
            $"Last Man Standing BEGINS! {this._lmsContestants.Count} fighters — last survivor wins!",
            $"Chiến Trường Sinh Tử BẮT ĐẦU! {this._lmsContestants.Count} chiến binh — người cuối cùng sẽ chiến thắng!").ConfigureAwait(false);
    }

    private async ValueTask<bool> ExchangeTokensAsync(Player player, S6EventsConfiguration cfg, bool isCherryBlossom, int requestedCount)
    {
        if (ClassicRules.Active || Arena.ArenaRules.Active)
        {
            return false;
        }

        var enabled = isCherryBlossom ? cfg.CherryBlossomEnabled : cfg.LuckyCoinEnabled;
        if (!enabled)
        {
            await this.SendLocalizedBlueAsync(player, "This exchange is currently disabled.", "Tính năng đổi thưởng này hiện đang tắt.").ConfigureAwait(false);
            return false;
        }

        var group = isCherryBlossom ? cfg.CherryBlossomItemGroup : cfg.LuckyCoinItemGroup;
        var number = isCherryBlossom ? cfg.CherryBlossomItemNumber : cfg.LuckyCoinItemNumber;
        var tiers = isCherryBlossom ? cfg.CherryBlossomTiers : cfg.LuckyCoinTiers;

        var available = S6EventsEngine.CountUsableStackedItems(player, group, number);
        var tier = S6EventsEngine.SelectAffordableTier(tiers, available, requestedCount);
        if (tier is null)
        {
            await PlayerActions.Items.ItemCosts.TellLockedAsync(player, i => i.Definition is { } definition && definition.Group == group && definition.Number == number).ConfigureAwait(false);
            var requiredHints = tiers.Count == 0
                ? "-"
                : string.Join("/", tiers.Select(t => t.RequiredCount).OrderBy(x => x));
            await this.SendLocalizedBlueAsync(
                player,
                $"You have {available} tokens. Need tier count: {requiredHints}.",
                $"Bạn hiện có {available} vật phẩm. Các mốc đổi: {requiredHints}.").ConfigureAwait(false);
            return false;
        }

        // Rewards with an item which is switched off are left out before the tokens are taken.
        var rewards = tier.Rewards.Where(r => S6EventsEngine.IsItemAvailable(player.GameContext, r.ItemGroup, r.ItemNumber, r.ItemCount)).ToList();
        if (rewards.Count < tier.Rewards.Count)
        {
            player.Logger.LogWarning("S6 events: {Count} exchange rewards for {Tokens} tokens have an item which is unavailable in this realm; they're left out.", tier.Rewards.Count - rewards.Count, tier.RequiredCount);
        }

        var reward = S6EventsEngine.PickWeightedReward(rewards, Rand.NextDouble());
        if (reward is null)
        {
            await this.SendLocalizedBlueAsync(player, "No rewards are configured for that tier.", "Chưa cấu hình phần thưởng cho mốc này.").ConfigureAwait(false);
            return false;
        }

        var accountId = player.Account?.GetId() ?? Guid.Empty;
        var loginName = player.Account?.LoginName ?? string.Empty;
        var charName = player.SelectedCharacter?.Name ?? string.Empty;
        if (accountId == Guid.Empty || string.IsNullOrWhiteSpace(charName))
        {
            return false;
        }

        // Decide coins, main goods, and extra prize BEFORE consuming tokens so a coins-only tier with nothing to give takes nothing.
        var exchangeRef = $"s6-ex-{(isCherryBlossom ? "cb" : "lc")}-{Guid.NewGuid():N}";
        var peekBound = S6EventsEngine.PeekBoundTokensToConsume(player, group, number, tier.RequiredCount);
        var cashShopOff = !MissionCoinGranter.CoinRewardsAllowed(player.GameContext);
        var coins = reward.Coins > 0 && peekBound is null && !cashShopOff ? reward.Coins : 0;
        var hasMainGoods = coins > 0 || reward.Zen > 0 || (reward.ItemGroup >= 0 && reward.ItemCount > 0);
        var extraPrize = isCherryBlossom ? cfg.CherryBlossomExtraPrize : cfg.LuckyCoinExtraPrize;
        var preparedExtra = EventRewards.EventExtraPrizeService.PrepareOwedForPlayer(
            player,
            extraPrize,
            isCherryBlossom ? "s6-cherry-blossom" : "s6-lucky-coin",
            exchangeRef,
            isCherryBlossom ? "Cherry Blossom Exchange" : "Lucky Coin Exchange",
            isCherryBlossom ? "Đổi Hoa Đào" : "Đổi Xu May Mắn");

        if (!hasMainGoods && preparedExtra is null)
        {
            if (reward.Coins > 0 && peekBound is not null)
            {
                await this.SendLocalizedBlueAsync(player, "No coins are given for bound items.", "Vật phẩm đã khóa không được đổi ra xu.").ConfigureAwait(false);
            }
            else if (reward.Coins > 0 && cashShopOff)
            {
                await this.SendLocalizedBlueAsync(player, "Coin rewards are disabled on this server.", "Tính năng thưởng xu đang tắt trên server này.").ConfigureAwait(false);
            }
            else
            {
                await this.SendLocalizedBlueAsync(player, "No rewards are configured for that tier.", "Chưa cấu hình phần thưởng cho mốc này.").ConfigureAwait(false);
            }

            return false;
        }

        // K3: free tokens are used first; when bound ones went in, the items are bound and no coins are paid
        // (DeliverRewardAsync; owner decision 12 Dec 2026).
        var (consumed, boundTokens) = await S6EventsEngine.TryConsumeStackedItemsKeepingBoundAsync(player, group, number, tier.RequiredCount).ConfigureAwait(false);
        if (!consumed)
        {
            await this.SendLocalizedBlueAsync(player, "Failed to consume required exchange items.", "Không thể trừ đủ vật phẩm đổi thưởng.").ConfigureAwait(false);
            return false;
        }

        if (reward.Coins > 0 && coins == 0)
        {
            if (boundTokens is not null)
            {
                await this.SendLocalizedBlueAsync(player, "No coins are given for bound items.", "Vật phẩm đã khóa không được đổi ra xu.").ConfigureAwait(false);
            }
            else if (cashShopOff)
            {
                await this.SendLocalizedBlueAsync(player, "Coin rewards are disabled on this server; only the item/Zen reward is given.", "Tính năng thưởng xu đang tắt trên server này; chỉ phát phần thưởng vật phẩm/Zen.").ConfigureAwait(false);
            }
        }

        var mainRewardId = hasMainGoods
            ? EventRewardLedger.RewardIdFor(WaitingRewardKind, exchangeRef, loginName, charName)
            : Guid.Empty;
        var mainOwed = hasMainGoods
            ? new S6EventsOwedReward
            {
                RewardId = mainRewardId.ToString("N"),
                LoginName = loginName,
                CharacterName = charName,
                ReasonEn = reward.NameEn,
                ReasonVi = reward.NameVi,
                Zen = reward.Zen,
                Coins = coins,
                CoinType = reward.CoinType,
                CoinReference = exchangeRef,
                ItemGroup = reward.ItemGroup,
                ItemNumber = reward.ItemNumber,
                ItemLevel = reward.ItemLevel,
                ItemCount = reward.ItemCount,
                BoundSourceSerial = boundTokens?.Serial,
            }
            : null;
        var mainPayload = mainOwed is not null ? System.Text.Json.JsonSerializer.Serialize(mainOwed) : null;

        AssetOperationRequest commitRequest;
        if (mainOwed is not null && mainPayload is not null)
        {
            commitRequest = new AssetOperationRequest(
                mainRewardId,
                accountId,
                WaitingRewardKind,
                AssetOperationCommitter.PayloadHash(mainPayload),
                "game",
                mainPayload,
                [],
                EventRewardLedger.KeyOf(charName),
                1);
            if (preparedExtra is { } extra)
            {
                var extraOp = player.PersistenceContext.CreateNew<DataModel.Entities.AssetOperation>();
                extraOp.Id = extra.RewardId;
                extraOp.AccountId = accountId;
                extraOp.Kind = EventRewards.EventExtraPrizeService.WaitingRewardKind;
                extraOp.PayloadHash = AssetOperationCommitter.PayloadHash(extra.PayloadJson);
                extraOp.Source = "game";
                extraOp.Detail = extra.PayloadJson;
                extraOp.PendingKey = EventRewardLedger.KeyOf(charName);
                extraOp.PendingCount = 1;
                extraOp.CreatedAt = DateTime.UtcNow;
            }
        }
        else if (preparedExtra is { } extraOnly)
        {
            commitRequest = new AssetOperationRequest(
                extraOnly.RewardId,
                accountId,
                EventRewards.EventExtraPrizeService.WaitingRewardKind,
                AssetOperationCommitter.PayloadHash(extraOnly.PayloadJson),
                "game",
                extraOnly.PayloadJson,
                [],
                EventRewardLedger.KeyOf(charName),
                1);
        }
        else
        {
            commitRequest = new AssetOperationRequest(
                Guid.NewGuid(),
                accountId,
                "s6-exchange",
                AssetOperationCommitter.PayloadHash(exchangeRef),
                "game",
                exchangeRef,
                []);
        }

        var commitStatus = CommitExchangeForTests is { } testCommit
            ? await testCommit(player, commitRequest).ConfigureAwait(false)
            : await AssetOperationCommitter.CommitAsync(player, commitRequest).ConfigureAwait(false);
        if (commitStatus != AssetCommitStatus.Committed)
        {
            player.DisconnectWithoutSave(accountId, commitRequest.OperationId);
            return false;
        }

        if (AfterExchangeCommitForTests is { } afterCommit)
        {
            await afterCommit(player).ConfigureAwait(false);
        }

        if (mainOwed is not null)
        {
            var deferredByBagOrZen = new HashSet<Guid>();
            var deliveredMain = await this.DeliverWaitingGoodsCoreAsync(player, cfg, announce: false, deferredByBagOrZen).ConfigureAwait(false);
            if (!deliveredMain.Contains(mainRewardId) && deferredByBagOrZen.Contains(mainRewardId))
            {
                await this.SendLocalizedBlueAsync(player, "Bag full or Zen capped — your event reward has been saved to Owed Rewards and will deliver automatically once space is free.", "Túi đầy hoặc kịch Zen — phần thưởng đã được lưu chờ nhận và sẽ tự phát khi còn chỗ trống.").ConfigureAwait(false);
            }
        }

        if (preparedExtra is { } extraToDeliver)
        {
            var deliveredExtra = await EventRewards.EventExtraPrizeService.DeliverWaitingAsync(player, announce: false).ConfigureAwait(false);
            if (!deliveredExtra.Contains(extraToDeliver.RewardId))
            {
                if (!player.IsEveryItemStored)
                {
                    await this.SendLocalizedBlueAsync(
                        player,
                        "Your extra event prize is waiting and will be delivered once you close the open window.",
                        "Quà tặng thêm sự kiện đang chờ và sẽ được phát khi bạn đóng cửa sổ đang mở.").ConfigureAwait(false);
                }
                else
                {
                    await this.SendLocalizedBlueAsync(
                        player,
                        "Bag full or Zen capped — your extra event prize has been saved and will deliver automatically once space is free.",
                        "Túi đầy hoặc kịch Zen — quà tặng thêm sự kiện đã được lưu chờ nhận và sẽ tự phát khi còn chỗ trống.").ConfigureAwait(false);
                }
            }
        }

        await this.SendLocalizedBlueAsync(
            player,
            $"Exchanged {tier.RequiredCount} tokens -> Received: {reward.NameEn}!",
            $"Đã đổi {tier.RequiredCount} vật phẩm -> Nhận: {reward.NameVi}!").ConfigureAwait(false);
        return true;
    }

    /// <summary>Optional test hook replacing <see cref="AssetOperationCommitter.CommitAsync"/> during token exchange.</summary>
    internal static Func<Player, AssetOperationRequest, ValueTask<AssetCommitStatus?>>? CommitExchangeForTests { get; set; }

    /// <summary>Optional test hook invoked immediately after committing token exchange and before delivering rewards.</summary>
    internal static Func<Player, ValueTask>? AfterExchangeCommitForTests { get; set; }

    /// <summary>Grants the optional <see cref="EventRewards.ExtraEventPrize"/> once for a saved Cherry Blossom or Lucky Coin exchange.</summary>
    internal static ValueTask GrantExchangeExtraPrizeAsync(
        Player player,
        S6EventsConfiguration cfg,
        bool isCherryBlossom,
        string exchangeRef)
    {
        var extraPrize = isCherryBlossom ? cfg.CherryBlossomExtraPrize : cfg.LuckyCoinExtraPrize;
        if (!extraPrize.Enabled)
        {
            return ValueTask.CompletedTask;
        }

        return EventRewards.EventExtraPrizeService.GrantForEventAsync(
            player.GameContext,
            extraPrize,
            isCherryBlossom ? "s6-cherry-blossom" : "s6-lucky-coin",
            exchangeRef,
            [player],
            [player],
            hasSeparateWinner: false,
            isCherryBlossom ? "Cherry Blossom Exchange" : "Lucky Coin Exchange",
            isCherryBlossom ? "Đổi Hoa Đào" : "Đổi Xu May Mắn");
    }

    private async ValueTask StartLmsRegistrationAsync(IGameContext gameContext, S6EventsConfiguration cfg)
    {
        lock (this._roundLock)
        {
            this._lmsHostContext = gameContext;
            this._lmsContestants.Clear();
            this._lmsPaidFees.Clear();
            this._activeRoundId = Guid.NewGuid().ToString("N");
            this._lmsPhase = LmsPhase.Registration;
            this._phaseDeadlineUtc = DateTime.UtcNow.AddMinutes(Math.Clamp(cfg.LmsRegistrationMinutes, 1, 15));
        }

        await EventChannels.AnnounceAsync(
            gameContext,
            $"Last Man Standing registration is OPEN for {cfg.LmsRegistrationMinutes} min(s)! Type /lms to join!",
            $"Chiến Trường Sinh Tử (LMS) ĐÃ MỞ đăng ký trong {cfg.LmsRegistrationMinutes} phút! Gõ /lms để tham gia!").ConfigureAwait(false);
    }

    private static GameMapDefinition? ArenaMapOf(Player player, S6EventsConfiguration cfg)
        => player.GameContext.Configuration.Maps.FirstOrDefault(m => m.Number == cfg.LmsArenaMapNumber)
            ?? player.GameContext.Configuration.Maps.FirstOrDefault(m => m.Number == 0);

    private static bool IsInArena(Player player, S6EventsConfiguration cfg)
        => ArenaMapOf(player, cfg) is not { } arena || player.SelectedCharacter?.CurrentMap?.Number == arena.Number;

    /// <summary>
    /// Takes the contestants out who left the arena (e.g. by a warp). They give up the entry, like somebody who logs out,
    /// and aren't warped anywhere.
    /// </summary>
    /// <param name="cfg">Active configuration.</param>
    private async ValueTask RemoveLmsLeaversAsync(S6EventsConfiguration cfg)
    {
        foreach (var contestant in this._lmsContestants.Keys.Where(c => !IsInArena(c, cfg)).ToList())
        {
            if (this._lmsContestants.TryRemove(contestant, out _))
            {
                this._lmsPaidFees.TryRemove(contestant, out _);
                await this.SendLocalizedBlueAsync(
                    contestant,
                    "You left the arena, so you are out of Last Man Standing.",
                    "Bạn đã rời đấu trường nên bị loại khỏi Chiến Trường Sinh Tử (LMS).").ConfigureAwait(false);
            }
        }
    }

    /// <summary>Ends the Last Man Standing round when one contestant is left or the time is over.</summary>
    /// <param name="gameContext">Game context.</param>
    /// <param name="cfg">Active configuration.</param>
    /// <param name="timedOut">Whether the time is over.</param>
    /// <returns>A task representing the check.</returns>
    internal async ValueTask CheckLmsCompletionAsync(IGameContext gameContext, S6EventsConfiguration cfg, bool timedOut)
    {
        if (this._lmsPhase != LmsPhase.Fighting)
        {
            return;
        }

        var survivors = this._lmsContestants.ToArray();
        if (survivors.Length > 1 && !timedOut)
        {
            return;
        }

        this._lmsPhase = LmsPhase.Idle;
        this._lmsContestants.Clear();

        if (survivors.Length == 0)
        {
            await EventChannels.AnnounceAsync(
                gameContext,
                "Last Man Standing ended with no survivors.",
                "Chiến Trường Sinh Tử kết thúc không có người sống sót.").ConfigureAwait(false);
            return;
        }

        var winnerPair = survivors.OrderByDescending(kv => kv.Value).First();
        var winner = winnerPair.Key;
        var kills = winnerPair.Value;
        var charName = winner.SelectedCharacter?.Name ?? "Hero";
        var loginName = winner.Account?.LoginName ?? string.Empty;

        var lmsRunId = string.IsNullOrEmpty(this._activeRoundId) ? Guid.NewGuid().ToString("N") : this._activeRoundId;
        await this.DeliverRewardAsync(
            gameContext,
            winner,
            loginName,
            charName,
            cfg.LmsRewardZen,
            cfg.LmsRewardCoins,
            cfg.LmsRewardCoinType,
            cfg.LmsRewardItemGroup,
            cfg.LmsRewardItemNumber,
            cfg.LmsRewardItemLevel,
            cfg.LmsRewardItemCount,
            "Last Man Standing Winner Reward",
            "Phần Thưởng Vô Địch Chiến Trường Sinh Tử",
            cfg,
            $"s6-lms-{this._activeRoundId}").ConfigureAwait(false);

        await EventExtraPrizeService.GrantForEventAsync(
            gameContext,
            cfg.LmsExtraPrize,
            "s6-lms",
            lmsRunId,
            [winner],
            survivors.Select(s => s.Key).ToList(),
            hasSeparateWinner: true,
            "Last Man Standing",
            "Chiến Trường Sinh Tử (LMS)").ConfigureAwait(false);

        this.GetStore(cfg).RecordLmsWin(new S6EventsLmsWinEntry
        {
            CompletedAtUtc = DateTime.UtcNow,
            LoginName = loginName,
            CharacterName = charName,
            Participants = Math.Max(1, survivors.Length + kills),
            Kills = kills,
            RewardSummary = $"{cfg.LmsRewardCoins} {cfg.LmsRewardCoinType}, {cfg.LmsRewardZen:N0} Zen",
        });

        await EventChannels.AnnounceAsync(
            gameContext,
            $"[LMS] {charName} is the Last Man Standing champion ({kills} KOs)!",
            $"[LMS] {charName} đã vô địch Chiến Trường Sinh Tử ({kills} hạ gục)!").ConfigureAwait(false);

        // When the time is over, more than one can be left; nobody stays behind in the arena.
        foreach (var survivor in survivors)
        {
            await this.WarpBackToSafezoneAsync(survivor.Key, cfg).ConfigureAwait(false);
        }
    }

    // The saved marker that tells whether the character's Mu Rummy game was started with a bound deck (K3).
    private static Guid RummyBoundKey(Player player)
        => PlayerActions.Items.BoundItemInheritance.PendingKey("MuRummy", player.SelectedCharacter?.GetId() ?? Guid.Empty);

    internal async ValueTask DeliverRewardAsync(
        IGameContext gameContext,
        Player? player,
        string loginName,
        string characterName,
        uint zen,
        int coins,
        CashShopCoinType coinType,
        int itemGroup,
        short itemNumber,
        byte itemLevel,
        int itemCount,
        string reasonEn,
        string reasonVi,
        S6EventsConfiguration cfg,
        string reference,
        HNMO.Interfaces.GiftItemTag? boundSource = null)
    {
        // K3: coins can leave the account, so a reward made from bound tokens pays no coins; its items are bound (owner
        // decision 12 Dec 2026: the exchange is made, only the coins are left out, and the player is told).
        if (coins > 0 && boundSource is not null)
        {
            coins = 0;
            if (player is not null)
            {
                await this.SendLocalizedBlueAsync(player, "No coins are given for bound items.", "Vật phẩm đã khóa không được đổi ra xu.").ConfigureAwait(false);
            }
        }

        if (coins > 0 && !string.IsNullOrWhiteSpace(loginName))
        {
            await MissionCoinGranter.GrantRewardAsync(
                gameContext,
                new CoinGrant(loginName, coinType, coins, reasonEn, reference),
                GrantedBy).ConfigureAwait(false);
        }

        if (zen > 0 || (itemGroup >= 0 && itemCount > 0))
        {
            var owed = new S6EventsOwedReward
            {
                LoginName = loginName,
                CharacterName = characterName,
                ReasonEn = reasonEn,
                ReasonVi = reasonVi,
                Zen = zen,
                ItemGroup = itemGroup,
                ItemNumber = itemNumber,
                ItemLevel = itemLevel,
                ItemCount = itemCount,
                BoundSourceSerial = boundSource?.Serial,
            };

            await this.QueueAndDeliverGoodsAsync(gameContext, player, owed, cfg, reference).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Queues an item/Zen reward as a waiting row in the database (its id follows from the grant's reference, so a retried
    /// grant doesn't queue it twice), then gives it to the player's bag if the player is online, saved in one transaction
    /// with the row's "delivered" mark. A full bag or capped Zen leaves it waiting for the next login. If the database
    /// can't take the row now, the state file keeps the reward (same id, same payload) until the next login.
    /// </summary>
    private async ValueTask QueueAndDeliverGoodsAsync(IGameContext gameContext, Player? player, S6EventsOwedReward owed, S6EventsConfiguration cfg, string reference)
    {
        if (player?.Account?.LoginName is not { } playerLogin || !string.Equals(playerLogin, owed.LoginName, StringComparison.OrdinalIgnoreCase))
        {
            player = null;
        }

        var accountId = player?.Account is { } account ? account.GetId() : await EventRewardLedger.AccountIdOfAsync(gameContext, owed.LoginName).ConfigureAwait(false);
        var rewardId = EventRewardLedger.RewardIdFor(WaitingRewardKind, reference, owed.LoginName, owed.CharacterName);
        owed.RewardId = rewardId.ToString("N");
        var logger = gameContext.LoggerFactory.CreateLogger<S6EventsPlugIn>();
        if (!await EventRewardLedger.QueueAsync(gameContext, accountId, WaitingRewardKind, rewardId, owed.CharacterName, System.Text.Json.JsonSerializer.Serialize(owed), logger).ConfigureAwait(false))
        {
            // Only bypass the ledger when the account has no persistent id (synthetic test double).
            // When the database write failed or had an uncertain answer for a real account, keep the same rewardId
            // in the state file instead of delivering directly to the bag, so a restart can never pay it twice.
            if (accountId == Guid.Empty && player is not null && await S6EventsEngine.TryDeliverGoodsAsync(player, owed).ConfigureAwait(false))
            {
                return;
            }

            this.GetStore(cfg).QueueOwedReward(owed);
            if (player is not null)
            {
                await this.SendLocalizedBlueAsync(player, "Bag full or Zen capped — your event reward has been saved to Owed Rewards and will deliver automatically once space is free.", "Túi đầy hoặc kịch Zen — phần thưởng đã được lưu chờ nhận và sẽ tự phát khi còn chỗ trống.").ConfigureAwait(false);
            }

            return;
        }

        if (player is null)
        {
            return;
        }

        var deferredByBagOrZen = new HashSet<Guid>();
        var delivered = await this.DeliverWaitingGoodsCoreAsync(player, cfg, announce: false, deferredByBagOrZen).ConfigureAwait(false);
        if (!delivered.Contains(rewardId) && deferredByBagOrZen.Contains(rewardId))
        {
            await this.SendLocalizedBlueAsync(player, "Bag full or Zen capped — your event reward has been saved to Owed Rewards and will deliver automatically once space is free.", "Túi đầy hoặc kịch Zen — phần thưởng đã được lưu chờ nhận và sẽ tự phát khi còn chỗ trống.").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Moves the rewards which the state file keeps into the database (same id, same payload; taken from the file only
    /// once written), then gives every waiting reward of the character which fits.
    /// </summary>
    private ValueTask<HashSet<Guid>> DeliverWaitingGoodsAsync(Player player, S6EventsConfiguration cfg, bool announce)
        => this.DeliverWaitingGoodsCoreAsync(player, cfg, announce, deferredByBagOrZen: null);

    private async ValueTask<HashSet<Guid>> DeliverWaitingGoodsCoreAsync(Player player, S6EventsConfiguration cfg, bool announce, HashSet<Guid>? deferredByBagOrZen)
    {
        var login = player.Account?.LoginName;
        if (string.IsNullOrWhiteSpace(login) || player.Account is not { } account || account.GetId() == Guid.Empty)
        {
            return [];
        }

        var store = this.GetStore(cfg);
        var logger = player.GameContext.LoggerFactory.CreateLogger<S6EventsPlugIn>();
        foreach (var stored in store.GetOwedRewardsFor(login, player.SelectedCharacter?.Name))
        {
            var storedId = stored.RewardId;
            var id = EventRewardLedger.IdOfStoredReward(WaitingRewardKind, storedId);
            stored.RewardId = id.ToString("N");
            if (await EventRewardLedger.QueueAsync(player.GameContext, account.GetId(), WaitingRewardKind, id, stored.CharacterName, System.Text.Json.JsonSerializer.Serialize(stored), logger).ConfigureAwait(false))
            {
                store.RemoveOwedReward(storedId);
            }
        }

        var delivered = await EventRewardLedger.DeliverPendingAsync(
            player,
            WaitingRewardKind,
            async payload =>
            {
                if (System.Text.Json.JsonSerializer.Deserialize<S6EventsOwedReward>(payload) is not { } reward)
                {
                    return false;
                }

                var rowId = Guid.TryParse(reward.RewardId, out var parsedId) ? parsedId : Guid.Empty;
                var hasGoods = reward.Zen > 0 || (reward.ItemGroup >= 0 && reward.ItemCount > 0);
                var coinsSettled = true;

                if (reward.Coins > 0 && !string.IsNullOrWhiteSpace(reward.LoginName))
                {
                    var coinReference = string.IsNullOrWhiteSpace(reward.CoinReference) ? reward.RewardId : reward.CoinReference;
                    if (!MissionCoinGranter.CoinRewardsAllowed(player.GameContext))
                    {
                        coinsSettled = false;
                    }
                    else
                    {
                        var granted = await MissionCoinGranter.GrantRewardAsync(
                            player.GameContext,
                            new CoinGrant(
                                reward.LoginName,
                                reward.CoinType,
                                reward.Coins,
                                reward.ReasonEn,
                                coinReference),
                            GrantedBy).ConfigureAwait(false);
                        if (!granted)
                        {
                            using var checkCtx = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
                            coinsSettled = await checkCtx.GetCashShopCoinGrantByReferenceAsync(coinReference).ConfigureAwait(false) is not null;
                        }
                    }

                    if (!coinsSettled && !hasGoods)
                    {
                        return false;
                    }
                }

                if (!coinsSettled && hasGoods)
                {
                    // Queue the coins-only row before handing out goods so a failed queue leaves the original row open with nothing given.
                    var coinReference = string.IsNullOrWhiteSpace(reward.CoinReference) ? reward.RewardId : reward.CoinReference;
                    var coinOnlyId = EventRewardLedger.RewardIdFor(WaitingRewardKind, $"{coinReference}|coins", reward.LoginName, reward.CharacterName);
                    var coinOnly = new S6EventsOwedReward
                    {
                        RewardId = coinOnlyId.ToString("N"),
                        LoginName = reward.LoginName,
                        CharacterName = reward.CharacterName,
                        ReasonEn = reward.ReasonEn,
                        ReasonVi = reward.ReasonVi,
                        Coins = reward.Coins,
                        CoinType = reward.CoinType,
                        CoinReference = coinReference,
                        ItemGroup = -1,
                        ItemCount = 0,
                    };
                    if (!await EventRewardLedger.QueueAsync(
                        player.GameContext,
                        account.GetId(),
                        WaitingRewardKind,
                        coinOnlyId,
                        reward.CharacterName,
                        System.Text.Json.JsonSerializer.Serialize(coinOnly),
                        logger).ConfigureAwait(false))
                    {
                        return false;
                    }
                }

                if (!await S6EventsEngine.TryDeliverGoodsAsync(player, reward).ConfigureAwait(false))
                {
                    if (rowId != Guid.Empty)
                    {
                        deferredByBagOrZen?.Add(rowId);
                    }

                    return false;
                }

                return true;
            }).ConfigureAwait(false);
        if (announce)
        {
            foreach (var (_, payload) in delivered)
            {
                if (System.Text.Json.JsonSerializer.Deserialize<S6EventsOwedReward>(payload) is { } reward)
                {
                    await this.SendLocalizedBlueAsync(player, $"Delivered queued event reward: {reward.ReasonEn}.", $"Đã phát phần thưởng sự kiện còn nợ: {reward.ReasonVi}.").ConfigureAwait(false);
                }
            }
        }

        return delivered.Select(d => d.Id).ToHashSet();
    }

    private async ValueTask WarpToArenaAsync(Player player, S6EventsConfiguration cfg)
    {
        var mapDef = ArenaMapOf(player, cfg);
        if (mapDef is null)
        {
            return;
        }

        await player.WarpToAsync(new ExitGate { Map = mapDef, X1 = cfg.LmsArenaX, X2 = cfg.LmsArenaX, Y1 = cfg.LmsArenaY, Y2 = cfg.LmsArenaY }).ConfigureAwait(false);
    }

    private async ValueTask WarpBackToSafezoneAsync(Player player, S6EventsConfiguration cfg)
    {
        var mapDef = player.GameContext.Configuration.Maps.FirstOrDefault(m => m.Number == cfg.LmsReturnMapNumber)
            ?? player.GameContext.Configuration.Maps.FirstOrDefault(m => m.Number == 0);
        if (mapDef is null)
        {
            return;
        }

        await player.WarpToAsync(new ExitGate { Map = mapDef, X1 = cfg.LmsReturnX, X2 = cfg.LmsReturnX, Y1 = cfg.LmsReturnY, Y2 = cfg.LmsReturnY }).ConfigureAwait(false);
    }

    /// <summary>
    /// Finds out whether a due event takes place on this channel. When the chosen channel is off, it's written down.
    /// </summary>
    private bool IsHeldHere(IGameContext gameContext, S6EventsConfiguration cfg, string eventKey, string slotKey)
    {
        var role = EventChannels.RoleOf(gameContext, cfg.GameServerId);
        if (role == EventChannels.Role.ReportChannelOff && this.GetStore(cfg).RecordMissedSlot(eventKey, slotKey))
        {
            gameContext.LoggerFactory.CreateLogger<S6EventsPlugIn>().LogWarning("The event {Event} of {Slot} didn't take place, because its channel {Channel} is off.", eventKey, slotKey, cfg.GameServerId);
        }

        return role == EventChannels.Role.Host;
    }

    /// <summary>
    /// Tells a player that an event runs on another channel.
    /// </summary>
    private async ValueTask<bool> TellOtherChannelAsync(Player player, Func<S6EventsPlugIn, bool> isRunning)
    {
        if (EventChannels.Running(player.GameContext).FirstOrDefault(c => c != player.GameContext && Get(c) is { } other && isRunning(other)) is not { } channel)
        {
            return false;
        }

        var name = EventChannels.NameOf(channel);
        await this.SendLocalizedBlueAsync(player, $"This event runs on the channel {name}. Change to it to take part.", $"Sự kiện này đang diễn ra ở kênh {name}. Hãy chuyển sang kênh đó để tham gia.").ConfigureAwait(false);
        return true;
    }

    private async ValueTask BroadcastGoldenAsync(IGameContext gameContext, string en, string vi)
    {
        await gameContext.ForEachPlayerAsync(async recipient =>
        {
            var isVi = string.Equals(recipient.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            await recipient.InvokeViewPlugInAsync<IShowMessagePlugIn>(p => p.ShowMessageAsync(isVi ? vi : en, MessageType.GoldenCenter)).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    private ValueTask SendLocalizedBlueAsync(Player player, string en, string vi)
    {
        var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
        return player.ShowBlueMessageAsync(isVi ? vi : en);
    }

    private S6EventsStore GetStore(S6EventsConfiguration cfg) =>
        this._store ??= S6EventsStore.Open(cfg.FileName);

    private async ValueTask<bool> RepairPandoraPickAsync(Player player, S6EventsConfiguration cfg)
    {
        if (player.Inventory is not { } inventory)
        {
            return false;
        }

        var pick = inventory.Items.FirstOrDefault(i => i.Definition is { Group: 0, Number: 41 });
        if (pick is null)
        {
            await this.SendLocalizedBlueAsync(player, "No Pandora Pick found to repair.", "Không tìm thấy Cuốc Pandora để sửa.").ConfigureAwait(false);
            return false;
        }

        var maxDur = Math.Clamp(cfg.MiningRepairMaxDurability, 1, 255);
        if (pick.Durability >= maxDur)
        {
            await this.SendLocalizedBlueAsync(player, $"Pandora Pick is already at cap durability ({maxDur}).", $"Cuốc Pandora đã đạt độ bền tối đa ({maxDur}).").ConfigureAwait(false);
            return false;
        }

        foreach (var candidate in inventory.Items)
        {
            if (candidate.Definition is null)
            {
                continue;
            }

            var amount = MiningSystemEngine.GetRepairAmount(candidate.Definition.Group, candidate.Definition.Number, candidate.Level);
            if (amount <= 0 || PlayerActions.Items.ItemCosts.IsLocked(player, candidate))
            {
                continue;
            }

            var (repairTaken, boundJewel) = await S6EventsEngine.TryConsumeStackedItemsKeepingBoundAsync(player, candidate.Definition.Group, candidate.Definition.Number, 1).ConfigureAwait(false);
            if (!repairTaken)
            {
                continue;
            }

            // K3: what a bound repair jewel does is decided in one place, PickRepairRule (owner: it doesn't bind the pick).
            PickRepairRule.Apply(boundJewel, pick);
            pick.Durability = (byte)Math.Min(maxDur, (int)pick.Durability + amount);
            await player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(pick, true)).ConfigureAwait(false);
            await this.SendLocalizedBlueAsync(
                player,
                $"Repaired Pandora Pick +{amount} (durability {(int)pick.Durability}/{maxDur}).",
                $"Đã sửa Cuốc Pandora +{amount} (độ bền {(int)pick.Durability}/{maxDur}).").ConfigureAwait(false);
            return true;
        }

        await PlayerActions.Items.ItemCosts.TellLockedAsync(player, i => i.Definition is { } definition && MiningSystemEngine.GetRepairAmount(definition.Group, definition.Number, i.Level) > 0).ConfigureAwait(false);
        await this.SendLocalizedBlueAsync(player, "Need Jewel of Bless or Bless Bundle in inventory to repair.", "Cần Ngọc Ước Nguyện hoặc Cụm Ngọc trong túi để sửa Cuốc Pandora.").ConfigureAwait(false);
        return false;
    }

    private ValueTask SendRummyStatusAsync(Player player, MuRummyGameState game)
    {
        var cards = string.Join(", ", game.Hand.Select((c, i) => $"[{i + 1}] C{c.Color}-#{c.Number}"));
        return this.SendLocalizedBlueAsync(
            player,
            $"Mu Rummy Score {game.Score} | Deck {game.Deck.Count} | Hand: {cards}",
            $"Mu Rummy Điểm {game.Score} | Bộ {game.Deck.Count} | Bài: {cards}");
    }

    private static bool IsRunningHost(IGameContext gameContext, IGameContext? hostContext, EventChannels.Role role)
    {
        if (hostContext is null)
        {
            return role == EventChannels.Role.Host;
        }

        return ReferenceEquals(hostContext, gameContext)
            || (!EventChannels.Running(gameContext).Contains(hostContext) && role == EventChannels.Role.Host);
    }

    private async ValueTask TickLorenDeepAsync(IGameContext gameContext, S6EventsConfiguration cfg, DateTime nowUtc, bool ownsLoren)
    {
        if (!this._lorenActive)
        {
            var slotKey = S6EventsEngine.ResolveDueScheduleSlot(cfg.LorenDeepDailyTimes, cfg.TimeZone, nowUtc);
            if (slotKey is not null && this.IsHeldHere(gameContext, cfg, "loren", slotKey) && this.GetStore(cfg).TryClaimLorenScheduleSlot(slotKey))
            {
                await this.StartLorenDeepAsync(gameContext, cfg, nowUtc).ConfigureAwait(false);
                this._lorenHostContext = gameContext;
            }

            return;
        }

        if (!ownsLoren)
        {
            return;
        }

        if (nowUtc >= this._lorenDeadlineUtc)
        {
            await this.EndLorenDeepAsync(gameContext).ConfigureAwait(false);
            this._lorenHostContext = null;
            return;
        }

        var elapsedMinutes = (nowUtc - this._lorenStartedUtc).TotalMinutes;
        if (this._lorenWave < 2 && elapsedMinutes >= 10)
        {
            this._lorenWave = 2;
            await this.BroadcastGoldenAsync(gameContext, "Loren Deep — Wave 2 monsters arriving!", "Loren Deep — Đợt quái thứ 2 đã xuất hiện!").ConfigureAwait(false);
            await this.SpawnLorenWaveAsync(gameContext, cfg, 2).ConfigureAwait(false);
        }
        else if (this._lorenWave < 3 && elapsedMinutes >= 20)
        {
            this._lorenWave = 3;
            await this.BroadcastGoldenAsync(gameContext, "Loren Deep — Final Wave 3 has arrived!", "Loren Deep — Đợt cuối cùng thứ 3 đã xuất hiện!").ConfigureAwait(false);
            await this.SpawnLorenWaveAsync(gameContext, cfg, 3).ConfigureAwait(false);
        }
    }

    /// <summary>Lets the monsters of a wave appear. One with wrong data doesn't keep the others away.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="cfg">The settings.</param>
    /// <param name="wave">The wave, from 1 to 3.</param>
    internal async ValueTask SpawnLorenWaveAsync(IGameContext gameContext, S6EventsConfiguration cfg, int wave)
    {
        var map = await gameContext.GetMapAsync((ushort)cfg.LorenDeepMapNumber).ConfigureAwait(false);
        if (map is null)
        {
            return;
        }

        foreach (var entry in LorenDeepEngine.GetWaveSpawns(this._lorenType, wave))
        {
            var def = gameContext.Configuration.Monsters.FirstOrDefault(m => m.Number == entry.MonsterNumber);
            if (def is null)
            {
                continue;
            }

            try
            {
                for (var i = 0; i < entry.Count; i++)
                {
                    var x = (byte)Rand.NextInt(LorenDeepEngine.SpawnMinX, LorenDeepEngine.SpawnMaxX + 1);
                    var y = (byte)Rand.NextInt(LorenDeepEngine.SpawnMinY, LorenDeepEngine.SpawnMaxY + 1);
                    var pt = map.Terrain.AIgrid[x, y] == 1 ? new Point(x, y) : map.Terrain.RandomWalkableCoordinate;
                    if (pt is null)
                    {
                        continue;
                    }

                    var area = new MonsterSpawnArea
                    {
                        GameMap = map.Definition,
                        MonsterDefinition = def,
                        SpawnTrigger = SpawnTrigger.OnceAtEventStart,
                        Quantity = 1,
                        X1 = pt.Value.X,
                        X2 = pt.Value.X,
                        Y1 = pt.Value.Y,
                        Y2 = pt.Value.Y,
                    };

                    var monster = new Monster(
                        area,
                        def,
                        map,
                        gameContext.DropGenerator,
                        new BasicMonsterIntelligence(),
                        gameContext.PlugInManager,
                        gameContext.PathFinderPool);
                    monster.Initialize();
                    await map.AddAsync(monster).ConfigureAwait(false);
                    monster.OnSpawn();
                    this._lorenMobs.TryAdd(monster, 0);
                }
            }
            catch (Exception ex)
            {
                gameContext.LoggerFactory.CreateLogger<S6EventsPlugIn>().LogError(ex, "Monster {MonsterNumber} ({Monster}) of Loren Deep can't be created. The others come without it.", def.Number, def.Designation);
            }
        }
    }

    private async ValueTask EndLorenDeepAsync(IGameContext gameContext)
    {
        this._lorenActive = false;
        this._lorenWave = 0;
        foreach (var mob in this._lorenMobs.Keys.ToList())
        {
            if (this._lorenMobs.TryRemove(mob, out _))
            {
                await mob.CurrentMap.RemoveAsync(mob).ConfigureAwait(false);
                mob.Dispose();
            }
        }

        await EventChannels.AnnounceAsync(
            gameContext,
            "Loren Deep assault has ended.",
            "Sự kiện Quái Xâm Lăng Loren Deep đã kết thúc.").ConfigureAwait(false);
    }
}

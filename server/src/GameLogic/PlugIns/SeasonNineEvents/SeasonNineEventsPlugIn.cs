// <copyright file="SeasonNineEventsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineEvents;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.EventRewards;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.Timetable;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Season 9 events and Uruk Mountain encounter plug-in (disabled by default):
/// Acheron Guardian, Arca Battle (+ Trophy of Battle booty exchange), Chaos Castle Survival,
/// Tormented Square, Invasion Manager (Moon Rabbit / Pouch of Blessing / Fire Flame Ghost / New Year Horses &amp; Goats),
/// and Uruk Mountain Lord Silvester elemental guards (678-680).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SeasonNineEventsPlugIn_Name), Description = nameof(PlugInResources.SeasonNineEventsPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("E4A92C61-8B3F-4D1A-A52C-9F04E7B62109")]
public sealed class SeasonNineEventsPlugIn :
    IPeriodicTaskPlugIn,
    IAttackableGotHitPlugIn,
    IAttackableGotKilledPlugIn,
    IPlayerStateChangedPlugIn,
    IPlayerTalkToNpcPlugIn,
    ISupportCustomConfiguration<SeasonNineEventsConfiguration>,
    ISupportDefaultCustomConfiguration,
    IDisabledByDefault
{
    /// <summary>The kind of the waiting item/Zen reward rows of this plugin (see <see cref="EventRewardLedger"/>).</summary>
    internal const string WaitingRewardKind = "s9-event-reward";

    /// <summary>GrantedBy identifier recorded on coin grant rows.</summary>
    public const string GrantedBy = "HNMO S9 Events";

    /// <summary>Returns the configured Dark Elf (412) respawn delay, or <c>null</c> if not configured.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The configured respawn delay, or <c>null</c>.</returns>
    public static TimeSpan? GetDarkElfRespawnDelay(IGameContext? gameContext)
    {
        var cfg = gameContext?.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<SeasonNineEventsPlugIn>().FirstOrDefault()?.Configuration;
        if (cfg is null || !cfg.Enabled || (cfg.SeasonNineOnly && !HNMO.Interfaces.HnmoSeasonInstance.IsSeasonNine))
        {
            return null;
        }

        return TimeSpan.FromMinutes(Math.Clamp(cfg.DarkElfRespawnMinutes, 1, 1440));
    }

    private const short LordSilvesterNumber = 673;
    private const short TrophyOfBattleGroup = 13;
    private const short TrophyOfBattleNumber = 147;
    private const short ElementMasterAdnielNpc = 582;

    private readonly ConcurrentDictionary<string, DateTime> _activeDeadlinesUtc = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, List<Monster>> _spawnedMobsByEvent = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ActiveEventMatch> _activeMatches = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _invasionRunIds = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Monster, string> _mobToEventKey = new();
    private readonly ConditionalWeakTable<Monster, string> _urukBossRunIds = new();
    private readonly ConcurrentQueue<(GameMap Map, byte X, byte Y)> _pendingUrukSpawns = new();

    /// <summary>The time of the last run, for each game server: they share this instance.</summary>
    private readonly ConcurrentDictionary<byte, DateTime> _lastTickByServer = new();

    private IGameContext? _activeHostContext;
    private SeasonNineEventsStore? _store;
    private int _tickRunning;

    /// <summary>Gets or sets the predicate determining whether this realm runs Season 9 (test seam).</summary>
    internal Func<bool> IsSeasonNineRealm { get; set; } = static () => HnmoSeasonInstance.IsSeasonNine;

    /// <summary>Gets or sets the UTC clock source (test seam).</summary>
    internal Func<DateTime> UtcNow { get; set; } = static () => DateTime.UtcNow;

    /// <summary>Gets or sets the source of the number of members of a guild (test seam).</summary>
    internal Func<IGameContext, uint, ValueTask<int>> GuildMemberCountAsync { get; set; } = static async (gameContext, guildId) =>
        gameContext is IGameServerContext serverContext
            ? (await serverContext.GuildServer.GetGuildListAsync(guildId).ConfigureAwait(false)).Count
            : 0;

    /// <inheritdoc />
    public SeasonNineEventsConfiguration? Configuration { get; set; }

    /// <summary>Gets whether a given Season 9 event key (<c>acheron</c>, <c>arca</c>, <c>ccs</c>, <c>tsquare</c>) is currently running.</summary>
    /// <param name="eventKey">Event key.</param>
    /// <returns><see langword="true"/> when live.</returns>
    public bool IsEventLive(string eventKey) =>
        this._activeDeadlinesUtc.TryGetValue(eventKey, out var deadline) && this.UtcNow() < deadline;

    /// <summary>Gets active <see cref="SeasonNineEventsPlugIn"/> from <paramref name="gameContext"/>.</summary>
    /// <param name="gameContext">Game context.</param>
    /// <returns>Active plug-in or <c>null</c>.</returns>
    public static SeasonNineEventsPlugIn? Get(IGameContext gameContext) =>
        gameContext.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<SeasonNineEventsPlugIn>().FirstOrDefault();

    /// <summary>Triggers a Season 9 event or Uruk guard wave immediately from the Admin Panel.</summary>
    /// <param name="gameContexts">Running game server contexts.</param>
    /// <param name="eventKey">Key: <c>acheron</c>, <c>arca</c>, <c>ccs</c>, <c>tsquare</c>, <c>uruk</c>, or <c>invasion:&lt;id&gt;</c>.</param>
    /// <returns>Status code (<c>Ok</c>, <c>AlreadyRunning</c>, <c>SeasonMismatch</c>, <c>ChannelOff</c>, or <c>Disabled</c>).</returns>
    public static async ValueTask<string> TriggerEventNowAsync(IEnumerable<IGameContext> gameContexts, string eventKey)
    {
        var contexts = gameContexts.ToList();
        if (contexts.Select(Get).FirstOrDefault(p => p?.Configuration is { Enabled: true }) is not { Configuration: { } cfg } first)
        {
            return "Disabled";
        }

        if (cfg.SeasonNineOnly && !first.IsSeasonNineRealm())
        {
            return "SeasonMismatch";
        }

        if (contexts.Any(c => Get(c)?.IsEventLive(eventKey) is true))
        {
            return "AlreadyRunning";
        }

        if (EventChannels.PickHost(contexts, cfg.GameServerId) is not { } ctx || Get(ctx) is not { } plugin)
        {
            return "ChannelOff";
        }

        return await plugin.StartEventByKeyAsync(ctx, cfg, eventKey, manual: true).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new SeasonNineEventsConfiguration();

    /// <inheritdoc />
    public void ForceStart() => this._lastTickByServer.Clear();

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        if (this.Configuration is not { Enabled: true } cfg || (cfg.SeasonNineOnly && !this.IsSeasonNineRealm()))
        {
            return;
        }

        var role = EventChannels.RoleOf(gameContext, cfg.GameServerId);
        var hasRunningEvent = !this._activeDeadlinesUtc.IsEmpty || !this._activeMatches.IsEmpty;
        var ownsRunning = hasRunningEvent && IsRunningHost(gameContext, this._activeHostContext, role);
        if (role == EventChannels.Role.None && !ownsRunning)
        {
            return;
        }

        var serverId = EventChannels.IdOf(gameContext);
        var nowUtc = this.UtcNow();
        if (this._lastTickByServer.TryGetValue(serverId, out var lastTick) && nowUtc - lastTick < TimeSpan.FromSeconds(5))
        {
            return;
        }

        this._lastTickByServer[serverId] = nowUtc;
        if (Interlocked.Exchange(ref this._tickRunning, 1) == 1)
        {
            return;
        }

        try
        {
            if (ownsRunning || role == EventChannels.Role.Host)
            {
                await this.TickActiveMatchesAsync(gameContext, cfg, nowUtc).ConfigureAwait(false);
                await this.CleanupExpiredEventsAsync(gameContext, cfg, nowUtc).ConfigureAwait(false);
                while (this._pendingUrukSpawns.TryDequeue(out var pending))
                {
                    await this.SpawnUrukGuardsAsync(gameContext, pending.Map, cfg, pending.X, pending.Y).ConfigureAwait(false);
                }

                if (this._activeDeadlinesUtc.IsEmpty && this._activeMatches.IsEmpty)
                {
                    this._activeHostContext = null;
                }
            }

            var store = this.GetStore(cfg);
            if (cfg.AcheronGuardianEnabled
                && SeasonNineEventsEngine.ResolveDueScheduleSlot(cfg.AcheronGuardianDailyTimes, cfg.TimeZone, nowUtc, cfg.AcheronGuardianActiveDays) is { } acheronSlot
                && this.IsHeldHere(gameContext, cfg, "acheron", acheronSlot)
                && store.TryClaimScheduleSlot("acheron", acheronSlot))
            {
                await this.StartEventByKeyAsync(gameContext, cfg, "acheron", manual: false).ConfigureAwait(false);
            }

            if (cfg.ArcaBattleEnabled
                && SeasonNineEventsEngine.ResolveDueScheduleSlot(cfg.ArcaBattleDailyTimes, cfg.TimeZone, nowUtc, cfg.ArcaBattleActiveDays) is { } arcaSlot
                && this.IsHeldHere(gameContext, cfg, "arca", arcaSlot)
                && store.TryClaimScheduleSlot("arca", arcaSlot))
            {
                await this.StartEventByKeyAsync(gameContext, cfg, "arca", manual: false).ConfigureAwait(false);
            }

            if (cfg.ChaosCastleSurvivalEnabled
                && SeasonNineEventsEngine.ResolveDueScheduleSlot(cfg.ChaosCastleSurvivalDailyTimes, cfg.TimeZone, nowUtc) is { } ccsSlot
                && this.IsHeldHere(gameContext, cfg, "ccs", ccsSlot)
                && store.TryClaimScheduleSlot("ccs", ccsSlot))
            {
                await this.StartEventByKeyAsync(gameContext, cfg, "ccs", manual: false).ConfigureAwait(false);
            }

            if (cfg.TormentedSquareEnabled
                && SeasonNineEventsEngine.ResolveDueScheduleSlot(cfg.TormentedSquareDailyTimes, cfg.TimeZone, nowUtc) is { } tsSlot
                && this.IsHeldHere(gameContext, cfg, "tsquare", tsSlot)
                && store.TryClaimScheduleSlot("tsquare", tsSlot))
            {
                await this.StartEventByKeyAsync(gameContext, cfg, "tsquare", manual: false).ConfigureAwait(false);
            }

            if (cfg.InvasionManagerEnabled)
            {
                foreach (var inv in cfg.Invasions.Where(i => i.Enabled && !string.IsNullOrWhiteSpace(i.Id)))
                {
                    if (SeasonNineEventsEngine.ResolveDueScheduleSlot(inv.DailyTimes, cfg.TimeZone, nowUtc, null, inv.DayOfWeek) is { } invSlot
                        && this.IsHeldHere(gameContext, cfg, $"invasion:{inv.Id}", invSlot)
                        && store.TryClaimScheduleSlot($"invasion:{inv.Id}", invSlot))
                    {
                        await this.StartInvasionAsync(gameContext, cfg, inv).ConfigureAwait(false);
                    }
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref this._tickRunning, 0);
        }
    }

    /// <inheritdoc />
    public void AttackableGotHit(IAttackable attackable, IAttacker attacker, HitInfo hitInfo)
    {
        if (this.Configuration is not { Enabled: true, UrukMountainBossGuardsEnabled: true } cfg
            || (cfg.SeasonNineOnly && !this.IsSeasonNineRealm()))
        {
            return;
        }

        if (attackable is Monster monster
            && monster.Definition.Number == LordSilvesterNumber
            && monster.CurrentMap is { Definition.Number: 100 or 101 } map
            && this.GetStore(cfg).TryClaimUrukGuardCooldown(this.UtcNow(), cfg.UrukMountainGuardCooldownSeconds))
        {
            this._pendingUrukSpawns.Enqueue((map, monster.Position.X, monster.Position.Y));
        }
    }

    /// <inheritdoc />
    public async ValueTask AttackableGotKilledAsync(IAttackable killed, IAttacker? killer)
    {
        if (this.Configuration is not { Enabled: true } cfg || (cfg.SeasonNineOnly && !this.IsSeasonNineRealm()))
        {
            return;
        }

        var slayer = killer as Player;
        var responsibleSlayer = killer.GetResponsiblePlayer();
        if (killed is Monster monster
            && monster.Definition.Number == LordSilvesterNumber
            && responsibleSlayer is not null
            && !Bots.BotFairnessRules.IsBot(responsibleSlayer))
        {
            var urukGameContext = responsibleSlayer.GameContext;
            if (slayer is not null)
            {
                var charName = slayer.SelectedCharacter?.Name ?? "Hero";
                var loginName = slayer.Account?.LoginName ?? string.Empty;
                await this.DeliverRewardAsync(
                    urukGameContext,
                    slayer,
                    loginName,
                    charName,
                    cfg.UrukMountainBossRewardZen,
                    cfg.UrukMountainBossRewardCoins,
                    cfg.UrukMountainBossRewardCoinType,
                    -1,
                    0,
                    0,
                    0,
                    "Lord Silvester (Uruk Mountain) Slain",
                    "Tiêu Diệt Chúa Tể Silvester (Núi Uruk)",
                    cfg,
                    $"s9-uruk-{Guid.NewGuid():N}").ConfigureAwait(false);

                this.GetStore(cfg).RecordHistory(new S9EventHistoryEntry
                {
                    EventKey = "uruk",
                    EventName = "Lord Silvester (Uruk Mountain)",
                    CompletedAtUtc = this.UtcNow(),
                    Summary = $"{charName} defeated Lord Silvester",
                    Count = 1,
                });
            }

            var urukRunId = this._urukBossRunIds.GetValue(monster, static _ => Guid.NewGuid().ToString("N")[..12]);
            await EventExtraPrizeService.GrantForEventAsync(
                urukGameContext,
                cfg.UrukMountainExtraPrize,
                "s9-uruk",
                urukRunId,
                [responsibleSlayer],
                [responsibleSlayer],
                hasSeparateWinner: false,
                "Lord Silvester (Uruk Mountain)",
                "Chúa Tể Silvester (Núi Uruk)").ConfigureAwait(false);
            return;
        }

        if (killed is Player fallen
            && fallen.CurrentMap?.Definition.Number == 97
            && this._activeMatches.TryGetValue("ccs", out var ccsMatch)
            && !ccsMatch.Completed)
        {
            ccsMatch.RegisterParticipant(fallen);
            ccsMatch.EliminatedPlayers.TryAdd(fallen, 1);
            if (slayer is not null && !Bots.BotFairnessRules.IsBot(slayer))
            {
                ccsMatch.RecordKill(slayer, 5);
            }

            await this.TryCompleteChaosCastleSurvivalAsync(ccsMatch, cfg, isTimeout: false).ConfigureAwait(false);
            return;
        }

        if (killed is Monster eventMob
            && this._mobToEventKey.TryRemove(eventMob, out var eventKey))
        {
            if (eventKey.StartsWith("invasion:", StringComparison.Ordinal))
            {
                if (this._spawnedMobsByEvent.TryGetValue(eventKey, out var invasionBucket))
                {
                    lock (invasionBucket)
                    {
                        invasionBucket.Remove(eventMob);
                    }
                }

                var invasionId = eventKey["invasion:".Length..];
                var entry = cfg.Invasions.FirstOrDefault(item => string.Equals(item.Id, invasionId, StringComparison.Ordinal));
                if (entry is not null
                    && cfg.InvasionManagerEnabled
                    && entry.Enabled
                    && eventMob.Definition.Number == entry.MonsterNumber
                    && responsibleSlayer is not null
                    && !Bots.BotFairnessRules.IsBot(responsibleSlayer))
                {
                    var invasionRunId = this._invasionRunIds.GetOrAdd(eventKey, static _ => Guid.NewGuid().ToString("N")[..12]);
                    await EventExtraPrizeService.GrantForEventAsync(
                        responsibleSlayer.GameContext,
                        entry.ExtraPrize,
                        $"s9-invasion-{entry.Id}",
                        invasionRunId,
                        [responsibleSlayer],
                        [responsibleSlayer],
                        hasSeparateWinner: false,
                        entry.NameEn,
                        string.IsNullOrWhiteSpace(entry.NameVi) ? entry.NameEn : entry.NameVi).ConfigureAwait(false);
                }

                return;
            }

            if (this._activeMatches.TryGetValue(eventKey, out var match)
                && !match.Completed)
            {
            var isBoss = eventMob.Definition.Number == 598
                || (eventKey == "tsquare" && match.CurrentRound >= 1 && SeasonNineEventsEngine.TormentedSquareRounds[match.CurrentRound - 1].IsBossRound);
            var points = isBoss ? 10 : 1;
            var creditedSlayer = slayer is not null && !Bots.BotFairnessRules.IsBot(slayer) ? slayer : null;
            if (creditedSlayer is not null)
            {
                match.RegisterParticipant(creditedSlayer);
            }

            var isClear = match.OnMobKilled(eventMob, creditedSlayer, points);

            if (!isClear)
            {
                return;
            }

            switch (eventKey)
            {
                case "acheron":
                    await this.CompleteAcheronAsync(match, cfg, won: true).ConfigureAwait(false);
                    break;
                case "arca":
                    await this.CompleteArcaBattleAsync(match, cfg, isTimeout: false).ConfigureAwait(false);
                    break;
                case "ccs":
                    await this.TryCompleteChaosCastleSurvivalAsync(match, cfg, isTimeout: false).ConfigureAwait(false);
                    break;
                case "tsquare":
                    await this.AdvanceOrCompleteTormentedSquareAsync(match, cfg, isTimeout: false).ConfigureAwait(false);
                    break;
            }
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (eventArgs.HasBeenHandled
            || this.Configuration is not { Enabled: true } cfg
            || (cfg.SeasonNineOnly && !this.IsSeasonNineRealm())
            || npc.Definition is null)
        {
            return;
        }

        if (npc.Definition.Number == ElementMasterAdnielNpc)
        {
            var available = S6EventsEngine.CountUsableStackedItems(player, TrophyOfBattleGroup, TrophyOfBattleNumber);

            // K3: a free trophy is used first; a bound one makes the jewel bound and pays no coins (DeliverRewardAsync).
            var (trophyTaken, boundTrophy) = available > 0
                ? await S6EventsEngine.TryConsumeStackedItemsKeepingBoundAsync(player, TrophyOfBattleGroup, TrophyOfBattleNumber, 1).ConfigureAwait(false)
                : (false, null);
            if (trophyTaken)
            {
                var rate = SeasonNineEventsEngine.CalculateTrophyOfBattleMixRate(
                    available,
                    cfg.ArcaBattleTrophyMixBaseRateLow,
                    cfg.ArcaBattleTrophyMixBaseRateMid,
                    cfg.ArcaBattleTrophyMixBaseRateHigh,
                    cfg.ArcaBattleTrophyMixAddRate);
                var success = Rand.NextInt(0, 100) < rate;
                if (success)
                {
                    await this.DeliverRewardAsync(
                        player.GameContext,
                        player,
                        player.Account?.LoginName ?? string.Empty,
                        player.SelectedCharacter?.Name ?? string.Empty,
                        1_000_000,
                        20,
                        cfg.ArcaBattleWinnerCoinType,
                        14,
                        14,
                        0,
                        1,
                        "Trophy of Battle Booty Mix",
                        "Hợp Thành Chiến Lợi Phẩm Arca",
                        cfg,
                        $"s9-bootymix-{Guid.NewGuid():N}",
                        boundTrophy).ConfigureAwait(false);
                    await this.SendLocalizedBlueAsync(
                        player,
                        $"Trophy of Battle Booty Mix succeeded ({rate}%)!",
                        $"Hợp thành Chiến Lợi Phẩm Arca thành công ({rate}%)!").ConfigureAwait(false);
                }
                else
                {
                    await this.SendLocalizedBlueAsync(
                        player,
                        $"Trophy of Battle Booty Mix failed ({rate}%).",
                        $"Hợp thành Chiến Lợi Phẩm Arca thất bại ({rate}%).").ConfigureAwait(false);
                }

                eventArgs.HasBeenHandled = true;
                eventArgs.LeavesDialogOpen = false;
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (this.Configuration is not { Enabled: true } cfg || currentState != PlayerState.EnteredWorld)
        {
            return;
        }

        var login = player.Account?.LoginName;
        if (string.IsNullOrWhiteSpace(login))
        {
            return;
        }

        await this.DeliverWaitingGoodsAsync(player, cfg, announce: true).ConfigureAwait(false);
    }

    /// <summary>Handles player command queries/entry for Season 9 events (<c>/acheron</c>, <c>/arcabattle</c>, <c>/ccs</c>, <c>/tsquare</c>).</summary>
    /// <param name="player">Issuing player.</param>
    /// <param name="eventKey">Target event key.</param>
    /// <param name="disabledEn">English message when plugin is inactive.</param>
    /// <param name="disabledVi">Vietnamese message when plugin is inactive.</param>
    /// <returns>A task representing execution.</returns>
    public static async ValueTask ExecuteChatCommandAsync(Player player, string eventKey, string disabledEn, string disabledVi)
    {
        if (Get(player.GameContext) is not { } plugin)
        {
            var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            await player.ShowBlueMessageAsync(isVi ? disabledVi : disabledEn).ConfigureAwait(false);
            return;
        }

        await plugin.HandleEventCommandAsync(player, eventKey).ConfigureAwait(false);
    }

    /// <summary>Handles player command queries/entry for Season 9 events (<c>/acheron</c>, <c>/arcabattle</c>, <c>/ccs</c>, <c>/tsquare</c>).</summary>
    /// <param name="player">Issuing player.</param>
    /// <param name="eventKey">Target event key.</param>
    /// <returns>A task representing execution.</returns>
    public async ValueTask HandleEventCommandAsync(Player player, string eventKey)
    {
        if (this.Configuration is not { Enabled: true } cfg || (cfg.SeasonNineOnly && !this.IsSeasonNineRealm()))
        {
            await this.SendLocalizedBlueAsync(player, "Season 9 events are currently disabled.", "Sự kiện Season 9 hiện đang tắt.").ConfigureAwait(false);
            return;
        }

        var tz = TimetableEngine.ResolveTimeZone(cfg.TimeZone);
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(this.UtcNow(), tz);
        if (!this.IsEventLive(eventKey)
            && EventChannels.Running(player.GameContext).FirstOrDefault(c => c != player.GameContext && Get(c)?.IsEventLive(eventKey) is true) is { } channel)
        {
            var name = EventChannels.NameOf(channel);
            await this.SendLocalizedBlueAsync(player, $"This event runs on the channel {name}. Change to it to take part.", $"Sự kiện này đang diễn ra ở kênh {name}. Hãy chuyển sang kênh đó để tham gia.").ConfigureAwait(false);
            return;
        }

        if (!player.IsAlive || player.BackupInventory is not null || player.DuelRoom is not null || player.CurrentMiniGame is not null)
        {
            await this.SendLocalizedBlueAsync(
                player,
                "Cannot enter this event while dead, trading/mixing, in a duel, or in a mini-game.",
                "Không thể vào sự kiện khi đang chết, giao dịch/ép đồ, đấu tay đôi hoặc trong sự kiện khác.").ConfigureAwait(false);
            return;
        }

        switch (eventKey)
        {
            case "acheron":
            {
                if (this.IsEventLive("acheron"))
                {
                    await this.WarpPlayerToMapAsync(player, 92, 85, 45).ConfigureAwait(false);
                    await this.SendLocalizedBlueAsync(player, "Warped to Acheron Guardian battlefield!", "Đã dịch chuyển tới chiến trường Hộ Vệ Acheron!").ConfigureAwait(false);
                }
                else
                {
                    await this.SendLocalizedBlueAsync(
                        player,
                        $"Acheron Guardian schedule ({cfg.AcheronGuardianActiveDays}): {string.Join(", ", cfg.AcheronGuardianDailyTimes)}.",
                        $"Lịch Hộ Vệ Acheron ({cfg.AcheronGuardianActiveDays}): {string.Join(", ", cfg.AcheronGuardianDailyTimes)}.").ConfigureAwait(false);
                }

                break;
            }
            case "arca":
            {
                if (this.IsEventLive("arca"))
                {
                    var arcaRules = GameplayRules.PlayerRulesPlugIn.For(player.GameContext);
                    var arcaDailyLimit = arcaRules.EventDailyLimitEnabled ? arcaRules.EventDailyLimit : 0;
                    var arcaRealmKey = player.GameContext.Configuration.GetId().ToString("N");
                    var arcaConsumed = false;
                    var arcaCount = 0;
                    if (arcaDailyLimit > 0 && player.Account is { IsBot: false } arcaAccount)
                    {
                        if (!MiniGames.EventEntryAndRankingService.Shared.TryConsumeDailyEntry(
                            arcaAccount.GetId(),
                            MiniGames.EventEntryAndRankingService.ArcaBattleEventKey,
                            out arcaCount,
                            out var arcaUsed,
                            out var arcaLoadFailed,
                            player.GameContext.ServerTimeZone,
                            arcaDailyLimit,
                            arcaRealmKey))
                        {
                            await this.SendLocalizedBlueAsync(
                                player,
                                arcaLoadFailed
                                    ? "Daily Arca Battle entry count is temporarily unavailable. Please try again."
                                    : $"Daily Arca Battle entry limit reached ({arcaUsed}/{arcaDailyLimit}). Try again tomorrow.",
                                arcaLoadFailed
                                    ? "Tạm thời không kiểm tra được lượt tham gia Chiến Trường Arca hôm nay. Hãy thử lại sau."
                                    : $"Đã đạt giới hạn tham gia Chiến Trường Arca hôm nay ({arcaUsed}/{arcaDailyLimit}). Hãy quay lại vào ngày mai.").ConfigureAwait(false);
                            break;
                        }

                        arcaConsumed = true;
                    }

                    if (this._activeMatches.TryGetValue("arca", out var arcaMatch)
                        && !arcaMatch.TryAdmitArcaParticipant(player, cfg.ArcaBattleMaxGuilds, cfg.ArcaBattleMaxGuildMembers, out var refusal))
                    {
                        if (arcaConsumed && player.Account is { IsBot: false } releaseArcaAccount)
                        {
                            MiniGames.EventEntryAndRankingService.Shared.ReleaseDailyEntry(
                                releaseArcaAccount.GetId(),
                                MiniGames.EventEntryAndRankingService.ArcaBattleEventKey,
                                player.GameContext.ServerTimeZone,
                                arcaRealmKey);
                        }

                        if (refusal == "no_guild")
                        {
                            await this.SendLocalizedBlueAsync(
                                player,
                                "You must belong to a guild to enter Arca Battle.",
                                "Bạn phải thuộc một bang hội để vào Chiến Trường Arca.").ConfigureAwait(false);
                        }
                        else if (refusal == "max_guilds")
                        {
                            await this.SendLocalizedBlueAsync(
                                player,
                                $"Arca Battle is full (maximum {cfg.ArcaBattleMaxGuilds} guilds).",
                                $"Chiến Trường Arca đã đủ số bang (tối đa {cfg.ArcaBattleMaxGuilds} bang).").ConfigureAwait(false);
                        }
                        else if (refusal == "max_members")
                        {
                            await this.SendLocalizedBlueAsync(
                                player,
                                $"Your guild has reached the Arca Battle member limit ({cfg.ArcaBattleMaxGuildMembers} members).",
                                $"Bang của bạn đã đạt giới hạn thành viên Chiến Trường Arca ({cfg.ArcaBattleMaxGuildMembers} người).").ConfigureAwait(false);
                        }

                        break;
                    }

                    await this.WarpPlayerToMapAsync(player, 92, 115, 155).ConfigureAwait(false);
                    await this.SendLocalizedBlueAsync(player, "Warped to Arca Battle!", "Đã dịch chuyển tới Chiến Trường Arca!").ConfigureAwait(false);
                }
                else
                {
                    await this.SendLocalizedBlueAsync(
                        player,
                        $"Arca Battle ({cfg.ArcaBattleActiveDays}): {string.Join(", ", cfg.ArcaBattleDailyTimes)}.",
                        $"Chiến Trường Arca ({cfg.ArcaBattleActiveDays}): {string.Join(", ", cfg.ArcaBattleDailyTimes)}.").ConfigureAwait(false);
                }

                break;
            }
            case "ccs":
            {
                var stage = SeasonNineEventsEngine.ResolveTournamentStage(
                    localNow.Day,
                    cfg.ChaosCastleSurvivalEliminationDays,
                    cfg.ChaosCastleSurvivalSemiFinalDays,
                    cfg.ChaosCastleSurvivalFinalDay);
                var level = player.Attributes?[Attributes.Stats.Level] ?? 1;
                if (this.IsEventLive("ccs"))
                {
                    if (level < cfg.ChaosCastleSurvivalMinLevel)
                    {
                        await this.SendLocalizedBlueAsync(
                            player,
                            $"Requires Level {cfg.ChaosCastleSurvivalMinLevel} to enter Chaos Castle Survival.",
                            $"Cần cấp {cfg.ChaosCastleSurvivalMinLevel} để vào Hỗn Nguyên Lâu Sinh Tồn.").ConfigureAwait(false);
                        return;
                    }

                    await this.WarpPlayerToMapAsync(player, 97, 33, 91).ConfigureAwait(false);
                    await this.SendLocalizedBlueAsync(
                        player,
                        $"Entered Chaos Castle Survival ({stage})!",
                        $"Đã vào Hỗn Nguyên Lâu Sinh Tồn ({stage})!").ConfigureAwait(false);
                }
                else
                {
                    await this.SendLocalizedBlueAsync(
                        player,
                        $"Chaos Castle Survival ({stage}, Lv.{cfg.ChaosCastleSurvivalMinLevel}+) is currently closed.",
                        $"Hỗn Nguyên Lâu Sinh Tồn ({stage}, Cấp {cfg.ChaosCastleSurvivalMinLevel}+) hiện đang đóng.").ConfigureAwait(false);
                }

                break;
            }
            case "tsquare":
            {
                var stage = SeasonNineEventsEngine.ResolveTournamentStage(
                    localNow.Day,
                    cfg.TormentedSquareEliminationDays,
                    cfg.TormentedSquareSemiFinalDays,
                    cfg.TormentedSquareFinalDay);
                var level = player.Attributes?[Attributes.Stats.Level] ?? 1;
                if (this.IsEventLive("tsquare"))
                {
                    if (level < cfg.TormentedSquareMinLevel)
                    {
                        await this.SendLocalizedBlueAsync(
                            player,
                            $"Requires Level {cfg.TormentedSquareMinLevel} to enter Tormented Square.",
                            $"Cần cấp {cfg.TormentedSquareMinLevel} để vào Quảng Trường Đau Khổ.").ConfigureAwait(false);
                        return;
                    }

                    await this.WarpPlayerToMapAsync(player, 102, 127, 128).ConfigureAwait(false);
                    await this.SendLocalizedBlueAsync(
                        player,
                        $"Entered Tormented Square ({stage})!",
                        $"Đã vào Quảng Trường Đau Khổ ({stage})!").ConfigureAwait(false);
                }
                else
                {
                    await this.SendLocalizedBlueAsync(
                        player,
                        $"Tormented Square ({stage}): {string.Join(", ", cfg.TormentedSquareDailyTimes)}.",
                        $"Quảng Trường Đau Khổ ({stage}): {string.Join(", ", cfg.TormentedSquareDailyTimes)}.").ConfigureAwait(false);
                }

                break;
            }
        }
    }

    private async ValueTask<string> StartEventByKeyAsync(IGameContext gameContext, SeasonNineEventsConfiguration cfg, string eventKey, bool manual)
    {
        if (eventKey.StartsWith("invasion:", StringComparison.Ordinal))
        {
            var invId = eventKey["invasion:".Length..];
            var entry = cfg.Invasions.FirstOrDefault(i => string.Equals(i.Id, invId, StringComparison.OrdinalIgnoreCase));
            if (entry is null)
            {
                return "Disabled";
            }

            return await this.StartInvasionAsync(gameContext, cfg, entry).ConfigureAwait(false) ? "Ok" : "Disabled";
        }

        switch (eventKey)
        {
            case "acheron":
                if (!cfg.AcheronGuardianEnabled && !manual)
                {
                    return "Disabled";
                }

                var acheronNow = this.UtcNow();
                var acheronDeadline = acheronNow.AddMinutes(Math.Clamp(cfg.AcheronGuardianDurationMinutes, 1, 120));
                this._activeDeadlinesUtc["acheron"] = acheronDeadline;
                var acheronMatch = new ActiveEventMatch("acheron", gameContext, acheronNow, acheronDeadline);
                this._activeMatches["acheron"] = acheronMatch;
                foreach (var obelisk in SeasonNineEventsEngine.AcheronObelisks)
                {
                    if (await gameContext.GetMapAsync((ushort)obelisk.MapNumber).ConfigureAwait(false) is { } map)
                    {
                        await this.SpawnEventMobsAsync(gameContext, map, "acheron", obelisk.MonsterNumber, 1, obelisk.X, obelisk.Y, acheronMatch).ConfigureAwait(false);
                        foreach (var guardId in SeasonNineEventsEngine.AcheronGuardianMonsterIds.Take(3))
                        {
                            await this.SpawnEventMobsAsync(gameContext, map, "acheron", guardId, 1, obelisk.X, obelisk.Y, acheronMatch).ConfigureAwait(false);
                        }
                    }
                }

                await EventChannels.AnnounceAsync(
                    gameContext,
                    "[Acheron Guardian] Obelisks are under attack! Defend Alkmaar & Debenter (/acheron)!",
                    "[Hộ Vệ Acheron] Tháp Ánh Sáng đang bị tấn công! Hãy bảo vệ Alkmaar & Debenter (/acheron)!").ConfigureAwait(false);
                this.GetStore(cfg).RecordHistory(new S9EventHistoryEntry { EventKey = "acheron", EventName = "Acheron Guardian", CompletedAtUtc = acheronNow, Summary = "Started", Count = 3 });
                return "Ok";

            case "arca":
                if (!cfg.ArcaBattleEnabled && !manual)
                {
                    return "Disabled";
                }

                var arcaNow = this.UtcNow();
                var arcaDeadline = arcaNow.AddMinutes(Math.Clamp(cfg.ArcaBattleDurationMinutes, 1, 120));
                this._activeDeadlinesUtc["arca"] = arcaDeadline;
                var arcaMatch = new ActiveEventMatch("arca", gameContext, arcaNow, arcaDeadline);
                this._activeMatches["arca"] = arcaMatch;
                foreach (var obelisk in SeasonNineEventsEngine.AcheronObelisks)
                {
                    if (await gameContext.GetMapAsync((ushort)obelisk.MapNumber).ConfigureAwait(false) is { } map)
                    {
                        await this.SpawnEventMobsAsync(gameContext, map, "arca", obelisk.MonsterNumber, 1, obelisk.X, obelisk.Y, arcaMatch).ConfigureAwait(false);
                        foreach (var elemId in SeasonNineEventsEngine.ArcaBattleMonsterIds.Take(3))
                        {
                            await this.SpawnEventMobsAsync(gameContext, map, "arca", elemId, 2, obelisk.X, obelisk.Y, arcaMatch).ConfigureAwait(false);
                        }
                    }
                }

                await EventChannels.AnnounceAsync(
                    gameContext,
                    "[Arca Battle] Guild elemental war has begun! Enter via /arcabattle!",
                    "[Chiến Trường Arca] Đại chiến Guild nguyên tố đã bắt đầu! Vào bằng /arcabattle!").ConfigureAwait(false);
                this.GetStore(cfg).RecordHistory(new S9EventHistoryEntry { EventKey = "arca", EventName = "Arca Battle", CompletedAtUtc = arcaNow, Summary = "Started", Count = 3 });
                return "Ok";

            case "ccs":
                if (!cfg.ChaosCastleSurvivalEnabled && !manual)
                {
                    return "Disabled";
                }

                var ccsNow = this.UtcNow();
                var ccsDeadline = ccsNow.AddMinutes(Math.Clamp(cfg.ChaosCastleSurvivalDurationMinutes, 1, 60));
                this._activeDeadlinesUtc["ccs"] = ccsDeadline;
                var ccsMatch = new ActiveEventMatch("ccs", gameContext, ccsNow, ccsDeadline);
                this._activeMatches["ccs"] = ccsMatch;
                if (await gameContext.GetMapAsync(97).ConfigureAwait(false) is { } ccsMap)
                {
                    foreach (var mobId in SeasonNineEventsEngine.ChaosCastleSurvivalMonsterIds)
                    {
                        await this.SpawnEventMobsAsync(gameContext, ccsMap, "ccs", mobId, 15, null, null, ccsMatch).ConfigureAwait(false);
                    }
                }

                await EventChannels.AnnounceAsync(
                    gameContext,
                    $"[Chaos Castle Survival] Portal is OPEN (Lv.{cfg.ChaosCastleSurvivalMinLevel}+)! Type /ccs to enter!",
                    $"[Hỗn Nguyên Lâu Sinh Tồn] Cổng đã MỞ (Cấp {cfg.ChaosCastleSurvivalMinLevel}+)! Gõ /ccs để tham gia!").ConfigureAwait(false);
                this.GetStore(cfg).RecordHistory(new S9EventHistoryEntry { EventKey = "ccs", EventName = "Chaos Castle Survival", CompletedAtUtc = ccsNow, Summary = "Started", Count = 30 });
                return "Ok";

            case "tsquare":
                if (!cfg.TormentedSquareEnabled && !manual)
                {
                    return "Disabled";
                }

                var tsNow = this.UtcNow();
                var tsMinutes = Math.Max(5, cfg.TormentedSquareRoundMinutes * Math.Clamp(cfg.TormentedSquareRoundsCount, 1, 15));
                var tsDeadline = tsNow.AddMinutes(tsMinutes);
                this._activeDeadlinesUtc["tsquare"] = tsDeadline;
                var tsMatch = new ActiveEventMatch("tsquare", gameContext, tsNow, tsDeadline) { CurrentRound = 1 };
                this._activeMatches["tsquare"] = tsMatch;
                if (await gameContext.GetMapAsync(102).ConfigureAwait(false) is { } tsMap)
                {
                    var roundOne = SeasonNineEventsEngine.TormentedSquareRounds[0];
                    await this.SpawnEventMobsAsync(gameContext, tsMap, "tsquare", roundOne.MonsterNumber, 20, null, null, tsMatch).ConfigureAwait(false);
                }

                await EventChannels.AnnounceAsync(
                    gameContext,
                    "[Tormented Square] Survival waves OPEN! Form a party and type /tsquare!",
                    "[Quảng Trường Đau Khổ] Chiến trường sinh tồn ĐÃ MỞ! Lập tổ đội và gõ /tsquare!").ConfigureAwait(false);
                this.GetStore(cfg).RecordHistory(new S9EventHistoryEntry { EventKey = "tsquare", EventName = "Tormented Square", CompletedAtUtc = tsNow, Summary = "Started", Count = 20 });
                return "Ok";

            case "uruk":
                if (await gameContext.GetMapAsync(100).ConfigureAwait(false) is { } urukMap)
                {
                    await this.SpawnUrukGuardsAsync(gameContext, urukMap, cfg, 130, 114).ConfigureAwait(false);
                    return "Ok";
                }

                return "Disabled";

            default:
                return "Disabled";
        }
    }

    /// <summary>Lets the monsters of an invasion appear and announces it.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="cfg">The settings.</param>
    /// <param name="entry">The invasion.</param>
    /// <returns><c>false</c>, if its monster doesn't exist, so that nothing was announced.</returns>
    internal async ValueTask<bool> StartInvasionAsync(IGameContext gameContext, SeasonNineEventsConfiguration cfg, S9InvasionScheduleEntry entry)
    {
        if (gameContext.Configuration.Monsters.All(monster => monster.Number != entry.MonsterNumber))
        {
            // Don't announce monsters which can't come.
            gameContext.LoggerFactory.CreateLogger<SeasonNineEventsPlugIn>().LogWarning("The invasion {Invasion} doesn't take place, because the monster {MonsterNumber} doesn't exist.", entry.Id, entry.MonsterNumber);
            return false;
        }

        var eventKey = $"invasion:{entry.Id}";
        this._invasionRunIds[eventKey] = Guid.NewGuid().ToString("N")[..12];
        this._activeDeadlinesUtc[eventKey] = DateTime.UtcNow.AddMinutes(Math.Clamp(entry.DurationMinutes, 1, 120));
        var spawnedTotal = 0;
        foreach (var mapNum in entry.MapNumbers)
        {
            if (await gameContext.GetMapAsync((ushort)mapNum).ConfigureAwait(false) is { } map)
            {
                await this.SpawnEventMobsAsync(gameContext, map, eventKey, entry.MonsterNumber, entry.MobCount, null, null).ConfigureAwait(false);
                spawnedTotal += entry.MobCount;
            }
        }

        await EventChannels.AnnounceAsync(
            gameContext,
            $"[Invasion] {entry.NameEn} has started across {entry.MapNumbers.Count} map(s)!",
            $"[Xâm Lăng] {entry.NameVi} đã xuất hiện tại {entry.MapNumbers.Count} bản đồ!").ConfigureAwait(false);
        this.GetStore(cfg).RecordHistory(new S9EventHistoryEntry
        {
            EventKey = eventKey,
            EventName = entry.NameEn,
            CompletedAtUtc = DateTime.UtcNow,
            Summary = "Invasion Started",
            Count = spawnedTotal,
        });
        return true;
    }

    private async ValueTask SpawnUrukGuardsAsync(IGameContext gameContext, GameMap map, SeasonNineEventsConfiguration cfg, byte centerX, byte centerY)
    {
        var countPerType = Math.Clamp(cfg.UrukMountainGuardSpawnCount / 3 + 1, 1, 5);
        foreach (var guardId in SeasonNineEventsEngine.UrukMountainGuardMonsterIds)
        {
            await this.SpawnEventMobsAsync(gameContext, map, "uruk-guards", guardId, (ushort)countPerType, centerX, centerY).ConfigureAwait(false);
        }

        this._activeDeadlinesUtc["uruk-guards"] = DateTime.UtcNow.AddMinutes(15);
        await this.BroadcastGoldenAsync(
            gameContext,
            "[Uruk Mountain] Lord Silvester has summoned Elemental Guards (678-680)!",
            "[Núi Uruk] Chúa Tể Silvester đã triệu hồi Hộ Vệ Nguyên Tố (678-680)!").ConfigureAwait(false);
    }

    /// <summary>Lets monsters of an event appear. If their data are wrong, it's written to the log and the event goes on.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="gameMap">The map.</param>
    /// <param name="eventKey">The key of the event.</param>
    /// <param name="monsterNumber">The number of the monster.</param>
    /// <param name="count">The count.</param>
    /// <param name="x">The x coordinate, or <c>null</c> for a place by chance.</param>
    /// <param name="y">The y coordinate, or <c>null</c> for a place by chance.</param>
    /// <param name="match">The match, if there's one.</param>
    internal async ValueTask SpawnEventMobsAsync(
        IGameContext gameContext,
        GameMap gameMap,
        string eventKey,
        short monsterNumber,
        ushort count,
        byte? x,
        byte? y,
        ActiveEventMatch? match = null)
    {
        var definition = gameContext.Configuration.Monsters.FirstOrDefault(m => m.Number == monsterNumber);
        if (definition is null)
        {
            return;
        }

        // One monster with wrong data must not end the event or keep the others away.
        try
        {
            await this.CreateEventMobsAsync(gameContext, gameMap, eventKey, definition, count, x, y, match).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            gameContext.LoggerFactory.CreateLogger<SeasonNineEventsPlugIn>().LogError(ex, "Monster {MonsterNumber} ({Monster}) of the event {Event} can't be created. The others come without it.", monsterNumber, definition.Designation, eventKey);
        }
    }

    private async ValueTask CreateEventMobsAsync(
        IGameContext gameContext,
        GameMap gameMap,
        string eventKey,
        MonsterDefinition definition,
        ushort count,
        byte? x,
        byte? y,
        ActiveEventMatch? match)
    {
        var bucket = this._spawnedMobsByEvent.GetOrAdd(eventKey, _ => []);
        for (var i = 0; i < count; i++)
        {
            Point? point = x.HasValue && y.HasValue
                ? new Point(x.Value, y.Value)
                : gameMap.Terrain.RandomWalkableCoordinate;
            if (point is null)
            {
                continue;
            }

            var area = new MonsterSpawnArea
            {
                GameMap = gameMap.Definition,
                MonsterDefinition = definition,
                SpawnTrigger = SpawnTrigger.OnceAtEventStart,
                Quantity = 1,
                X1 = point.Value.X,
                X2 = point.Value.X,
                Y1 = point.Value.Y,
                Y2 = point.Value.Y,
            };
            var mob = new Monster(
                area,
                definition,
                gameMap,
                gameContext.DropGenerator,
                new BasicMonsterIntelligence(),
                gameContext.PlugInManager,
                gameContext.PathFinderPool);
            mob.Initialize();
            await gameMap.AddAsync(mob).ConfigureAwait(false);
            mob.OnSpawn();
            lock (bucket)
            {
                bucket.Add(mob);
            }

            this._mobToEventKey[mob] = eventKey;
            match?.RegisterMob(mob);
        }
    }

    private static async ValueTask RegisterParticipantsAsync(ActiveEventMatch match, short mapNumber)
    {
        await match.GameContext.ForEachPlayerAsync(p =>
        {
            if (p.CurrentMap?.Definition.Number == mapNumber)
            {
                match.RegisterParticipant(p);
            }

            return Task.CompletedTask;
        }).ConfigureAwait(false);
    }

    private async ValueTask CancelForTooFewPlayersAsync(ActiveEventMatch match, SeasonNineEventsConfiguration cfg, string nameEn, string nameVi, string neededEn, string neededVi)
    {
        await EventChannels.AnnounceAsync(
            match.GameContext,
            $"[{nameEn}] No prize this time: it needs {neededEn}.",
            $"[{nameVi}] Lần này không có thưởng: cần {neededVi}.").ConfigureAwait(false);
        this.GetStore(cfg).RecordHistory(new S9EventHistoryEntry
        {
            EventKey = match.EventKey,
            EventName = nameEn,
            CompletedAtUtc = this.UtcNow(),
            Summary = $"No prize ({match.ParticipantCount} player(s), needs {neededEn})",
            Count = 0,
        });

        this._activeMatches.TryRemove(match.EventKey, out _);
        await this.DespawnEventMobsAsync(match.GameContext, match.EventKey).ConfigureAwait(false);
    }

    private async ValueTask TickActiveMatchesAsync(IGameContext gameContext, SeasonNineEventsConfiguration cfg, DateTime utcNow)
    {
        if (this._activeMatches.TryGetValue("tsquare", out var squareMatch) && !squareMatch.Completed)
        {
            await RegisterParticipantsAsync(squareMatch, 102).ConfigureAwait(false);
        }

        if (!this._activeMatches.TryGetValue("ccs", out var ccsMatch) || ccsMatch.Completed || utcNow >= ccsMatch.DeadlineUtc)
        {
            return;
        }

        await RegisterParticipantsAsync(ccsMatch, 97).ConfigureAwait(false);
        var totalSeconds = Math.Max(1.0, (ccsMatch.DeadlineUtc - ccsMatch.StartedAtUtc).TotalSeconds);
        var elapsed = Math.Clamp((utcNow - ccsMatch.StartedAtUtc).TotalSeconds / totalSeconds, 0.0, 1.0);
        var targetStage = elapsed >= 0.75 ? 3 : elapsed >= 0.50 ? 2 : elapsed >= 0.25 ? 1 : 0;
        if (targetStage <= ccsMatch.ShrinkingStage)
        {
            return;
        }

        ccsMatch.ShrinkingStage = targetStage;
        var safeRadius = targetStage switch
        {
            1 => 24,
            2 => 16,
            _ => 8,
        };

        var eliminated = new List<Player>();
        await gameContext.ForEachPlayerAsync(p =>
        {
            if (p.CurrentMap?.Definition.Number == 97
                && !Bots.BotFairnessRules.IsBot(p)
                && p.IsAlive
                && !ccsMatch.EliminatedPlayers.ContainsKey(p)
                && Math.Max(Math.Abs(p.Position.X - 33), Math.Abs(p.Position.Y - 91)) > safeRadius)
            {
                eliminated.Add(p);
            }

            return Task.CompletedTask;
        }).ConfigureAwait(false);

        foreach (var fallen in eliminated)
        {
            ccsMatch.EliminatedPlayers.TryAdd(fallen, 1);
            await this.SendLocalizedBlueAsync(
                fallen,
                "The collapsing Chaos Castle floor eliminated you!",
                "Sàn Hỗn Nguyên Lâu sụp đổ đã loại bạn!").ConfigureAwait(false);
            await this.WarpPlayerToMapAsync(fallen, 0, 125, 125).ConfigureAwait(false);
        }

        await this.BroadcastGoldenAsync(
            gameContext,
            $"[Chaos Castle Survival] Arena shrinking stage {targetStage} (safe radius {safeRadius})!",
            $"[Hỗn Nguyên Lâu Sinh Tồn] Đấu trường thu hẹp giai đoạn {targetStage} (bán kính {safeRadius})!").ConfigureAwait(false);
        await this.TryCompleteChaosCastleSurvivalAsync(ccsMatch, cfg, isTimeout: false).ConfigureAwait(false);
    }

    private async ValueTask CleanupExpiredEventsAsync(IGameContext gameContext, SeasonNineEventsConfiguration cfg, DateTime utcNow)
    {
        foreach (var pair in this._activeDeadlinesUtc.ToArray())
        {
            if (utcNow < pair.Value)
            {
                continue;
            }

            if (this._activeMatches.TryRemove(pair.Key, out var match) && !match.Completed)
            {
                switch (pair.Key)
                {
                    case "acheron":
                        await this.CompleteAcheronAsync(match, cfg, won: false).ConfigureAwait(false);
                        break;
                    case "arca":
                        await this.CompleteArcaBattleAsync(match, cfg, isTimeout: true).ConfigureAwait(false);
                        break;
                    case "ccs":
                        await this.TryCompleteChaosCastleSurvivalAsync(match, cfg, isTimeout: true).ConfigureAwait(false);
                        break;
                    case "tsquare":
                        await this.CompleteTormentedSquareAsync(match, cfg, completedAllWaves: false).ConfigureAwait(false);
                        break;
                }
            }

            await this.DespawnEventMobsAsync(gameContext, pair.Key).ConfigureAwait(false);
        }
    }

    private async ValueTask DespawnEventMobsAsync(IGameContext gameContext, string eventKey)
    {
        this._activeDeadlinesUtc.TryRemove(eventKey, out _);
        if (!this._spawnedMobsByEvent.TryRemove(eventKey, out var mobs))
        {
            return;
        }

        foreach (var mob in mobs)
        {
            this._mobToEventKey.TryRemove(mob, out _);
            try
            {
                if (mob.CurrentMap is { } map)
                {
                    await map.RemoveAsync(mob).ConfigureAwait(false);
                }

                mob.Dispose();
            }
            catch (Exception ex)
            {
                gameContext.LoggerFactory.CreateLogger<SeasonNineEventsPlugIn>()
                    .LogDebug(ex, "Cleanup error removing mob for {EventKey}.", eventKey);
            }
        }
    }

    private async ValueTask CompleteAcheronAsync(ActiveEventMatch match, SeasonNineEventsConfiguration cfg, bool won)
    {
        if (!match.TryComplete())
        {
            return;
        }

        if (won)
        {
            var winners = match.GetTopScorersOrParticipants(allParticipants: true);
            foreach (var winner in winners)
            {
                var login = winner.Account?.LoginName ?? string.Empty;
                var charName = winner.SelectedCharacter?.Name ?? winner.Name;
                await this.DeliverRewardAsync(
                    match.GameContext,
                    winner,
                    login,
                    charName,
                    cfg.AcheronGuardianRewardZen,
                    cfg.AcheronGuardianRewardCoins,
                    cfg.AcheronGuardianRewardCoinType,
                    cfg.AcheronGuardianRewardItemGroup,
                    cfg.AcheronGuardianRewardItemNumber,
                    0,
                    1,
                    "Acheron Guardian Victory",
                    "Chiến Thắng Hộ Vệ Acheron",
                    cfg,
                    $"s9-acheron-{match.RunId}-{login}").ConfigureAwait(false);
            }

            await EventChannels.AnnounceAsync(
                match.GameContext,
                "[Acheron Guardian] Obelisks defended! Defenders received their victory rewards!",
                "[Hộ Vệ Acheron] Tháp Ánh Sáng đã được bảo vệ! Chiến binh tham chiến đã nhận thưởng!").ConfigureAwait(false);
            var acheronFinishers = winners.Union(match.GetParticipantPlayers()).Distinct().ToList();
            await EventExtraPrizeService.GrantForEventAsync(
                match.GameContext,
                cfg.AcheronGuardianExtraPrize,
                "s9-acheron",
                match.RunId,
                acheronFinishers,
                acheronFinishers,
                hasSeparateWinner: false,
                "Acheron Guardian",
                "Hộ Vệ Acheron").ConfigureAwait(false);
            this.GetStore(cfg).RecordHistory(new S9EventHistoryEntry
            {
                EventKey = "acheron",
                EventName = "Acheron Guardian",
                CompletedAtUtc = this.UtcNow(),
                Summary = $"Victory ({winners.Count} defender(s))",
                Count = winners.Count,
            });
        }
        else
        {
            await EventChannels.AnnounceAsync(
                match.GameContext,
                "[Acheron Guardian] Time expired before the elemental invasion was cleared.",
                "[Hộ Vệ Acheron] Hết thời gian bảo vệ trước khi quái nguyên tố bị tiêu diệt hết.").ConfigureAwait(false);
            this.GetStore(cfg).RecordHistory(new S9EventHistoryEntry
            {
                EventKey = "acheron",
                EventName = "Acheron Guardian",
                CompletedAtUtc = this.UtcNow(),
                Summary = "Failed (time expired)",
                Count = 0,
            });
        }

        this._activeMatches.TryRemove("acheron", out _);
        await this.DespawnEventMobsAsync(match.GameContext, "acheron").ConfigureAwait(false);
    }

    private async ValueTask CompleteArcaBattleAsync(ActiveEventMatch match, SeasonNineEventsConfiguration cfg, bool isTimeout)
    {
        if (!match.TryComplete())
        {
            return;
        }

        var winners = match.GetArcaWinners(await this.GetArcaGuildsWithEnoughMembersAsync(match, cfg).ConfigureAwait(false));
        foreach (var winner in winners)
        {
            var login = winner.Account?.LoginName ?? string.Empty;
            var charName = winner.SelectedCharacter?.Name ?? winner.Name;
            await this.DeliverRewardAsync(
                match.GameContext,
                winner,
                login,
                charName,
                cfg.ArcaBattleWinnerZen,
                cfg.ArcaBattleWinnerCoins,
                cfg.ArcaBattleWinnerCoinType,
                -1,
                0,
                0,
                0,
                "Arca Battle Victory",
                "Chiến Thắng Chiến Trường Arca",
                cfg,
                $"s9-arca-{match.RunId}-{login}").ConfigureAwait(false);
        }

        var label = winners.Count > 0 ? $"{winners[0].SelectedCharacter?.Name ?? winners[0].Name}" : "No winner";
        var arcaFinishers = winners.Union(match.GetParticipantPlayers()).Distinct().ToList();
        await EventExtraPrizeService.GrantForEventAsync(
            match.GameContext,
            cfg.ArcaBattleExtraPrize,
            "s9-arca",
            match.RunId,
            winners,
            arcaFinishers,
            hasSeparateWinner: true,
            "Arca Battle",
            "Chiến Trường Arca").ConfigureAwait(false);
        await EventChannels.AnnounceAsync(
            match.GameContext,
            winners.Count > 0
                ? $"[Arca Battle] Victory claimed ({winners.Count} winner(s), lead: {label})!"
                : "[Arca Battle] Ended with no qualifying winners.",
            winners.Count > 0
                ? $"[Chiến Trường Arca] Đã phân định thắng lợi ({winners.Count} người thắng, dẫn đầu: {label})!"
                : "[Chiến Trường Arca] Kết thúc không có người chiến thắng.").ConfigureAwait(false);
        this.GetStore(cfg).RecordHistory(new S9EventHistoryEntry
        {
            EventKey = "arca",
            EventName = "Arca Battle",
            CompletedAtUtc = this.UtcNow(),
            Summary = isTimeout ? $"Time limit ({label})" : $"Conquered ({label})",
            Count = winners.Count,
        });

        this._activeMatches.TryRemove("arca", out _);
        await this.DespawnEventMobsAsync(match.GameContext, "arca").ConfigureAwait(false);
    }

    /// <summary>Gets the guilds which have enough members to win, or <c>null</c> when the host asks for no guild.</summary>
    private async ValueTask<HashSet<uint>?> GetArcaGuildsWithEnoughMembersAsync(ActiveEventMatch match, SeasonNineEventsConfiguration cfg)
    {
        if (cfg.ArcaBattleMinGuildMembers <= 1)
        {
            return null;
        }

        var result = new HashSet<uint>();
        foreach (var guildId in match.ScoringGuilds)
        {
            if (await this.GuildMemberCountAsync(match.GameContext, guildId).ConfigureAwait(false) >= cfg.ArcaBattleMinGuildMembers)
            {
                result.Add(guildId);
            }
        }

        return result;
    }

    private async ValueTask TryCompleteChaosCastleSurvivalAsync(ActiveEventMatch match, SeasonNineEventsConfiguration cfg, bool isTimeout)
    {
        if (match.Completed)
        {
            return;
        }

        var survivors = new List<Player>();
        await match.GameContext.ForEachPlayerAsync(p =>
        {
            if (p.CurrentMap?.Definition.Number == 97
                && !Bots.BotFairnessRules.IsBot(p)
                && p.IsAlive
                && !match.EliminatedPlayers.ContainsKey(p)
                && !p.PlayerState.CurrentState.IsDisconnectedOrFinished())
            {
                survivors.Add(p);
            }

            return Task.CompletedTask;
        }).ConfigureAwait(false);

        var mobsCleared = match.RemainingMobs == 0;
        var shouldFinish = isTimeout || (mobsCleared && survivors.Count <= 1);
        if (!shouldFinish || !match.TryComplete())
        {
            return;
        }

        await RegisterParticipantsAsync(match, 97).ConfigureAwait(false);
        if (match.ParticipantCount < cfg.ChaosCastleSurvivalMinPlayers)
        {
            await this.CancelForTooFewPlayersAsync(
                match,
                cfg,
                "Chaos Castle Survival",
                "Hỗn Nguyên Lâu Sinh Tồn",
                $"{cfg.ChaosCastleSurvivalMinPlayers} players",
                $"{cfg.ChaosCastleSurvivalMinPlayers} người chơi").ConfigureAwait(false);
            return;
        }

        var champion = survivors.OrderByDescending(p => match.GetScore(p)).FirstOrDefault()
            ?? match.GetTopScorersOrParticipants(allParticipants: false).FirstOrDefault();

        if (champion is not null)
        {
            var tz = TimetableEngine.ResolveTimeZone(cfg.TimeZone);
            var localNow = TimeZoneInfo.ConvertTimeFromUtc(this.UtcNow(), tz);
            var stage = SeasonNineEventsEngine.ResolveTournamentStage(
                localNow.Day,
                cfg.ChaosCastleSurvivalEliminationDays,
                cfg.ChaosCastleSurvivalSemiFinalDays,
                cfg.ChaosCastleSurvivalFinalDay);
            var giftNumber = SeasonNineEventsEngine.ResolveChaosCastleSurvivalGiftNumber(stage);
            var login = champion.Account?.LoginName ?? string.Empty;
            var charName = champion.SelectedCharacter?.Name ?? champion.Name;

            await this.DeliverRewardAsync(
                match.GameContext,
                champion,
                login,
                charName,
                cfg.ChaosCastleSurvivalWinnerZen,
                cfg.ChaosCastleSurvivalWinnerCoins,
                cfg.ChaosCastleSurvivalWinnerCoinType,
                14,
                giftNumber,
                0,
                1,
                $"Chaos Castle Survival ({stage}) Winner",
                $"Vô Địch Hỗn Nguyên Lâu Sinh Tồn ({stage})",
                cfg,
                $"s9-ccs-{match.RunId}-{login}").ConfigureAwait(false);

            if (stage == SeasonNineEventsEngine.TournamentStage.Final && cfg.ChaosCastleSurvivalFinalAwardItemGroup >= 0)
            {
                await this.DeliverRewardAsync(
                    match.GameContext,
                    champion,
                    login,
                    charName,
                    0,
                    0,
                    cfg.ChaosCastleSurvivalWinnerCoinType,
                    cfg.ChaosCastleSurvivalFinalAwardItemGroup,
                    cfg.ChaosCastleSurvivalFinalAwardItemNumber,
                    0,
                    1,
                    "Chaos Castle Survival Champion Badge",
                    "Huy Hiệu Vô Địch Hỗn Nguyên Lâu Sinh Tồn",
                    cfg,
                    $"s9-ccs-badge-{match.RunId}-{login}").ConfigureAwait(false);
            }

            await EventChannels.AnnounceAsync(
                match.GameContext,
                $"[Chaos Castle Survival] {charName} won ({stage})!",
                $"[Hỗn Nguyên Lâu Sinh Tồn] {charName} đã chiến thắng ({stage})!").ConfigureAwait(false);
            var ccsFinishers = survivors.Union(match.GetParticipantPlayers()).Append(champion).Distinct().ToList();
            await EventExtraPrizeService.GrantForEventAsync(
                match.GameContext,
                cfg.ChaosCastleSurvivalExtraPrize,
                "s9-ccs",
                match.RunId,
                [champion],
                ccsFinishers,
                hasSeparateWinner: true,
                "Chaos Castle Survival",
                "Hỗn Nguyên Lâu Sinh Tồn").ConfigureAwait(false);
            this.GetStore(cfg).RecordHistory(new S9EventHistoryEntry
            {
                EventKey = "ccs",
                EventName = "Chaos Castle Survival",
                CompletedAtUtc = this.UtcNow(),
                Summary = $"{charName} won ({stage})",
                Count = 1,
            });
        }
        else
        {
            this.GetStore(cfg).RecordHistory(new S9EventHistoryEntry
            {
                EventKey = "ccs",
                EventName = "Chaos Castle Survival",
                CompletedAtUtc = this.UtcNow(),
                Summary = "Ended (no survivor)",
                Count = 0,
            });
        }

        this._activeMatches.TryRemove("ccs", out _);
        await this.DespawnEventMobsAsync(match.GameContext, "ccs").ConfigureAwait(false);
    }

    private async ValueTask AdvanceOrCompleteTormentedSquareAsync(ActiveEventMatch match, SeasonNineEventsConfiguration cfg, bool isTimeout)
    {
        if (match.Completed)
        {
            return;
        }

        var roundIndex = Math.Clamp(match.CurrentRound - 1, 0, SeasonNineEventsEngine.TormentedSquareRounds.Count - 1);
        var currentSpec = SeasonNineEventsEngine.TormentedSquareRounds[roundIndex];
        match.AwardRoundBonusPoints(currentSpec.PointReward);

        var maxRounds = Math.Clamp(cfg.TormentedSquareRoundsCount, 1, SeasonNineEventsEngine.TormentedSquareRounds.Count);
        if (!isTimeout && match.CurrentRound < maxRounds)
        {
            match.CurrentRound++;
            var nextSpec = SeasonNineEventsEngine.TormentedSquareRounds[match.CurrentRound - 1];
            if (await match.GameContext.GetMapAsync(102).ConfigureAwait(false) is { } tsMap)
            {
                var spawnCount = (ushort)(nextSpec.IsBossRound ? Math.Min(nextSpec.Count, 5) : Math.Min(nextSpec.Count, 20));
                await this.SpawnEventMobsAsync(match.GameContext, tsMap, "tsquare", nextSpec.MonsterNumber, spawnCount, null, null, match).ConfigureAwait(false);
            }

            await this.BroadcastGoldenAsync(
                match.GameContext,
                nextSpec.IsBossRound
                    ? $"[Tormented Square] Boss Round {match.CurrentRound}/{maxRounds}!"
                    : $"[Tormented Square] Wave {match.CurrentRound}/{maxRounds} started!",
                nextSpec.IsBossRound
                    ? $"[Quảng Trường Đau Khổ] Vòng Boss {match.CurrentRound}/{maxRounds}!"
                    : $"[Quảng Trường Đau Khổ] Đợt quái {match.CurrentRound}/{maxRounds} bắt đầu!").ConfigureAwait(false);
            return;
        }

        await this.CompleteTormentedSquareAsync(match, cfg, completedAllWaves: !isTimeout).ConfigureAwait(false);
    }

    private async ValueTask CompleteTormentedSquareAsync(ActiveEventMatch match, SeasonNineEventsConfiguration cfg, bool completedAllWaves)
    {
        if (!match.TryComplete())
        {
            return;
        }

        await RegisterParticipantsAsync(match, 102).ConfigureAwait(false);
        var partySize = Math.Max(1, cfg.TormentedSquareMinPartyUsers);
        if (match.ParticipantCount < cfg.TormentedSquareMinPlayers || match.CountTeams(partySize) < cfg.TormentedSquareMinTeams)
        {
            await this.CancelForTooFewPlayersAsync(
                match,
                cfg,
                "Tormented Square",
                "Quảng Trường Đau Khổ",
                $"{cfg.TormentedSquareMinPlayers} players in {cfg.TormentedSquareMinTeams} parties of {partySize} or more",
                $"{cfg.TormentedSquareMinPlayers} người chơi trong {cfg.TormentedSquareMinTeams} tổ đội từ {partySize} người").ConfigureAwait(false);
            return;
        }

        var winners = match.GetTopScorersOrParticipants(allParticipants: false);
        var tz = TimetableEngine.ResolveTimeZone(cfg.TimeZone);
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(this.UtcNow(), tz);
        var inClaimWindow = SeasonNineEventsEngine.IsInRewardDayRange(localNow.Day, cfg.TormentedSquareRewardDayFrom, cfg.TormentedSquareRewardDayTo);

        foreach (var winner in winners)
        {
            var login = winner.Account?.LoginName ?? string.Empty;
            var charName = winner.SelectedCharacter?.Name ?? winner.Name;
            await this.DeliverRewardAsync(
                match.GameContext,
                winner,
                login,
                charName,
                cfg.TormentedSquareWinnerZen,
                cfg.TormentedSquareWinnerCoins,
                cfg.TormentedSquareWinnerCoinType,
                -1,
                0,
                0,
                0,
                "Tormented Square Champion",
                "Chiến Thắng Quảng Trường Đau Khổ",
                cfg,
                $"s9-tsquare-{match.RunId}-{login}").ConfigureAwait(false);
        }

        var leadName = winners.Count > 0 ? winners[0].SelectedCharacter?.Name ?? winners[0].Name : "None";
        var tsquareFinishers = winners.Union(match.GetParticipantPlayers()).Distinct().ToList();
        await EventExtraPrizeService.GrantForEventAsync(
            match.GameContext,
            cfg.TormentedSquareExtraPrize,
            "s9-tsquare",
            match.RunId,
            winners,
            tsquareFinishers,
            hasSeparateWinner: true,
            "Tormented Square",
            "Quảng Trường Đau Khổ").ConfigureAwait(false);
        var windowNoteEn = inClaimWindow ? " (Tournament claim window open)" : string.Empty;
        var windowNoteVi = inClaimWindow ? " (Đang mở ngày nhận thưởng giải đấu)" : string.Empty;
        await EventChannels.AnnounceAsync(
            match.GameContext,
            winners.Count > 0
                ? $"[Tormented Square] Finished at Round {match.CurrentRound}! Winner: {leadName}{windowNoteEn}."
                : "[Tormented Square] Ended with no scorers.",
            winners.Count > 0
                ? $"[Quảng Trường Đau Khổ] Kết thúc ở vòng {match.CurrentRound}! Thắng: {leadName}{windowNoteVi}."
                : "[Quảng Trường Đau Khổ] Kết thúc không có người ghi điểm.").ConfigureAwait(false);
        this.GetStore(cfg).RecordHistory(new S9EventHistoryEntry
        {
            EventKey = "tsquare",
            EventName = "Tormented Square",
            CompletedAtUtc = this.UtcNow(),
            Summary = completedAllWaves ? $"Cleared {match.CurrentRound} waves ({leadName})" : $"Ended wave {match.CurrentRound} ({leadName})",
            Count = winners.Count,
        });

        this._activeMatches.TryRemove("tsquare", out _);
        await this.DespawnEventMobsAsync(match.GameContext, "tsquare").ConfigureAwait(false);
    }

    internal sealed class ActiveEventMatch(string eventKey, IGameContext gameContext, DateTime startedAtUtc, DateTime deadlineUtc)
    {
        private readonly object _sync = new();
        private readonly HashSet<Monster> _aliveMobs = [];
        private readonly Dictionary<Player, int> _scores = [];
        private readonly HashSet<Player> _roundKillers = [];
        private readonly HashSet<Player> _participantPlayers = [];
        private readonly Dictionary<uint, int> _guildScores = [];
        private readonly Dictionary<uint, HashSet<string>> _arcaGuildMembers = [];
        private readonly Dictionary<string, Party?> _participants = new(StringComparer.OrdinalIgnoreCase);
        private int _completed;

        public string RunId { get; } = Guid.NewGuid().ToString("N")[..12];

        public string EventKey { get; } = eventKey;

        public IGameContext GameContext { get; } = gameContext;

        public DateTime StartedAtUtc { get; } = startedAtUtc;

        public DateTime DeadlineUtc { get; } = deadlineUtc;

        public int CurrentRound { get; set; }

        public int ShrinkingStage { get; set; }

        public ConcurrentDictionary<Player, byte> EliminatedPlayers { get; } = new();

        public bool Completed => Volatile.Read(ref this._completed) == 1;

        public int RemainingMobs
        {
            get
            {
                lock (this._sync)
                {
                    return this._aliveMobs.Count;
                }
            }
        }

        /// <summary>Gets the number of accounts which took part; who leaves and comes back counts once.</summary>
        public int ParticipantCount
        {
            get
            {
                lock (this._sync)
                {
                    return this._participants.Count;
                }
            }
        }

        public IReadOnlyList<uint> ScoringGuilds
        {
            get
            {
                lock (this._sync)
                {
                    return this._guildScores.Keys.ToList();
                }
            }
        }

        public bool TryAdmitArcaParticipant(Player player, int maxGuilds, int maxMembersPerGuild, out string? refusalReason)
        {
            refusalReason = null;
            if (Bots.BotFairnessRules.IsBot(player))
            {
                return true;
            }

            if (player.Account?.LoginName is not { Length: > 0 } login
                || player.GuildStatus?.GuildId is not { } guildId
                || guildId == 0)
            {
                refusalReason = "no_guild";
                return false;
            }

            lock (this._sync)
            {
                if (this._arcaGuildMembers.TryGetValue(guildId, out var members))
                {
                    if (members.Contains(login))
                    {
                        return true;
                    }

                    if (maxMembersPerGuild > 0 && members.Count >= maxMembersPerGuild)
                    {
                        refusalReason = "max_members";
                        return false;
                    }

                    members.Add(login);
                    return true;
                }

                if (maxGuilds > 0 && this._arcaGuildMembers.Count >= maxGuilds)
                {
                    refusalReason = "max_guilds";
                    return false;
                }

                this._arcaGuildMembers[guildId] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { login };
                return true;
            }
        }

        public void RegisterParticipant(Player player)
        {
            if (Bots.BotFairnessRules.IsBot(player) || player.Account?.LoginName is not { Length: > 0 } login)
            {
                return;
            }

            lock (this._sync)
            {
                this._participants[login] = player.Party ?? this._participants.GetValueOrDefault(login);
                this._participantPlayers.Add(player);
            }
        }

        public List<Player> GetParticipantPlayers()
        {
            lock (this._sync)
            {
                return this._scores.Keys.Union(this._participantPlayers).ToList();
            }
        }

        public int CountTeams(int partySize)
        {
            lock (this._sync)
            {
                var parties = this._participants.Values.OfType<Party>().GroupBy(p => p).Count(g => g.Count() >= partySize);
                return partySize > 1 ? parties : parties + this._participants.Values.Count(p => p is null);
            }
        }

        public bool TryComplete() => Interlocked.Exchange(ref this._completed, 1) == 0;

        public void RegisterMob(Monster mob)
        {
            lock (this._sync)
            {
                this._aliveMobs.Add(mob);
            }
        }

        public void RecordKill(Player killer, int points)
        {
            lock (this._sync)
            {
                this._scores[killer] = this._scores.GetValueOrDefault(killer) + points;
                this._roundKillers.Add(killer);
                if (killer.GuildStatus is { GuildId: > 0 } gs)
                {
                    this._guildScores[gs.GuildId] = this._guildScores.GetValueOrDefault(gs.GuildId) + points;
                }
            }
        }

        public bool OnMobKilled(Monster mob, Player? killer, int points)
        {
            lock (this._sync)
            {
                this._aliveMobs.Remove(mob);
                if (killer is not null)
                {
                    this._scores[killer] = this._scores.GetValueOrDefault(killer) + points;
                    this._roundKillers.Add(killer);
                    if (killer.GuildStatus is { GuildId: > 0 } gs)
                    {
                        this._guildScores[gs.GuildId] = this._guildScores.GetValueOrDefault(gs.GuildId) + points;
                    }
                }

                return this._aliveMobs.Count == 0;
            }
        }

        public void AddScore(Player player, int points)
        {
            lock (this._sync)
            {
                this._scores[player] = this._scores.GetValueOrDefault(player) + points;
            }
        }

        public int GetScore(Player player)
        {
            lock (this._sync)
            {
                return this._scores.GetValueOrDefault(player);
            }
        }

        public void AwardRoundBonusPoints(int bonusPoints)
        {
            lock (this._sync)
            {
                foreach (var player in this._roundKillers)
                {
                    this._scores[player] = this._scores.GetValueOrDefault(player) + bonusPoints;
                }

                this._roundKillers.Clear();
            }
        }

        public List<Player> GetTopScorersOrParticipants(bool allParticipants)
        {
            lock (this._sync)
            {
                if (this._scores.Count == 0)
                {
                    return [];
                }

                if (allParticipants)
                {
                    return this._scores.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).ToList();
                }

                var best = this._scores.Values.Max();
                return this._scores.Where(kv => kv.Value == best).Select(kv => kv.Key).ToList();
            }
        }

        public List<Player> GetArcaWinners(IReadOnlySet<uint>? allowedGuilds)
        {
            lock (this._sync)
            {
                if (allowedGuilds is not null)
                {
                    var strongest = this._guildScores.Where(kv => allowedGuilds.Contains(kv.Key)).OrderByDescending(kv => kv.Value).Select(kv => kv.Key).FirstOrDefault();
                    return strongest > 0 ? this._scores.Keys.Where(p => p.GuildStatus?.GuildId == strongest).ToList() : [];
                }

                if (this._guildScores.Count > 0)
                {
                    var winningGuildId = this._guildScores.OrderByDescending(kv => kv.Value).First().Key;
                    var guildWinners = this._scores.Keys.Where(p => p.GuildStatus?.GuildId == winningGuildId).ToList();
                    if (guildWinners.Count > 0)
                    {
                        return guildWinners;
                    }
                }

                if (this._scores.Count == 0)
                {
                    return [];
                }

                var best = this._scores.Values.Max();
                return this._scores.Where(kv => kv.Value == best).Select(kv => kv.Key).ToList();
            }
        }
    }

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
        SeasonNineEventsConfiguration cfg,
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
            var owed = new S9EventOwedReward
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
    private async ValueTask QueueAndDeliverGoodsAsync(IGameContext gameContext, Player? player, S9EventOwedReward owed, SeasonNineEventsConfiguration cfg, string reference)
    {
        if (player?.Account?.LoginName is not { } playerLogin || !string.Equals(playerLogin, owed.LoginName, StringComparison.OrdinalIgnoreCase))
        {
            player = null;
        }

        var accountId = player?.Account is { } account ? account.GetId() : await EventRewardLedger.AccountIdOfAsync(gameContext, owed.LoginName).ConfigureAwait(false);
        var rewardId = EventRewardLedger.RewardIdFor(WaitingRewardKind, reference, owed.LoginName, owed.CharacterName);
        owed.RewardId = rewardId.ToString("N");
        var logger = gameContext.LoggerFactory.CreateLogger<SeasonNineEventsPlugIn>();
        if (!await EventRewardLedger.QueueAsync(gameContext, accountId, WaitingRewardKind, rewardId, owed.CharacterName, System.Text.Json.JsonSerializer.Serialize(owed), logger).ConfigureAwait(false))
        {
            // The database can't take the row (or the account has no id): as before, the reward goes straight into the
            // bag, or the state file keeps it (same id, same payload) until the next login moves it into the database.
            if (player is not null && await SeasonNineEventsEngine.TryDeliverGoodsAsync(player, owed).ConfigureAwait(false))
            {
                return;
            }

            this.GetStore(cfg).QueueOwedReward(owed);
            if (player is not null)
            {
                await this.SendLocalizedBlueAsync(player, "Bag full or Zen capped — your Season 9 reward is waiting and will be delivered when there is room.", "Túi đầy hoặc kịch Zen — phần thưởng Season 9 đang chờ và sẽ được phát khi còn chỗ.").ConfigureAwait(false);
            }

            return;
        }

        if (player is null)
        {
            return;
        }

        var delivered = await this.DeliverWaitingGoodsAsync(player, cfg, announce: false).ConfigureAwait(false);
        if (!delivered.Contains(rewardId))
        {
            if (!player.IsEveryItemStored)
            {
                await this.SendLocalizedBlueAsync(
                    player,
                    "Your Season 9 reward is waiting and will be delivered once you close the open window.",
                    "Phần thưởng Season 9 đang chờ và sẽ được phát khi bạn đóng cửa sổ đang mở.").ConfigureAwait(false);
            }
            else
            {
                await this.SendLocalizedBlueAsync(player, "Bag full or Zen capped — your Season 9 reward is waiting and will be delivered when there is room.", "Túi đầy hoặc kịch Zen — phần thưởng Season 9 đang chờ và sẽ được phát khi còn chỗ.").ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Moves the rewards which the state file keeps into the database (same id, same payload; taken from the file only
    /// once written), then gives every waiting reward of the character which fits.
    /// </summary>
    private async ValueTask<HashSet<Guid>> DeliverWaitingGoodsAsync(Player player, SeasonNineEventsConfiguration cfg, bool announce)
    {
        var login = player.Account?.LoginName;
        if (string.IsNullOrWhiteSpace(login) || player.Account is not { } account || account.GetId() == Guid.Empty)
        {
            return [];
        }

        var store = this.GetStore(cfg);
        var logger = player.GameContext.LoggerFactory.CreateLogger<SeasonNineEventsPlugIn>();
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
            async payload => System.Text.Json.JsonSerializer.Deserialize<S9EventOwedReward>(payload) is { } reward
                && await SeasonNineEventsEngine.TryDeliverGoodsAsync(player, reward).ConfigureAwait(false)).ConfigureAwait(false);
        if (announce)
        {
            foreach (var (_, payload) in delivered)
            {
                if (System.Text.Json.JsonSerializer.Deserialize<S9EventOwedReward>(payload) is { } reward)
                {
                    await this.SendLocalizedBlueAsync(player, $"Delivered queued Season 9 reward: {reward.ReasonEn}.", $"Đã phát phần thưởng Season 9 chờ nhận: {reward.ReasonVi}.").ConfigureAwait(false);
                }
            }
        }

        return delivered.Select(d => d.Id).ToHashSet();
    }

    private async ValueTask WarpPlayerToMapAsync(Player player, short mapNumber, byte x, byte y)
    {
        var mapDef = player.GameContext.Configuration.Maps.FirstOrDefault(m => m.Number == mapNumber)
            ?? player.GameContext.Configuration.Maps.FirstOrDefault(m => m.Number == 0);
        if (mapDef is null)
        {
            return;
        }

        await player.WarpToAsync(new ExitGate { Map = mapDef, X1 = x, X2 = x, Y1 = y, Y2 = y }).ConfigureAwait(false);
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

    /// <summary>
    /// Finds out whether a due event takes place on this channel. When the chosen channel is off, it's written down.
    /// </summary>
    private bool IsHeldHere(IGameContext gameContext, SeasonNineEventsConfiguration cfg, string eventKey, string slotKey)
    {
        var role = EventChannels.RoleOf(gameContext, cfg.GameServerId);
        if (role == EventChannels.Role.ReportChannelOff && this.GetStore(cfg).RecordMissedSlot(eventKey, slotKey))
        {
            gameContext.LoggerFactory.CreateLogger<SeasonNineEventsPlugIn>().LogWarning("The event {Event} of {Slot} didn't take place, because its channel {Channel} is off.", eventKey, slotKey, cfg.GameServerId);
        }

        if (role == EventChannels.Role.Host)
        {
            this._activeHostContext ??= gameContext;
            return true;
        }

        return false;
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

    private SeasonNineEventsStore GetStore(SeasonNineEventsConfiguration cfg) =>
        this._store ??= SeasonNineEventsStore.Open(cfg.FileName);
}

// <copyright file="CrywolfContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.ExtraEventPrizes;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.World;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>The fight for Crywolf. It takes place on one server; the others only follow how it ends.</summary>
/// <remarks>
/// Unconfirmed: the clients are told about the altars, the leaders and the time as soon as something changes, at most once a second;
/// and before the first announcement of a fight an altar has the number of all contracts.
/// </remarks>
public sealed class CrywolfContext : IEventStateProvider, IDeathObserver
{
    private const byte MountGroup = 13;
    private const string RankNames = "DCBAS";
    private static readonly short[] MountNumbers = [2, 3, 37];
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);
    private readonly SemaphoreSlim _turn = new(1);
    private readonly GameContext _gameContext;
    private readonly CrywolfEventDefinition _settings;
    private readonly CrywolfStorage _storage;
    private readonly CrywolfPopulation _population;
    private readonly CrywolfEffects _effects = new();
    private readonly ILogger _logger;
    private readonly Dictionary<Player, int> _scores = [];
    private readonly List<Player> _heroes = [];
    private volatile IReadOnlyList<CrywolfAltar> _altars = [];
    private volatile CrywolfData? _data;
    private volatile CrywolfState _state;
    private volatile Monster? _balgass;
    private volatile bool _isBalgassDead;
    private volatile CrywolfOccupationState _fortress;
    private volatile CrywolfArmy? _army;
    private GameMap? _map;
    private DateTime _stateStart;
    private DateTime _nextState;
    private DateTime _nextNotification;
    private DateTime _nextPoll;
    private DateTime? _lastStart;
    private bool _hasBalgassCome;
    private (GameMap Map, CrywolfOccupationState State)? _loadedFortress;
    private bool _hasBarrier;
    private string? _shownAltars;
    private (int Health, int Count)? _shownLeaders;
    private int _shownMinutes;

    /// <summary>Initializes a new instance of the <see cref="CrywolfContext"/> class.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="settings">The settings.</param>
    public CrywolfContext(GameContext gameContext, CrywolfEventDefinition settings)
    {
        (this._gameContext, this._settings) = (gameContext, settings);
        this._storage = new(gameContext);
        this._population = new(gameContext, settings, () => this._fortress);
        this._logger = gameContext.LoggerFactory.CreateLogger<CrywolfContext>();
    }

    /// <summary>Gets how far the event is.</summary>
    public CrywolfState State => this._state;

    /// <summary>Gets a value indicating whether the fight takes place on this server.</summary>
    public bool IsEventServer => this._gameContext is not IGameServerContext server || server.Id == this._settings.GameServerId;

    /// <summary>Gets the number of the server on which the event runs.</summary>
    public byte EventServerId => this._settings.GameServerId;

    /// <summary>Gets who has the fortress.</summary>
    public CrywolfOccupationState Occupation => GetOccupation(this._data, this._gameContext.Clock.UtcNow, this._settings.LongestWar);

    /// <summary>Gets a value indicating whether there was a fight already. Before the first one nothing has changed anywhere.</summary>
    public bool HasBattleResult => this._data?.LastBattleEnd is not null;

    /// <summary>Gets a value indicating whether the advantages of a victory count.</summary>
    public bool IsBenefitActive => this._settings.IsBenefitActive && this.HasBattleResult && this.Occupation == CrywolfOccupationState.Peace;

    /// <summary>Gets a value indicating whether the disadvantages of a defeat count.</summary>
    public bool IsPenaltyActive => this._settings.IsPenaltyActive && this.HasBattleResult && this.Occupation == CrywolfOccupationState.Occupied;

    /// <summary>Gets the time until the next state.</summary>
    public TimeSpan RemainingTime => this._state != CrywolfState.None && this._nextState - this._gameContext.Clock.UtcNow is { Ticks: > 0 } time ? time : TimeSpan.Zero;

    /// <summary>Gets the number of altars with a valid contract.</summary>
    public int ContractedAltarCount => this._altars.Count(x => x.State == CrywolfAltarState.Contracted);

    /// <summary>Gets the strength of the barrier around the statue in percent.</summary>
    public int ShieldPercentage => CrywolfEventDefinition.GetShieldPercentage([.. this._altars.Where(x => x.State == CrywolfAltarState.Contracted).Select(x => x.GetHealth())]);

    /// <inheritdoc />
    public bool IsEventRunning => this._state is CrywolfState.Ready or CrywolfState.Start;

    /// <summary>Finds who has the fortress.</summary>
    /// <param name="data">What is stored.</param>
    /// <param name="now">The present time.</param>
    /// <param name="longestWar">The time after which a fight must be over.</param>
    /// <returns>Who has it. If a fight took too long, the result before it counts.</returns>
    public static CrywolfOccupationState GetOccupation(CrywolfData? data, DateTime now, TimeSpan longestWar)
        => data is { IsWarRunning: true } && !(now - data.WarStart > longestWar) ? CrywolfOccupationState.War
            : data is { IsOccupied: true } ? CrywolfOccupationState.Occupied
            : CrywolfOccupationState.Peace;

    /// <inheritdoc />
    public bool IsSpawnWaveActive(byte waveNumber)
        => this.IsEventRunning && (this._settings.IsArmyWave(waveNumber) || (waveNumber == this._settings.BalgassWaveNumber && this._balgass is not null));

    /// <summary>Looks what has changed. It's called again and again.</summary>
    /// <param name="isForced">Whether the event has to go to its next state now.</param>
    /// <returns>The task.</returns>
    public async ValueTask UpdateAsync(bool isForced = false)
    {
        await this._turn.WaitAsync().ConfigureAwait(false);
        try
        {
            var now = this._gameContext.Clock.UtcNow;
            if (!this.IsEventServer)
            {
                await this.PollAsync(now).ConfigureAwait(false);
            }
            else
            {
                if (this._data is null)
                {
                    // A fight which was going on when the server ended is over.
                    this._data = await this._storage.ChangeAsync(x => x.IsWarRunning = false).ConfigureAwait(false);
                    this._fortress = this.Occupation;
                }

                await this.UpdateStateAsync(now, isForced).ConfigureAwait(false);
            }

            await this.RefreshFortressAsync().ConfigureAwait(false);
            await this.ShowEffectsAsync().ConfigureAwait(false);
        }
        finally
        {
            this._turn.Release();
        }
    }

    /// <summary>Takes away a monster which has just come to the fortress, if it has to be away.</summary>
    /// <param name="map">The map.</param>
    /// <param name="npc">The monster.</param>
    /// <returns>The task.</returns>
    public ValueTask RemoveCommonMonsterAsync(GameMap map, NonPlayerCharacter npc) => this._population.RemoveAsync(map, npc);

    /// <summary>Determines whether the fight takes place on a map right now.</summary>
    /// <param name="map">The map.</param>
    /// <returns><c>true</c> if so.</returns>
    public bool IsFightAt(GameMap? map) => this._state == CrywolfState.Start && this.IsEventServer && map?.Definition.Number == this._settings.MapNumber;

    /// <summary>Determines whether a character is hidden at the moment, so that nobody can talk to it.</summary>
    /// <param name="npc">The character.</param>
    /// <returns><c>true</c> if it's hidden.</returns>
    public bool IsHidden(NonPlayerCharacter npc) => npc.CurrentMap.Definition.Number == this._settings.MapNumber && this._population.IsHidden(npc);

    /// <summary>Shows a player how it stands.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public ValueTask ShowCurrentStateAsync(Player player)
    {
        var (occupation, state) = (this.Occupation, this._state);
        player.Show<ICrywolfEventViewPlugIn>(x => x.ShowStateAsync(occupation, state));
        if (this.IsEventRunning)
        {
            var (shield, altars, time) = (this.ShieldPercentage, this.GetAltarStates(), this.RemainingTime);
            player.Show<ICrywolfEventViewPlugIn>(x => x.ShowStatueAndAltarsAsync(shield, altars));
            player.Show<ICrywolfEventViewPlugIn>(x => x.ShowRemainingTimeAsync(time));
        }

        return default;
    }

    /// <summary>Lets a player begin the contract with an altar.</summary>
    /// <param name="player">The player.</param>
    /// <param name="altarId">The number of the object on the map.</param>
    /// <returns>What came of it.</returns>
    public async ValueTask<CrywolfContractResult> ContractAltarAsync(Player player, ushort altarId)
    {
        await this._turn.WaitAsync().ConfigureAwait(false);
        try
        {
            var npc = player.CurrentMap?.GetObject(altarId) as NonPlayerCharacter;
            var index = npc is null ? -1 : this._settings.AltarNumbers.IndexOf(npc.Definition.Number);
            if (index < 0)
            {
                return CrywolfContractResult.UnknownAltar;
            }

            var altar = this._altars.ElementAtOrDefault(index) ?? new CrywolfAltar(index, this._settings);
            var isRunning = this.IsEventRunning && player.CurrentMap == this._map;
            var isHeld = isRunning && altar.Contractor == player;
            var result = isHeld ? CrywolfContractResult.Success
                : !isRunning ? CrywolfContractResult.NotActive
                : !altar.IsFree ? CrywolfContractResult.NotAvailable
                : this.CheckPlayer(player) ?? altar.TryContract(player, npc!, this._gameContext.Clock.UtcNow);
            if (!isHeld)
            {
                this.TellResult(player, result, altar.Number);
            }

            var (isContracted, state) = (result == CrywolfContractResult.Success, altar.ClientState);
            player.Show<ICrywolfEventViewPlugIn>(x => x.ShowContractResultAsync(isContracted, index, state));
            if (isContracted && !isHeld)
            {
                this.TellMap(() => Format(PlayerMessage.CrywolfContractAttempt, player.Name, altar.Number), player);
                this.ShowAltars();
            }

            return result;
        }
        finally
        {
            this._turn.Release();
        }
    }

    /// <inheritdoc />
    async ValueTask IDeathObserver.OnDeathAsync(IAttackable killed, DeathInformation death)
    {
        if (!this.IsEventRunning || killed is not AttackableNpcBase npc)
        {
            return;
        }

        var killer = death.Killer as Player ?? death.Killer.Owner as Player;
        await this._turn.WaitAsync().ConfigureAwait(false);
        try
        {
            if (killer is not null && this._settings.MonsterScores.FirstOrDefault(x => x.MonsterNumber == npc.Definition.Number) is { } worth)
            {
                killer.ShowMessage(() => Format(PlayerMessage.CrywolfCurrentScore, this.AddScore(killer, worth.Score)));
            }

            if (npc.Definition.Number == this._settings.DarkElfNumber)
            {
                this.TellMap(() => Format(PlayerMessage.CrywolfDarkElfKilled, npc.SpawnArea.WaveNumber, killer?.Name ?? string.Empty));
            }

            if (npc == this._balgass)
            {
                this._isBalgassDead = true;
                this.TellMap(() => Format(PlayerMessage.CrywolfBalgassKilled, killer?.Name ?? string.Empty));
                await this.UpdateStateAsync(this._gameContext.Clock.UtcNow, false).ConfigureAwait(false);
            }
        }
        finally
        {
            this._turn.Release();
        }
    }

    private static string Format(string text, params object[] values) => string.Format(CultureInfo.InvariantCulture, text, values);

    private static string GetCountdown(TimeSpan time, string minutes, string seconds)
        => time >= TimeSpan.FromMinutes(1) ? Format(minutes, (int)Math.Ceiling(time.TotalMinutes)) : Format(seconds, (int)Math.Ceiling(time.TotalSeconds));

    private async ValueTask PollAsync(DateTime now)
    {
        if (this._data is null || now >= this._nextPoll)
        {
            this._nextPoll = now + PollInterval;
            this._data = await this._storage.LoadAsync().ConfigureAwait(false);
        }

        this._fortress = this.Occupation;
    }

    private async ValueTask UpdateStateAsync(DateTime now, bool isForced)
    {
        var isTimeUp = isForced || now >= this._nextState;
        switch (this._state)
        {
            case CrywolfState.None when isForced || this.IsItTimeToStart(now):
                await this.BeginAsync(now).ConfigureAwait(false);
                break;
            case CrywolfState.Notify1 when isTimeUp:
                await this.ClearFortressAsync(now).ConfigureAwait(false);
                break;
            case CrywolfState.Notify1 when now >= this._nextNotification:
                this._nextNotification = now + this._settings.NotificationInterval;
                await this.TellEverybodyAsync(() => PlayerMessage.CrywolfNotify1).ConfigureAwait(false);
                break;
            case CrywolfState.Notify2 when isTimeUp:
                await this.PrepareAsync(now).ConfigureAwait(false);
                break;
            case CrywolfState.Notify2 when now >= this._nextNotification:
                this._nextNotification = now + this._settings.NotificationInterval;
                await this.TellEverybodyAsync(() => GetCountdown(this.RemainingTime, PlayerMessage.CrywolfContractsStartInMinutes, PlayerMessage.CrywolfContractsStartInSeconds)).ConfigureAwait(false);
                break;
            case CrywolfState.Ready:
                this.UpdateAltars(now);
                if (isTimeUp)
                {
                    this.SetState(CrywolfState.Start, now, this._settings.BattleDuration);
                    this.TellMap(() => PlayerMessage.CrywolfStart);
                    await this.UpdateBattleAsync(now, false).ConfigureAwait(false);
                }

                break;
            case CrywolfState.Start when isForced && !this._hasBalgassCome:
                this._stateStart = now - this._settings.BalgassAppearanceDelay;
                this._nextState = this._stateStart + this._settings.BattleDuration;
                this.UpdateAltars(now);
                await this.UpdateBattleAsync(now, false).ConfigureAwait(false);
                break;
            case CrywolfState.Start:
                this.UpdateAltars(now);
                await this.UpdateBattleAsync(now, isTimeUp).ConfigureAwait(false);
                break;
            case CrywolfState.End when isTimeUp:
                await this.CleanUpAsync(now).ConfigureAwait(false);
                break;
            case CrywolfState.EndCycle when isTimeUp:
                this.SetState(CrywolfState.None, now, TimeSpan.Zero);
                break;
            default:
                // It goes on as before.
                break;
        }

        if (this.IsEventRunning)
        {
            this.UpdateArmy(now);
            this.ShowProgress();
        }
    }

    private bool IsItTimeToStart(DateTime now)
        => !(now - this._lastStart <= PeriodicTaskConfiguration.StartWindow) && this._settings.IsItTimeToStart(now, this._gameContext.ServerTimeZone);

    private async ValueTask BeginAsync(DateTime now)
    {
        this._lastStart = now;
        if (this._map is null
            && this._gameContext.Configuration.Maps.FirstOrDefault(x => x.Number == this._settings.MapNumber) is { } definition
            && await this._gameContext.GetMapAsync(definition).ConfigureAwait(false) is { } map)
        {
            (this._map, map.DeathObserver) = (map, this);
        }

        if (this._map is null)
        {
            this._logger.LogWarning("The fight for Crywolf can't begin without the map {Map}.", this._settings.MapNumber);
            return;
        }

        this._nextNotification = now + this._settings.NotificationInterval;
        this.SetState(CrywolfState.Notify1, now, this._settings.Notify1Duration);
        await this.TellEverybodyAsync(() => PlayerMessage.CrywolfNotify1).ConfigureAwait(false);
    }

    private async ValueTask ClearFortressAsync(DateTime now)
    {
        this._data = await this._storage.ChangeAsync(x => (x.IsWarRunning, x.WarStart) = (true, now)).ConfigureAwait(false);
        this._scores.Clear();
        this._heroes.Clear();
        this._altars = [.. this._settings.AltarNumbers.Select((_, i) => new CrywolfAltar(i, this._settings))];
        (this._balgass, this._hasBalgassCome, this._isBalgassDead) = (null, false, false);
        (this._hasBarrier, this._shownAltars, this._shownLeaders, this._shownMinutes) = (false, null, null, -1);
        this._nextNotification = now + this._settings.NotificationInterval;
        this.SetState(CrywolfState.Notify2, now, this._settings.Notify2Duration);
        this._fortress = CrywolfOccupationState.War;
        await this.RefreshFortressAsync().ConfigureAwait(false);
        await this.TellEverybodyAsync(() => PlayerMessage.CrywolfNotify2).ConfigureAwait(false);
    }

    private async ValueTask PrepareAsync(DateTime now)
    {
        this.SetState(CrywolfState.Ready, now, this._settings.ReadyDuration);
        await this.TellEverybodyAsync(() => PlayerMessage.CrywolfReady).ConfigureAwait(false);
        this.TellMap(() => GetCountdown(this._settings.ReadyDuration, PlayerMessage.CrywolfAttackStartsInMinutes, PlayerMessage.CrywolfAttackStartsInSeconds));
        this._army = new(this._gameContext, this._settings, this._map!, this);
        await this._army.GatherAsync().ConfigureAwait(false);
    }

    /// <summary>Checks how the fight goes. The death of Balgass counts first, so the last contract can end at the same time.</summary>
    private async ValueTask UpdateBattleAsync(DateTime now, bool isTimeUp)
    {
        if (this._isBalgassDead)
        {
            this.TellMap(() => PlayerMessage.CrywolfBalgassDefeated);
            await this.EndBattleAsync(now, true).ConfigureAwait(false);
        }
        else if (this.ContractedAltarCount == 0)
        {
            this.TellMap(() => PlayerMessage.CrywolfNoAltarContracted);
            await this.EndBattleAsync(now, false).ConfigureAwait(false);
        }
        else if (isTimeUp)
        {
            var isBalgassAlive = this._balgass is { IsAlive: true };
            if (isBalgassAlive)
            {
                this.TellMap(() => PlayerMessage.CrywolfBalgassAlive);
            }

            await this.EndBattleAsync(now, !isBalgassAlive).ConfigureAwait(false);
        }
        else if (!this._hasBalgassCome && now >= this._stateStart + this._settings.BalgassAppearanceDelay)
        {
            this._hasBalgassCome = true;
            this._balgass = await this._army!.CallBalgassAsync().ConfigureAwait(false);
            if (this._balgass is not null)
            {
                this.TellMap(() => PlayerMessage.CrywolfBalgassAppeared);
            }
        }
        else
        {
            // The fight goes on.
        }
    }

    private void UpdateArmy(DateTime now)
    {
        var stage = this._state != CrywolfState.Start ? CrywolfArmyStage.Wait
            : now < this._stateStart + this._settings.StatueAttackDelay ? CrywolfArmyStage.Advance
            : CrywolfArmyStage.AttackGoal;
        if (stage != this._army!.Stage)
        {
            this._army.Stage = stage;
            if (stage == CrywolfArmyStage.AttackGoal)
            {
                this.TellMap(() => PlayerMessage.CrywolfStatueAttack);
            }
        }
    }

    private async ValueTask EndBattleAsync(DateTime now, bool isDefended)
    {
        this.SetState(CrywolfState.End, now, this._settings.EndDuration);
        this._data = await this._storage.ChangeAsync(x => (x.IsWarRunning, x.IsOccupied, x.LastBattleEnd) = (false, !isDefended, now)).ConfigureAwait(false);
        this.ShowState();
        await this.TellEverybodyAsync(() => isDefended ? PlayerMessage.CrywolfDefenseSucceeded : PlayerMessage.CrywolfDefenseFailed).ConfigureAwait(false);
        var contractors = this._altars.Where(x => x.State == CrywolfAltarState.Contracted).Select(x => x.Contractor!).ToList();
        foreach (var player in contractors)
        {
            this.AddScore(player, this._settings.ContractorScore);
            if (isDefended)
            {
                await player.RunLoggedAsync(() => this.GiveRewardAsync(player)).ConfigureAwait(false);
            }
        }

        var players = this.GetPlayers();
        foreach (var player in players)
        {
            var rank = this._settings.GetRank(this._scores.GetValueOrDefault(player));
            var experience = this._settings.GetExperience(rank, isDefended);
            player.Show<ICrywolfEventViewPlugIn>(x => x.ShowPersonalRankAsync(rank, experience));
            player.ShowMessage(() => Format(PlayerMessage.CrywolfRankResult, RankNames[Math.Min(rank, RankNames.Length - 1)], experience));
            if (experience > 0)
            {
                await player.RunLoggedAsync(() => player.AddExperienceAsync(experience)).ConfigureAwait(false);
            }
        }

        this._heroes.AddRange(players.Where(x => this._scores.GetValueOrDefault(x) > 0).OrderByDescending(x => this._scores[x]).Take(this._settings.HeroCount));
        List<CrywolfHero> heroes = [.. this._heroes.Select(x => new CrywolfHero(x.Name, this._scores[x], x.SelectedCharacter?.CharacterClass?.Number ?? 0))];
        this.ShowToMap<ICrywolfEventViewPlugIn>(x => x.ShowHeroListAsync(heroes));
        if (isDefended)
        {
            // Store hero prizes at the end of the battle instead of during clean-up. Whoever also protected an altar gets a second item.
            foreach (var hero in this._heroes)
            {
                await hero.RunLoggedAsync(() => this.GiveRewardAsync(hero)).ConfigureAwait(false);
            }

            var battleRef = (this._data?.WarStart ?? now).ToUniversalTime().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            foreach (var participant in contractors.Concat(this._heroes).Distinct())
            {
                if (participant.SelectedCharacter is not { } character)
                {
                    continue;
                }

                await participant.RunLoggedAsync(async () =>
                {
                    await ExtraEventPrizesPlugIn.TryAwardAsync(
                        participant,
                        ExtraEventPrizeKind.Crywolf,
                        $"extraprize:Crywolf:{battleRef}:{character.Id:N}").ConfigureAwait(false);
                }).ConfigureAwait(false);
            }
        }
    }

    private async ValueTask CleanUpAsync(DateTime now)
    {
        this.SetState(CrywolfState.EndCycle, now, this._settings.EndCycleDuration);
        foreach (var monster in this._map!.GetObjects().OfType<AttackableNpcBase>().Where(x => x.Event == this).ToList())
        {
            monster.Dispose();
            await this._map.RemoveAsync(monster).ConfigureAwait(false);
        }

        this._fortress = this.Occupation;
        await this.RefreshFortressAsync().ConfigureAwait(false);
        this._altars = [];
    }

    private async ValueTask GiveRewardAsync(Player player)
    {
        if (this._gameContext.Configuration.Items.FirstOrDefault(x => x.Group == this._settings.RewardItemGroup && x.Number == this._settings.RewardItemNumber) is not { } kind)
        {
            return;
        }

        var item = new TemporaryItem { Definition = kind, Durability = 1 };
        await player.RunPersistenceExclusiveAsync(async () =>
        {
            var isHereAndAlive = player.IsAlive && player.CurrentMap == this._map;
            if (isHereAndAlive && player.Inventory is { } inventory && inventory.CheckInvSpace(item) is not null)
            {
                var created = player.CreateStoredItem(item);
                if (await inventory.AddItemAsync(created).ConfigureAwait(false))
                {
                    player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(created));
                    ItemExpirySender.QueueItemExpiry(player, created);
                    return;
                }

                await player.PersistenceContext.DeleteAsync(created).ConfigureAwait(false);
            }

            var result = await this._gameContext.MiniGameRules.KeepRewardAsync(player, item, MiniGameType.Undefined, MiniGameRewards.DaysInCase).ConfigureAwait(false);
            if (result == RewardCaseResult.Uncertain)
            {
                // It may already be stored. Never drop a duplicate on the ground.
                this._logger.LogError("It's not certain whether the reward box of the player {Player} has the Crywolf item {Item}.", player, item);
                return;
            }

            if (result == RewardCaseResult.Added)
            {
                player.ShowMessage(() => player.GetText(
                    "Your Crywolf reward has been sent to your reward box.",
                    "Phần thưởng Crywolf của bạn đã được chuyển vào hộp phần thưởng."));
                return;
            }

            if (player.SelectedCharacter is { } character)
            {
                MiniGameRefundStore.ForContext(this._gameContext).RecordEntry(
                    GuidV7.NewGuid(),
                    character.Id,
                    player.Account?.LoginName ?? string.Empty,
                    MiniGameType.Undefined,
                    0,
                    0,
                    item,
                    null,
                    false,
                    1,
                    false,
                    this._gameContext.Clock.UtcNow,
                    readyForRefund: true,
                    isReward: true);
                player.ShowMessage(() => player.GetText(
                    "Your Crywolf reward is waiting because it could not be delivered right now.",
                    "Phần thưởng Crywolf của bạn đang được giữ lại do chưa thể trao ngay."));
            }
            else
            {
                this._logger.LogWarning("Could not store Crywolf reward {Item} for {Player}.", item, player);
            }
        }).ConfigureAwait(false);
    }

    private void UpdateAltars(DateTime now)
    {
        var count = this.ContractedAltarCount;
        foreach (var altar in this._altars)
        {
            var player = altar.Contractor;
            switch (altar.Update(now))
            {
                case CrywolfContractChange.Validated:
                    player!.ShowMessage(() => Format(PlayerMessage.CrywolfContractValid, altar.Number));
                    this.TellMap(() => Format(PlayerMessage.CrywolfContractValidToOthers, player.Name, altar.Number), player);
                    break;
                case CrywolfContractChange.AttemptFailed or CrywolfContractChange.Lost:
                    this.TellMap(() => Format(PlayerMessage.CrywolfContractCancelled, altar.Number));
                    break;
                default:
                    // Nothing has happened.
                    break;
            }
        }

        var newCount = this.ContractedAltarCount;
        if (newCount > 0 != this._hasBarrier)
        {
            this._hasBarrier = newCount > 0;
            this.TellMap(() => this._hasBarrier ? PlayerMessage.CrywolfBarrierCreated : PlayerMessage.CrywolfBarrierDisappeared);
        }

        if (newCount != count)
        {
            this.TellMap(() => Format(PlayerMessage.CrywolfBarrierStatus, newCount, this.ShieldPercentage));
        }
    }

    private CrywolfContractResult? CheckPlayer(Player player)
        => player is not { IsAlive: true, SelectedCharacter.CharacterClass: { } kind, Attributes: { } values } || !this._settings.ContractCharacterClassNumbers.Contains(kind.Number) ? CrywolfContractResult.WrongClass
            : values[Stats.Level] < this._settings.MinimumContractLevel ? CrywolfContractResult.LevelTooLow
            : player.Inventory?.GetItem(EquipmentSlots.PetSlot)?.Definition is { Group: MountGroup, Number: var number } && MountNumbers.Contains(number) ? CrywolfContractResult.Mounted
            : null;

    private void TellResult(Player player, CrywolfContractResult result, int altar) => player.ShowMessage(() => result switch
    {
        CrywolfContractResult.Success => Format(PlayerMessage.CrywolfContractAttemptInfo, (int)this._settings.ContractDelay.TotalSeconds),
        CrywolfContractResult.WrongClass or CrywolfContractResult.LevelTooLow => Format(PlayerMessage.CrywolfContractRequirement, this._settings.MinimumContractLevel),
        CrywolfContractResult.Mounted => PlayerMessage.CrywolfContractMounted,
        CrywolfContractResult.WrongPosition => Format(PlayerMessage.CrywolfContractWrongPosition, altar),
        CrywolfContractResult.NotAvailable => Format(PlayerMessage.CrywolfAltarNotAvailable, altar),
        CrywolfContractResult.Cooldown => Format(PlayerMessage.CrywolfAltarCooldown, altar),
        _ => PlayerMessage.CrywolfNotActive,
    });

    private int AddScore(Player player, int score) => this._scores[player] = this._scores.GetValueOrDefault(player) + score;

    private GameMap? FindMap() => this._map ?? this._gameContext.Maps.FirstOrDefault(x => x.Definition.Number == this._settings.MapNumber);

    /// <summary>Changes the terrain and the monsters, if the fortress has to look different now, or if the map is new.</summary>
    private async ValueTask RefreshFortressAsync()
    {
        var state = this._fortress;
        if (this.FindMap() is not { } map || this._loadedFortress == (map, state))
        {
            return;
        }

        this._loadedFortress = (map, state);
        var terrain = map.Definition.TerrainVariants.FirstOrDefault(x => x.Number == (short)state)?.TerrainData;
        if (terrain is null)
        {
            this._logger.LogWarning("The map {Map} has no terrain for the state {State}, so it has the usual one.", map.Definition.Number, state);
        }

        map.Terrain.LoadTerrainData(terrain ?? map.Definition.TerrainData);
        await this._population.RefreshAsync(map).ConfigureAwait(false);
    }

    private ValueTask ShowEffectsAsync()
    {
        var effects = new Dictionary<NonPlayerCharacter, CrywolfEffect>();
        var isRunning = this.IsEventRunning;
        if ((isRunning || this._fortress != CrywolfOccupationState.Peace) && this.FindMap() is { } map)
        {
            foreach (var npc in map.GetObjects().OfType<NonPlayerCharacter>())
            {
                if (this._population.IsHidden(npc))
                {
                    effects.Add(npc, CrywolfEffect.NpcHidden);
                }
                else if (isRunning && this._altars.ElementAtOrDefault(this._settings.AltarNumbers.IndexOf(npc.Definition.Number)) is { } altar)
                {
                    effects.Add(npc, altar.Effect);
                }
                else
                {
                    // It has no effect.
                }
            }
        }

        return this._effects.UpdateAsync(effects);
    }

    private void SetState(CrywolfState state, DateTime now, TimeSpan duration)
    {
        (this._state, this._stateStart, this._nextState) = (state, now, now + duration);
        this.ShowState();
    }

    private void ShowState()
    {
        var (occupation, state) = (this.Occupation, this._state);
        this.ShowToMap<ICrywolfEventViewPlugIn>(x => x.ShowStateAsync(occupation, state));
    }

    private byte[] GetAltarStates() => [.. this._altars.Select(x => x.ClientState)];

    private void ShowAltars()
    {
        var (shield, altars) = (this.ShieldPercentage, this.GetAltarStates());
        var shown = $"{shield} {Convert.ToHexString(altars)}";
        if (shown != this._shownAltars)
        {
            this._shownAltars = shown;
            this.ShowToMap<ICrywolfEventViewPlugIn>(x => x.ShowStatueAndAltarsAsync(shield, altars));
        }
    }

    private void ShowProgress()
    {
        this.ShowAltars();
        var time = this.RemainingTime;
        if ((int)time.TotalMinutes != this._shownMinutes)
        {
            this._shownMinutes = (int)time.TotalMinutes;
            this.ShowToMap<ICrywolfEventViewPlugIn>(x => x.ShowRemainingTimeAsync(time));
        }

        var health = this._balgass is { } balgass ? (int)(100.0 * balgass.CurrentHealth / Math.Max(1, balgass.Attributes[Stats.MaximumHealth])) : 0;
        var leaders = (Health: health, Count: this._map!.GetObjects().OfType<AttackableNpcBase>().Count(x => x.IsAlive && x.Event == this && x.Definition.Number == this._settings.DarkElfNumber));
        if (leaders != this._shownLeaders)
        {
            this._shownLeaders = leaders;
            this.ShowToMap<ICrywolfEventViewPlugIn>(x => x.ShowBossMonsterInfoAsync(leaders.Health, leaders.Count));
        }
    }

    private List<Player> GetPlayers() => this._map is { } map ? [.. map.GetObjects().OfType<Player>()] : [];

    private void ShowToMap<T>(Func<T, ValueTask> action)
        where T : class, IViewPlugIn
        => this.GetPlayers().ForEach(x => x.Show(action));

    private void TellMap(Func<string> make, Player? except = null) => this.GetPlayers().Where(x => x != except).ShowMessage(make, Interfaces.MessageType.BlueNormal);

    /// <remarks>Players of the arena can't come, so they aren't told.</remarks>
    private async ValueTask TellEverybodyAsync(Func<string> make)
    {
        if (this._gameContext.Realm != RealmKind.Arena)
        {
            (await this._gameContext.GetPlayersAsync().ConfigureAwait(false)).ShowMessage(make);
        }
    }
}

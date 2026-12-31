// <copyright file="RaklionContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Raklion;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ExtraEventPrizes;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>What goes on in the hatchery: the players destroy the eggs, fight against Selupan, and then the hatchery is closed for a long time.</summary>
/// <remarks>
/// Unconfirmed: the state of Selupan changes to dead before its helpers go, and to none with a lost fight or the next event; without a player
/// who killed it the name in the text stays empty; the first area counts if Selupan has several ones; a changed number of the hatchery
/// counts after a restart; the first tile of a gate decides whether it lies in the safe zone. Missing: the texts in the language of each player.
/// </remarks>
public sealed class RaklionContext : IEventStateProvider, IDeathObserver, ISelupanEvent
{
    private readonly SemaphoreSlim _turn = new(1);
    private readonly Lock _fighterLock = new();
    private readonly HashSet<Player> _fighters = [];
    private readonly GameContext _gameContext;
    private readonly GameMap _hatchery;
    private volatile RaklionEventDefinition _settings;
    private volatile RaklionState _state;
    private volatile SelupanState _selupanState;
    private volatile Monster? _selupan;
    private volatile string? _winner;
    private DateTime _nextState;
    private DateTime _removal;
    private DateTime? _closedUntil;
    private bool _hasBegun;
    private bool _hasNotified;
    private bool _isMissingLogged;
    private string _battleKey = Guid.NewGuid().ToString("N");

    /// <summary>Initializes a new instance of the <see cref="RaklionContext"/> class.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="settings">The settings.</param>
    /// <param name="hatchery">The hatchery.</param>
    /// <param name="closedUntil">Until when the hatchery is still closed after a fight before the server started; <c>null</c> for a normal start.</param>
    public RaklionContext(GameContext gameContext, RaklionEventDefinition settings, GameMap hatchery, DateTime? closedUntil = null)
    {
        (this._gameContext, this._settings, this._hatchery) = (gameContext, settings, hatchery);
        hatchery.DeathObserver = this;
        if (closedUntil is { } end && end > gameContext.Clock.UtcNow)
        {
            (this._state, this._nextState, this._closedUntil) = (RaklionState.Notify4, end, end);
        }
    }

    /// <summary>Gets how far the event is.</summary>
    public RaklionState State => this._state;

    /// <summary>Gets how far the fight is.</summary>
    public SelupanState SelupanState => this._selupanState;

    /// <summary>Gets a value indicating whether players can come to the hatchery.</summary>
    public bool CanEnterHatchery => this._state < RaklionState.CloseGate;

    /// <summary>Gets the time until the next state; 0 if it doesn't depend on the time.</summary>
    public TimeSpan RemainingTime => this.IsWaiting && this._nextState - this._gameContext.Clock.UtcNow is { Ticks: > 0 } time ? time : TimeSpan.Zero;

    /// <inheritdoc />
    public bool IsEventRunning => this._hasBegun && this._state < RaklionState.AllUserDie;

    /// <inheritdoc />
    bool ISelupanEvent.IsHelperMissing => this.GetMissingHelpers().Any(x => x.Count > 0);

    private bool IsWaiting => this._state is RaklionState.Standby or RaklionState.StartBattle or RaklionState.Notify4;

    /// <summary>Makes the text for a duration.</summary>
    /// <param name="time">The duration.</param>
    /// <returns>Hours and minutes, rounded up; only minutes for less than an hour.</returns>
    public static string GetText(TimeSpan time)
    {
        var minutes = GetMinutes(time);
        return minutes >= 60
            ? Format(PlayerMessage.RaklionDurationHoursMinutes, minutes / 60, minutes % 60)
            : Format(PlayerMessage.RaklionDurationMinutes, minutes);
    }

    /// <summary>Tells a player why it can't enter.</summary>
    /// <param name="player">The player.</param>
    /// <param name="remaining">The time until the hatchery opens again, if it's known.</param>
    public static void ShowRefusal(Player player, TimeSpan? remaining)
    {
        player.ShowMessage(() => PlayerMessage.RaklionHatcheryIsClosed);
        if (remaining is { } time)
        {
            player.ShowMessage(() => Format(PlayerMessage.RaklionHatcheryOpensIn, GetText(time)));
        }
    }

    /// <summary>Stores until when the hatchery is closed. If that fails, the event goes on, and only the next start doesn't know the time.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="settings">The settings. They get the time in each case.</param>
    /// <param name="closedUntil">The time; <c>null</c> if it's open.</param>
    /// <returns>The task.</returns>
    public static async ValueTask SaveClosedTimeAsync(IGameContext gameContext, RaklionEventDefinition settings, DateTime? closedUntil)
    {
        settings.HatcheryClosedUntilUtc = closedUntil;
        Exception? error = null;
        try
        {
            var text = closedUntil is { } time ? LenientUtcTimeConverter.ToText(time) : null;
            if (await StoredPlugInSettings.SaveValueAsync(gameContext, typeof(RaklionPlugIn), settings, nameof(settings.HatcheryClosedUntilUtc), text).ConfigureAwait(false))
            {
                return;
            }
        }
#pragma warning disable CA1031 // The event must go on.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            error = ex;
        }

        gameContext.LoggerFactory.CreateLogger<RaklionContext>().LogWarning(error, "It couldn't be stored until when the hatchery of Raklion is closed. The next start doesn't know it.");
    }

    /// <inheritdoc />
    public bool IsSpawnWaveActive(byte waveNumber)
        => waveNumber == this._settings.SpiderEggWaveNumber ? this._hasBegun && this._state is RaklionState.Idle or RaklionState.Notify1
            : (waveNumber == this._settings.SelupanWaveNumber || waveNumber == this._settings.SummonWaveNumber) && this._state is >= RaklionState.Ready and <= RaklionState.CloseGate;

    /// <summary>Lets the event go on, and brings out who isn't allowed to be there. It's called each second.</summary>
    /// <param name="settings">The settings from now on.</param>
    /// <param name="isForced">Whether the current waiting time ends.</param>
    /// <returns>The task.</returns>
    public async ValueTask UpdateAsync(RaklionEventDefinition settings, bool isForced = false)
    {
        await this.TakeTurnAsync(async () =>
        {
            this._settings = settings;
            var now = this._gameContext.Clock.UtcNow;
            if (isForced && this.IsWaiting)
            {
                this._nextState = now;
            }

            await this.GoOnAsync(now).ConfigureAwait(false);
            if (!this.CanEnterHatchery)
            {
                await this.BringOutAsync(now).ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
    }

    /// <summary>Tells a player why it can't enter.</summary>
    /// <param name="player">The player.</param>
    public void ShowRefusal(Player player) => ShowRefusal(player, this._state == RaklionState.Notify4 ? this.RemainingTime : null);

    /// <summary>Shows a player who has come to one of the two maps how far the event is.</summary>
    /// <param name="player">The player.</param>
    /// <param name="map">The map.</param>
    public void OnArrived(Player player, GameMap map)
    {
        var (state, selupanState) = (this._state, this._selupanState);
        player.Show<IRaklionEventViewPlugIn>(x => x.ShowCurrentStateAsync(state));
        if (selupanState != SelupanState.None)
        {
            player.Show<IRaklionEventViewPlugIn>(x => x.ShowSelupanStateAsync(selupanState));
        }

        if (map != this._hatchery)
        {
            return;
        }

        lock (this._fighterLock)
        {
            if (this.CanEnterHatchery)
            {
                this._fighters.Add(player);
                return;
            }
        }

        this.ShowRefusal(player);
    }

    /// <summary>A player who has left the hatchery isn't a fighter anymore.</summary>
    /// <param name="player">The player.</param>
    /// <param name="map">The map.</param>
    public void OnLeft(Player player, GameMap map)
    {
        if (map == this._hatchery)
        {
            lock (this._fighterLock)
            {
                this._fighters.Remove(player);
            }
        }
    }

    /// <inheritdoc />
    async ValueTask IDeathObserver.OnDeathAsync(IAttackable killed, DeathInformation death)
    {
        if (killed == this._selupan)
        {
            this._winner = (death.Killer as Player ?? death.Killer.Owner as Player)?.Name ?? string.Empty;
        }

        await this.TakeTurnAsync(() => this.GoOnAsync(this._gameContext.Clock.UtcNow)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    ValueTask ISelupanEvent.SummonAsync() => this.TakeTurnAsync(async () =>
    {
        if (this._state is not (RaklionState.StartBattle or RaklionState.CloseGate) || this._selupan is not { IsAlive: true })
        {
            return;
        }

        foreach (var (area, count) in this.GetMissingHelpers())
        {
            for (var i = 0; i < count; i++)
            {
                await this._gameContext.MapInitializer.InitializeMonsterAsync(this._hatchery, area, this, null, _ => { }).ConfigureAwait(false);
            }
        }
    });

    /// <inheritdoc />
    ValueTask ISelupanEvent.ShowPatternAsync(int pattern) => this.TakeTurnAsync(
        () => this._selupan is { IsAlive: true } ? this.SetSelupanStateAsync(SelupanPattern.ToState(pattern)) : default);

    private static int GetMinutes(TimeSpan time) => (int)Math.Ceiling(time.TotalMinutes);

    private static string Format(string text, params object?[] values) => string.Format(CultureInfo.InvariantCulture, text, values);

    private async ValueTask TakeTurnAsync(Func<ValueTask> action)
    {
        await this._turn.WaitAsync().ConfigureAwait(false);
        try
        {
            await action().ConfigureAwait(false);
        }
        finally
        {
            this._turn.Release();
        }
    }

    private async ValueTask GoOnAsync(DateTime now)
    {
        (RaklionState State, bool HasBegun) before;
        do
        {
            before = (this._state, this._hasBegun);
            await this.UpdateStateAsync(now).ConfigureAwait(false);
        }
        while (before != (this._state, this._hasBegun) && this._state != RaklionState.End);

        await this.StoreClosedTimeAsync(now).ConfigureAwait(false);
    }

    /// <summary>Stores until when the hatchery is closed, or that it's open again.</summary>
    /// <remarks>
    /// Several game servers have the same settings, but each one has its own event. So the latest end stays, and nobody takes out
    /// the one of another server before it's over.
    /// </remarks>
    private async ValueTask StoreClosedTimeAsync(DateTime now)
    {
        var (settings, before) = (this._settings, this._closedUntil);
        var stored = settings.HatcheryClosedUntilUtc;
        this._closedUntil = this._state == RaklionState.Notify4 ? this._nextState : null;
        if (this._closedUntil is { } end ? stored >= end : stored is null || (stored > now && stored != before))
        {
            return;
        }

        await SaveClosedTimeAsync(this._gameContext, settings, this._closedUntil).ConfigureAwait(false);
    }

    private async ValueTask UpdateStateAsync(DateTime now)
    {
        switch (this._state)
        {
            case RaklionState.Idle when !this._hasBegun:
            case RaklionState.End:
                await this.BeginAsync().ConfigureAwait(false);
                break;
            case RaklionState.Idle when this.CountEggs() == 0:
                this._nextState = now + this._settings.SelupanAppearanceDelay;
                await this.SetStateAsync(RaklionState.Standby).ConfigureAwait(false);
                break;
            case RaklionState.Idle when !this._hasNotified && this.CountEggs() <= this._settings.SpiderEggNotifyCount:
                this._hasNotified = true;
                await this.SetStateAsync(RaklionState.Notify1).ConfigureAwait(false);
                await this.SetStateAsync(RaklionState.Idle).ConfigureAwait(false);
                break;
            case RaklionState.Standby when now >= this._nextState:
                await this.StartFightAsync(now).ConfigureAwait(false);
                break;
            case RaklionState.StartBattle or RaklionState.CloseGate when this._winner is not null:
                await this.EndFightAsync(now, true).ConfigureAwait(false);
                break;
            case RaklionState.StartBattle when now >= this._nextState:
                await this.CloseAsync().ConfigureAwait(false);
                break;
            case RaklionState.CloseGate when !this.HasFighters():
                await this.SetStateAsync(RaklionState.AllUserDie).ConfigureAwait(false);
                await this.EndFightAsync(now, false).ConfigureAwait(false);
                break;
            case RaklionState.Notify4 when now >= this._nextState:
                await this.SetStateAsync(RaklionState.End).ConfigureAwait(false);
                break;
            default:
                // It goes on as before.
                break;
        }
    }

    private async ValueTask BeginAsync()
    {
        await this.RemoveMonstersAsync().ConfigureAwait(false);
        if (this.GetSelupanArea() is null)
        {
            if (!this._isMissingLogged)
            {
                this._isMissingLogged = true;
                this._gameContext.LoggerFactory.CreateLogger<RaklionContext>().LogError("The event in the hatchery of Raklion can't take place, because Selupan has no spawn area there.");
            }

            this._hasBegun = false;
            this._state = RaklionState.Idle;
            return;
        }

        this._isMissingLogged = false;
        this._hasBegun = true;
        this._hasNotified = false;
        this._winner = null;
        if (this._selupanState != SelupanState.None)
        {
            await this.SetSelupanStateAsync(SelupanState.None).ConfigureAwait(false);
        }

        await this._gameContext.MapInitializer.InitializeNpcsOnWaveStartAsync(this._hatchery, this, this._settings.SpiderEggWaveNumber).ConfigureAwait(false);
        await this.SetStateAsync(RaklionState.Idle).ConfigureAwait(false);
        await this.TellAsync(() => PlayerMessage.RaklionHatcheryOpened).ConfigureAwait(false);
    }

    private async ValueTask StartFightAsync(DateTime now)
    {
        var settings = this._settings;
        this._winner = null;
        this._battleKey = Guid.NewGuid().ToString("N");
        this._nextState = now + settings.HatcheryCloseDelay;
        await this.SetStateAsync(RaklionState.Notify2).ConfigureAwait(false);
        await this.TellAsync(() => Format(PlayerMessage.RaklionSelupanAppeared, GetMinutes(settings.HatcheryCloseDelay))).ConfigureAwait(false);
        await this.SetStateAsync(RaklionState.Ready).ConfigureAwait(false);
        if (this.GetSelupanArea() is { } area)
        {
            await this._gameContext.MapInitializer.InitializeMonsterAsync(
                this._hatchery,
                area,
                this,
                x => new SelupanIntelligence(x, settings, this._gameContext.Clock, this._gameContext.Configuration.Skills, this),
                x => this._selupan = x).ConfigureAwait(false);
        }

        await this.SetSelupanStateAsync(SelupanState.Standby).ConfigureAwait(false);
        await this.SetStateAsync(RaklionState.StartBattle).ConfigureAwait(false);
        if (this._selupan is null or { IsAlive: false, LastDeath: null })
        {
            // It couldn't come, so the fight is won. If somebody has already killed it, the name is or will be there.
            this._gameContext.LoggerFactory.CreateLogger<RaklionContext>().LogError("Selupan couldn't appear in the hatchery of Raklion, so the fight ends as won.");
            this._winner = string.Empty;
        }
    }

    private async ValueTask CloseAsync()
    {
        await this.SetStateAsync(RaklionState.Notify3).ConfigureAwait(false);
        await this.TellAsync(() => PlayerMessage.RaklionHatcheryClosed).ConfigureAwait(false);
        lock (this._fighterLock)
        {
            // Some can have been there before the event.
            this._fighters.UnionWith(this._hatchery.GetObjects().OfType<Player>());
            this._state = RaklionState.CloseGate;
        }

        await this.SetStateAsync(RaklionState.CloseGate).ConfigureAwait(false);
    }

    private async ValueTask EndFightAsync(DateTime now, bool isWon)
    {
        List<Player>? winners = null;
        string? battleKey = null;
        if (isWon)
        {
            battleKey = this._battleKey;
            lock (this._fighterLock)
            {
                winners = [.. this._fighters];
            }
        }

        this._nextState = now + this._settings.HatcheryOpenDelay;
        this._removal = now + this._settings.PlayerRemovalDelay;
        await this.SetSelupanStateAsync(isWon ? SelupanState.Dead : SelupanState.None).ConfigureAwait(false);

        // The dead ones go by themselves, after their drops.
        await this.RemoveMonstersAsync().ConfigureAwait(false);
        await this.ShowAsync<IRaklionEventViewPlugIn>(x => x.ShowBattleResultAsync(isWon)).ConfigureAwait(false);
        await this.SetStateAsync(RaklionState.Notify4).ConfigureAwait(false);
        var winner = this._winner;
        await this.TellAsync(GetResult).ConfigureAwait(false);
        await this.TellAsync(GetResult, MessageType.BlueNormal).ConfigureAwait(false);
        if (winners is not null)
        {
            foreach (var player in winners)
            {
                if (player.SelectedCharacter is not { } character)
                {
                    continue;
                }

                await ExtraEventPrizesPlugIn.TryAwardAsync(
                    player,
                    ExtraEventPrizeKind.Raklion,
                    $"extraprize:Raklion:{battleKey}:{character.Id:N}").ConfigureAwait(false);
            }
        }

        this._selupan = null;

        string GetResult()
        {
            var time = GetText(this._settings.HatcheryOpenDelay);
            return isWon ? Format(PlayerMessage.RaklionSelupanDefeated, winner, time).TrimStart() : Format(PlayerMessage.RaklionBattleFailed, time);
        }
    }

    private async ValueTask BringOutAsync(DateTime now)
    {
        List<Player> strangers;
        lock (this._fighterLock)
        {
            if (this._state >= RaklionState.Notify4 && now >= this._removal)
            {
                this._fighters.Clear();
            }

            var includeDead = this._state >= RaklionState.Notify4 && now >= this._removal;
            strangers =
            [
                .. this._hatchery.GetObjects().OfType<Player>().Where(x =>
                    !this._fighters.Contains(x)
                    && (x.IsAlive
                        ? x.PlayerState.CurrentState == PlayerState.EnteredWorld
                        : includeDead && (x.PlayerState.CurrentState == PlayerState.EnteredWorld || x.PlayerState.CurrentState == PlayerState.Dead))),
            ];
        }

        if (strangers.Count == 0
            || this._gameContext.Configuration.Maps.FirstOrDefault(x => x.Number == this._settings.RaklionMapNumber) is not { } definition
            || await this._gameContext.GetMapAsync(definition).ConfigureAwait(false) is not { } raklion)
        {
            return;
        }

        var gates = definition.ExitGates.Where(x => x.IsSpawnGate).ToList();
        if ((gates.Find(x => raklion.Terrain.SafezoneMap[x.X1, x.Y1]) ?? gates.FirstOrDefault()) is not { } gate)
        {
            return;
        }

        foreach (var player in strangers)
        {
            await player.RunLoggedAsync(async () => await player.WarpToAsync(gate).ConfigureAwait(false)).ConfigureAwait(false);
        }
    }

    private bool HasFighters()
    {
        lock (this._fighterLock)
        {
            this._fighters.RemoveWhere(x => x.CurrentMap != this._hatchery);
            return this._fighters.Count > 0;
        }
    }

    private IEnumerable<AttackableNpcBase> GetMonsters() => this._hatchery.GetObjects().OfType<AttackableNpcBase>().Where(x => x.IsAlive && x.Event == this);

    private int CountEggs() => this.GetMonsters().Count(x => x.SpawnArea.WaveNumber == this._settings.SpiderEggWaveNumber);

    private IEnumerable<MonsterSpawnArea> GetAreas(byte wave)
        => this._hatchery.Definition.MonsterSpawns.Where(x => x.WaveNumber == wave && x.MonsterDefinition is not null && x.SpawnTrigger is SpawnTrigger.OnceAtWaveStart or SpawnTrigger.AutomaticDuringWave);

    private MonsterSpawnArea? GetSelupanArea() => this.GetAreas(this._settings.SelupanWaveNumber).FirstOrDefault();

    private List<(MonsterSpawnArea Area, int Count)> GetMissingHelpers()
    {
        var helpers = this.GetMonsters().ToLookup(x => x.SpawnArea);
        return [.. this.GetAreas(this._settings.SummonWaveNumber).Select(x => (x, x.Quantity - helpers[x].Count()))];
    }

    private async ValueTask RemoveMonstersAsync()
    {
        foreach (var monster in this.GetMonsters().ToList())
        {
            monster.Dispose();
            await this._hatchery.RemoveAsync(monster).ConfigureAwait(false);
        }
    }

    private ValueTask SetStateAsync(RaklionState state)
    {
        this._state = state;
        return this.ShowAsync<IRaklionEventViewPlugIn>(x => x.ShowStateChangeAsync(state));
    }

    private ValueTask SetSelupanStateAsync(SelupanState state)
    {
        this._selupanState = state;
        return this.ShowAsync<IRaklionEventViewPlugIn>(x => x.ShowSelupanStateAsync(state));
    }

    /// <summary>Shows a text to everybody on the server.</summary>
    private async ValueTask TellAsync(Func<string> make, MessageType type = MessageType.GoldenCenter)
        => (await this._gameContext.GetPlayersAsync().ConfigureAwait(false)).ShowMessage(make, type);

    /// <summary>Shows something to everybody on the two maps.</summary>
    private async ValueTask ShowAsync<T>(Func<T, ValueTask> action)
        where T : class, IViewPlugIn
    {
        foreach (var player in await this._gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (player.CurrentMap?.Definition.Number is { } number && (number == this._settings.HatcheryMapNumber || number == this._settings.RaklionMapNumber))
            {
                player.Show(action);
            }
        }
    }
}

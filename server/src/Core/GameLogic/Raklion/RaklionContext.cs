// <copyright file="RaklionContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Raklion;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;

/// <summary>What goes on in the hatchery: the players destroy the eggs, fight against Selupan, and then the hatchery is closed for a long time.</summary>
/// <remarks>
/// Unconfirmed: everybody on both maps hears of it; the monsters which Selupan called go with it; new ones only come when none of them is
/// left; without any eggs in the configuration nothing happens. The state <see cref="RaklionState.CloseGate"/> isn't used.
/// </remarks>
public sealed class RaklionContext : IEventStateProvider, IDeathObserver
{
    private readonly SemaphoreSlim _turn = new(1);
    private readonly GameContext _gameContext;
    private readonly RaklionEventDefinition _settings;
    private readonly GameMap _hatchery;
    private volatile RaklionState _state;
    private volatile SelupanState _selupanState;
    private volatile Monster? _selupan;
    private volatile string? _winner;
    private SelupanIntelligence? _newSelupan;
    private DateTime _nextState;
    private DateTime _removal;
    private bool _hasEggs;

    /// <summary>Initializes a new instance of the <see cref="RaklionContext"/> class.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="settings">The settings.</param>
    /// <param name="hatchery">The hatchery.</param>
    public RaklionContext(GameContext gameContext, RaklionEventDefinition settings, GameMap hatchery)
    {
        (this._gameContext, this._settings, this._hatchery) = (gameContext, settings, hatchery);
        hatchery.DeathObserver = this;
    }

    /// <summary>Gets how far the event is.</summary>
    public RaklionState State => this._state;

    /// <summary>Gets how far the fight is.</summary>
    public SelupanState SelupanState => this._selupanState;

    /// <summary>Gets a value indicating whether players can come to the hatchery.</summary>
    public bool CanEnterHatchery => this._state < RaklionState.StartBattle;

    /// <summary>Gets the time until the next state; 0 if it doesn't depend on the time.</summary>
    public TimeSpan RemainingTime
        => this._state is RaklionState.Standby or RaklionState.Ready or RaklionState.End && this._nextState - this._gameContext.Clock.UtcNow is { Ticks: > 0 } time ? time : TimeSpan.Zero;

    /// <inheritdoc />
    public bool IsEventRunning => this._state != RaklionState.End;

    /// <summary>Makes the text for a duration.</summary>
    /// <param name="time">The duration.</param>
    /// <returns>Hours and minutes, rounded up; only minutes for less than an hour.</returns>
    public static string GetText(TimeSpan time)
    {
        var minutes = (int)Math.Ceiling(time.TotalMinutes);
        return minutes >= 60
            ? string.Format(CultureInfo.InvariantCulture, PlayerMessage.RaklionDurationHoursMinutes, minutes / 60, minutes % 60)
            : string.Format(CultureInfo.InvariantCulture, PlayerMessage.RaklionDurationMinutes, minutes);
    }

    /// <inheritdoc />
    public bool IsSpawnWaveActive(byte waveNumber)
        => waveNumber == this._settings.EggWaveNumber ? this._state is RaklionState.Idle or RaklionState.Notify1
            : (waveNumber == this._settings.SelupanWaveNumber || waveNumber == this._settings.SummonWaveNumber) && this._state is RaklionState.Ready or RaklionState.StartBattle;

    /// <summary>Looks what has changed. It's called again and again.</summary>
    /// <returns>The task.</returns>
    public async ValueTask UpdateAsync()
    {
        await this._turn.WaitAsync().ConfigureAwait(false);
        try
        {
            RaklionState before;
            do
            {
                before = this._state;
                await this.UpdateStateAsync(this._gameContext.Clock.UtcNow).ConfigureAwait(false);
            }
            while (before != this._state);
        }
        finally
        {
            this._turn.Release();
        }

        // A player can reflect the hit, so Selupan could die by it. That needs a turn of its own.
        await (Interlocked.Exchange(ref this._newSelupan, null)?.UseAsync(SelupanSkill.Fall) ?? default).ConfigureAwait(false);
    }

    /// <summary>Tells a player why it can't enter.</summary>
    /// <param name="player">The player.</param>
    public void ShowRefusal(Player player)
        => player.ShowMessage(this._state == RaklionState.End
            ? string.Format(CultureInfo.InvariantCulture, PlayerMessage.RaklionHatcheryOpensIn, GetText(this.RemainingTime))
            : PlayerMessage.RaklionHatcheryIsClosed);

    /// <inheritdoc />
    async ValueTask IDeathObserver.OnDeathAsync(IAttackable killed, DeathInformation death)
    {
        if (killed == this._selupan)
        {
            this._winner = (death.Killer as Player ?? death.Killer.Owner as Player)?.Name ?? string.Empty;
        }

        await this.UpdateAsync().ConfigureAwait(false);
    }

    private async ValueTask UpdateStateAsync(DateTime now)
    {
        switch (this._state)
        {
            case RaklionState.Idle when !this._hasEggs:
                // The first eggs come with the map.
                this._hasEggs = true;
                await this.SpawnAsync(this._settings.EggWaveNumber).ConfigureAwait(false);
                this._hasEggs = this.CountEggs() > 0;
                break;
            case RaklionState.Idle when this.CountEggs() <= this._settings.SpiderEggNotifyCount:
                await this.SetStateAsync(RaklionState.Notify1).ConfigureAwait(false);
                break;
            case RaklionState.Notify1 when this.CountEggs() == 0:
                this._nextState = now + this._settings.SelupanAppearanceDelay;
                await this.SetStateAsync(RaklionState.Standby).ConfigureAwait(false);
                await this.SetSelupanStateAsync(SelupanState.Standby).ConfigureAwait(false);
                break;
            case RaklionState.Standby when now >= this._nextState:
                await this.StartFightAsync(now).ConfigureAwait(false);
                break;
            case RaklionState.Ready or RaklionState.StartBattle when this._winner is not null:
                await this.EndFightAsync(now, true).ConfigureAwait(false);
                break;
            case RaklionState.Ready when now >= this._nextState:
                await this.SetStateAsync(RaklionState.StartBattle).ConfigureAwait(false);
                await this.TellAsync(PlayerMessage.RaklionHatcheryClosed).ConfigureAwait(false);
                break;
            case RaklionState.StartBattle when !this._hatchery.GetObjects().OfType<Player>().Any(x => x.IsAlive):
                await this.SetStateAsync(RaklionState.AllUserDie).ConfigureAwait(false);
                await this.SetStateAsync(RaklionState.Notify4).ConfigureAwait(false);
                await this.EndFightAsync(now, false).ConfigureAwait(false);
                break;
            case RaklionState.End:
                await this.WaitAsync(now).ConfigureAwait(false);
                break;
            default:
                // It goes on as before.
                break;
        }
    }

    private int CountEggs() => this._hatchery.GetObjects().OfType<AttackableNpcBase>().Count(x => x.IsAlive && x.SpawnArea.WaveNumber == this._settings.EggWaveNumber);

    private async ValueTask StartFightAsync(DateTime now)
    {
        this._winner = null;
        this._nextState = now + this._settings.HatcheryCloseDelay;
        await this.SetStateAsync(RaklionState.Notify2).ConfigureAwait(false);
        await this.SetStateAsync(RaklionState.Ready).ConfigureAwait(false);
        foreach (var area in this.GetAreas(this._settings.SelupanWaveNumber))
        {
            await this._gameContext.MapInitializer.InitializeMonsterAsync(
                this._hatchery,
                area,
                this,
                x => this._newSelupan = new SelupanIntelligence(x, this._settings, this._gameContext.Clock, pattern => this.SetSelupanStateAsync(SelupanPattern.ToState(pattern)), this.SummonAsync),
                x => this._selupan = x).ConfigureAwait(false);
        }

        await this.TellAsync(string.Format(CultureInfo.InvariantCulture, PlayerMessage.RaklionSelupanAppeared, (int)Math.Ceiling(this._settings.HatcheryCloseDelay.TotalMinutes))).ConfigureAwait(false);
    }

    private async ValueTask EndFightAsync(DateTime now, bool isWon)
    {
        this._nextState = now + this._settings.HatcheryOpenDelay;
        this._removal = now + this._settings.PlayerRemovalDelay;
        if (isWon)
        {
            await this.SetStateAsync(RaklionState.Notify3).ConfigureAwait(false);
        }

        await this.SetSelupanStateAsync(isWon ? SelupanState.Dead : SelupanState.None).ConfigureAwait(false);
        await this.ShowAsync<IRaklionEventViewPlugIn>(x => x.ShowBattleResultAsync(isWon)).ConfigureAwait(false);
        await this.SetStateAsync(RaklionState.End).ConfigureAwait(false);
        var time = GetText(this._settings.HatcheryOpenDelay);
        await this.TellAsync(isWon
            ? string.Format(CultureInfo.InvariantCulture, PlayerMessage.RaklionSelupanDefeated, this._winner, time)
            : string.Format(CultureInfo.InvariantCulture, PlayerMessage.RaklionBattleFailed, time)).ConfigureAwait(false);

        // The dead Selupan stays until its drops are there.
        foreach (var monster in this.GetMonsters(this._settings.SummonWaveNumber).Concat(isWon ? [] : this.GetMonsters(this._settings.SelupanWaveNumber)).ToList())
        {
            monster.Dispose();
            await this._hatchery.RemoveAsync(monster).ConfigureAwait(false);
        }

        this._selupan = null;
    }

    private async ValueTask WaitAsync(DateTime now)
    {
        if (now >= this._nextState)
        {
            this._hasEggs = false;
            await this.SetSelupanStateAsync(SelupanState.None).ConfigureAwait(false);
            await this.SetStateAsync(RaklionState.Idle).ConfigureAwait(false);
            await this.TellAsync(PlayerMessage.RaklionHatcheryOpened).ConfigureAwait(false);
            return;
        }

        var raklion = this._gameContext.Configuration.Maps.FirstOrDefault(x => x.Number == this._settings.RaklionMapNumber);
        if (now < this._removal || (raklion?.ExitGates.FirstOrDefault(x => x.IsSpawnGate) ?? raklion?.ExitGates.FirstOrDefault()) is not { } gate)
        {
            return;
        }

        foreach (var player in this._hatchery.GetObjects().OfType<Player>().ToList())
        {
            await player.RunLoggedAsync(async () => await player.WarpToAsync(gate).ConfigureAwait(false)).ConfigureAwait(false);
        }
    }

    private async ValueTask SummonAsync()
    {
        if (this._state is RaklionState.Ready or RaklionState.StartBattle && !this.GetMonsters(this._settings.SummonWaveNumber).Any(x => x.IsAlive))
        {
            await this.SpawnAsync(this._settings.SummonWaveNumber).ConfigureAwait(false);
        }
    }

    private IEnumerable<AttackableNpcBase> GetMonsters(byte wave) => this._hatchery.GetObjects().OfType<AttackableNpcBase>().Where(x => x.SpawnArea.WaveNumber == wave);

    private List<MonsterSpawnArea> GetAreas(byte wave)
        => [.. this._hatchery.Definition.MonsterSpawns.Where(x => x.WaveNumber == wave && x.SpawnTrigger is SpawnTrigger.OnceAtWaveStart or SpawnTrigger.AutomaticDuringWave)];

    private ValueTask SpawnAsync(byte wave) => this._gameContext.MapInitializer.InitializeNpcsOnWaveStartAsync(this._hatchery, this, wave);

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

    private async ValueTask TellAsync(string message)
    {
        foreach (var player in await this.GetListenersAsync().ConfigureAwait(false))
        {
            player.ShowMessage(message);
        }
    }

    private async ValueTask ShowAsync<T>(Func<T, ValueTask> action)
        where T : class, IViewPlugIn
    {
        foreach (var player in await this.GetListenersAsync().ConfigureAwait(false))
        {
            player.Show(action);
        }
    }

    private async ValueTask<IReadOnlyList<Player>> GetListenersAsync()
        => [.. (await this._gameContext.GetPlayersAsync().ConfigureAwait(false)).Where(x => x.CurrentMap?.Definition.Number is { } number && (number == this._settings.HatcheryMapNumber || number == this._settings.RaklionMapNumber))];
}

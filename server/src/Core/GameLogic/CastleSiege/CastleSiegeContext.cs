// <copyright file="CastleSiegeContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>The castle siege of a running game: its week, the guilds which take part, and the castle with its owner.</summary>
/// <remarks>
/// Unconfirmed: which server stores what belongs to a new state, here the one with the number 0;
/// all servers know the data, and read them again every ten seconds.
/// Whoever has the turn of a player can take the one of the siege, but not the other way around.
/// </remarks>
public sealed partial class CastleSiegeContext : IEventStateProvider
{
    private const byte StoringServer = 0;
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(10);

    // The servers of one process change the same data, so they take turns.
    private static readonly ConditionalWeakTable<IPersistenceContextProvider, SharedState> SharedStates = [];
    private readonly SharedState _shared;
    private readonly IGameContext _gameContext;
    private readonly CastleSiegeStorage _storage;
    private CastleSiegeData? _data;
    private DateTime _scheduledStart;
    private DateTime _nextRefresh;
    private long _openTribute;

    /// <summary>Initializes a new instance of the <see cref="CastleSiegeContext"/> class.</summary>
    /// <param name="gameContext">The running game.</param>
    public CastleSiegeContext(IGameContext gameContext)
    {
        this._gameContext = gameContext;
        this._storage = new(gameContext);
        this.Battle = new(this, gameContext);
        this._shared = SharedStates.GetValue(gameContext.PersistenceContextProvider, _ => new());
    }

    /// <summary>Gets the battle.</summary>
    public CastleSiegeBattle Battle { get; }

    /// <summary>Gets the settings.</summary>
    public CastleSiegeConfiguration? Configuration => this._gameContext.Configuration.CastleSiegeConfiguration;

    /// <summary>Gets a value indicating whether the state is known.</summary>
    public bool IsReady { get; private set; }

    /// <summary>Gets the state.</summary>
    public CastleSiegeState State => this.Period.State;

    /// <summary>Gets the present state with its times.</summary>
    public CastleSiegePeriod Period { get; private set; }

    /// <summary>Gets the guild which owns the castle.</summary>
    public Guid? OwnerGuildId => this._data is { IsOccupied: true } data ? data.OwnerGuildId : null;

    /// <summary>Gets the guilds which take part.</summary>
    public IReadOnlyList<CastleSiegeGuild> Guilds => [.. (this._data?.Guilds ?? []).OrderBy(x => x.Side).ThenByDescending(x => x.IsAllianceMaster)];

    /// <inheritdoc />
    public bool IsEventRunning => this.State == CastleSiegeState.Start;

    /// <summary>Gets a value indicating whether this server stores the siege.</summary>
    internal bool IsStoring => this._gameContext is not IGameServerContext { Id: not StoringServer };

    private DateTime LocalNow => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(this._gameContext.Clock.UtcNow, DateTimeKind.Utc), this.TimeZone);

    private TimeZoneInfo TimeZone => (this._gameContext as GameContext)?.ServerTimeZone ?? TimeZoneInfo.Local;

    /// <inheritdoc />
    public bool IsSpawnWaveActive(byte waveNumber) => false;

    /// <summary>Goes on with the timetable. It's called every second.</summary>
    /// <returns>The task.</returns>
    public async ValueTask UpdateAsync()
    {
        CastleSiegeState? previous = null;
        await this.TakeTurnAsync(async () =>
        {
            var now = this._gameContext.Clock.UtcNow;
            if (this.Configuration is not { } settings || CastleSiegePeriod.Find(settings.StateSchedule, this.LocalNow) is not { } period)
            {
                return;
            }

            await this.StoreTributeAsync().ConfigureAwait(false);
            if (!this.IsReady || now >= this._nextRefresh)
            {
                this._data = await this._storage.LoadAsync().ConfigureAwait(false);
                this._nextRefresh = now + RefreshInterval;
            }

            if (!this.IsReady || period.Start != this._scheduledStart)
            {
                previous = this.IsReady ? this.State : null;
                await this.EnterStateAsync(period).ConfigureAwait(false);
                this._scheduledStart = period.Start;
                this.IsReady = true;
            }
        }).ConfigureAwait(false);
        await this.AfterChangeAsync(previous).ConfigureAwait(false);
    }

    /// <summary>Changes the state without the timetable. The new one stays until the timetable has another one.</summary>
    /// <param name="state">The new state.</param>
    /// <returns>The task.</returns>
    public async ValueTask ChangeStateAsync(CastleSiegeState state)
    {
        var previous = this.State;
        await this.TakeTurnAsync(() => this.EnterStateAsync(new(state, this.LocalNow, this.Period.End))).ConfigureAwait(false);
        await this.AfterChangeAsync(previous).ConfigureAwait(false);
    }

    /// <summary>Gives the castle to the alliance which has captured it.</summary>
    /// <param name="capturingSide">Its side.</param>
    /// <returns><c>false</c> if nobody attacks on this side.</returns>
    public async ValueTask<bool> ChangeOwnerAsync(CastleSiegeJoinSide capturingSide)
    {
        var result = false;
        await this.ChangeDataAsync(data =>
        {
            result = CastleSiegeRules.TryChangeOwner(data, capturingSide);
            if (result)
            {
                Interlocked.Exchange(ref this._openTribute, 0);
            }
        }).ConfigureAwait(false);
        return result;
    }

    /// <summary>Gets the side of a player.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The side.</returns>
    public async ValueTask<CastleSiegeJoinSide> GetSideAsync(Player player)
        => await CastleSiegeMember.FindAsync(player).ConfigureAwait(false) is { } member ? this.GetSide(member) : CastleSiegeJoinSide.None;

    /// <summary>Gets what a player sees about the state of the siege.</summary>
    /// <returns>The status.</returns>
    public async ValueTask<CastleSiegeStatus> GetStatusAsync()
    {
        var (now, period, name, master) = (this.LocalNow, this.Period, string.Empty, string.Empty);
        if (this.OwnerGuildId is { } owner && this._gameContext is IGameServerContext { GuildServer: { } guilds })
        {
            name = this.Guilds.FirstOrDefault(x => x.GuildId == owner)?.GuildName ?? await guilds.GetPersistentGuildNameAsync(owner).ConfigureAwait(false) ?? string.Empty;
            if (await guilds.GetGuildIdAsync(owner).ConfigureAwait(false) is not 0 and var id)
            {
                master = (await guilds.GetGuildListAsync(id).ConfigureAwait(false))?.FirstOrDefault(x => x.PlayerPosition == GuildPosition.GuildMaster)?.PlayerName ?? string.Empty;
            }
        }

        var battle = period.State == CastleSiegeState.Start
            ? period.Start
            : CastleSiegePeriod.FindNextStart(this.Configuration!.StateSchedule, CastleSiegeState.Start, now) ?? period.End;
        return new(period.State, period.Start, period.End, battle, name, master, period.End > now ? period.End - now : TimeSpan.Zero);
    }

    /// <summary>Shows the logo of the guild which owns the castle. It's empty if there is none.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public async ValueTask ShowOwnerLogoAsync(Player player)
    {
        var logo = this.OwnerGuildId is { } owner
            && this._gameContext is IGameServerContext { GuildServer: { } guilds }
            && await guilds.GetGuildIdAsync(owner).ConfigureAwait(false) is not 0 and var id
                ? (await guilds.GetGuildAsync(id).ConfigureAwait(false))?.Logo ?? []
                : [];
        player.Show<ICastleSiegeOwnerLogoPlugIn>(x => x.ShowOwnerLogoAsync(logo));
    }

    /// <summary>Sends a command of the leader of an alliance to its side on the battlefield.</summary>
    /// <param name="player">The leader.</param>
    /// <param name="team">The team, as the client says.</param>
    /// <param name="x">The column.</param>
    /// <param name="y">The row.</param>
    /// <param name="command">The command.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: only during the battle, and only to those of the same side who are on its map.</remarks>
    public async ValueTask SendCommandAsync(Player player, byte team, byte x, byte y, CastleSiegeCommandType command)
    {
        if (!this.IsEventRunning || await CastleSiegeMember.FindAsync(player).ConfigureAwait(false) is not { IsAllianceMaster: true } member)
        {
            return;
        }

        var side = this.GetSide(member);
        if (side == CastleSiegeJoinSide.None)
        {
            return;
        }

        foreach (var other in (await this._gameContext.GetPlayersAsync().ConfigureAwait(false)).Where(p => IsOn(p, this.Configuration?.CastleSiegeMapDefinition)))
        {
            if (await this.GetSideAsync(other).ConfigureAwait(false) == side)
            {
                other.Show<ICastleSiegeCommandPlugIn>(p => p.ShowGuildCommandAsync(team, x, y, command));
            }
        }
    }

    /// <summary>Gets the side of a member of a guild.</summary>
    /// <param name="member">The member.</param>
    /// <returns>The side.</returns>
    internal CastleSiegeJoinSide GetSide(CastleSiegeMember member) => this._data?.Guilds.FirstOrDefault(x => x.GuildId == member.GuildId)?.Side ?? CastleSiegeJoinSide.None;

    private static bool IsOn(Player player, GameMapDefinition? map) => map is not null && player.CurrentMap?.Definition.Number == map.Number;

    /// <summary>Does what belongs to a new state.</summary>
    /// <remarks>
    /// If the server didn't run on the day of the choice, it's made up for later. Unconfirmed: that, and that the guilds are forgotten
    /// together with their registrations.
    /// </remarks>
    private async ValueTask EnterStateAsync(CastleSiegePeriod period)
    {
        if (this.IsStoring)
        {
            switch (period.State)
            {
                case CastleSiegeState.Notify:
                case CastleSiegeState.Ready or CastleSiegeState.Start when this._data?.Guilds.Count is null or 0:
                    var registrations = await this._storage.LoadRegistrationsAsync().ConfigureAwait(false);
                    var selector = new CastleSiegeAttackerChoice(this._gameContext);
                    this._data = await this._storage.ChangeAsync((storage, data) => selector.SelectAsync(registrations, this.Configuration!.MaxAttackingGuilds, storage, data)).ConfigureAwait(false);
                    break;
                case CastleSiegeState.EndCycle or CastleSiegeState.Idle1:
                    await this._storage.ChangeRegistrationsAsync(async (storage, all) =>
                    {
                        foreach (var registration in all)
                        {
                            await storage.DeleteAsync(registration).ConfigureAwait(false);
                        }

                        return true;
                    }).ConfigureAwait(false);
                    this._data = await this._storage.ChangeAsync(CastleSiegeAttackerChoice.ClearAsync).ConfigureAwait(false);
                    break;
                default:
                    // Nothing is stored.
                    break;
            }
        }
        else
        {
            this._nextRefresh = default;
        }

        this.Period = period;
    }

    private async ValueTask AfterChangeAsync(CastleSiegeState? previous)
    {
        if (previous is not { } previousState)
        {
            return;
        }

        if (this.State == CastleSiegeState.Ready)
        {
            foreach (var player in (await this._gameContext.GetPlayersAsync().ConfigureAwait(false)).Where(x => IsOn(x, this.Configuration?.LandOfTrialsMapDefinition)))
            {
                if (await this.GetSideAsync(player).ConfigureAwait(false) != CastleSiegeJoinSide.Defense)
                {
                    await player.WarpToSafezoneAsync().ConfigureAwait(false);
                }
            }
        }

        if (this._gameContext.PlugInManager.GetPlugInPoint<ICastleSiegeStateChangedPlugIn>() is { } plugIn)
        {
            await plugIn.CastleSiegeStateChangedAsync(this._gameContext, this, previousState).ConfigureAwait(false);
        }
    }

    private ValueTask ChangeDataAsync(Action<CastleSiegeData> change) => this.TakeTurnAsync(async () =>
        this._data = await this._storage.ChangeAsync((_, data) =>
        {
            change(data);
            return default;
        }).ConfigureAwait(false));

    private async ValueTask TakeTurnAsync(Func<ValueTask> work)
    {
        await this._shared.Turn.WaitAsync().ConfigureAwait(false);
        try
        {
            await work().ConfigureAwait(false);
        }
        finally
        {
            this._shared.Turn.Release();
        }
    }

    /// <summary>What the servers of one process have in common.</summary>
    private sealed class SharedState
    {
        public SemaphoreSlim Turn { get; } = new(1);

        /// <summary>Gets or sets what was taken out of the treasury, and on which day.</summary>
        public (DateTime Day, long Amount) Withdrawn { get; set; }
    }
}

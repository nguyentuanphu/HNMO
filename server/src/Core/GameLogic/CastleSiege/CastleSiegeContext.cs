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
/// One server of the process decides and stores: the lowest number among those which have the map of the castle. The others follow it, and read
/// the data again every ten seconds. Unconfirmed: the servers don't start at the same moment, so the choice stays open for half a minute.
/// Whoever has the turn of a player can take the one of the siege, but not the other way around.
/// </remarks>
public sealed partial class CastleSiegeContext : IEventStateProvider
{
    private const int TeamCount = 7;
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ChoiceTime = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CommandInterval = TimeSpan.FromSeconds(1);

    // After a longer break the server begins like a new one.
    private static readonly TimeSpan LongestBreak = TimeSpan.FromDays(7);

    // The servers of one process change the same data, so they take turns.
    private static readonly ConditionalWeakTable<IPersistenceContextProvider, SharedState> SharedStates = [];
    private static Func<IPersistenceContextProvider, ICastleSiegeLeaderLease?> _leaderLeaseFactory = CreateDefaultLeaderLease;
    private readonly SharedState _shared;
    private readonly IGameContext _gameContext;
    private readonly CastleSiegeStorage _storage;
    private readonly ConditionalWeakTable<Player, StrongBox<DateTime>> _lastCommands = [];
    private CastleSiegeData? _data;
    private string _timetable = string.Empty;
    private bool _isShifted;
    private DateTime _nextRefresh;
    private DateTime _nextTributeStore;
    private long _openTribute;

    /// <summary>Initializes a new instance of the <see cref="CastleSiegeContext"/> class.</summary>
    /// <param name="gameContext">The running game.</param>
    public CastleSiegeContext(IGameContext gameContext)
    {
        this._gameContext = gameContext;
        this._storage = new(gameContext);
        this.Battle = new(this, gameContext);
        this._shared = SharedStates.GetValue(gameContext.PersistenceContextProvider, provider => new(_leaderLeaseFactory(provider)));
        if (gameContext is IGameServerContext server)
        {
            var castle = this.Configuration?.CastleSiegeMapDefinition;
            var hasCastle = castle is not null && server.ServerConfiguration.Maps.Any(x => x.Number == castle.Number && x.Discriminator == castle.Discriminator);
            this._shared.Register(server.Id, hasCastle, gameContext.Clock.UtcNow);
        }

        this._shared.EnsureProcessLease();
    }

    /// <summary>Gets or sets the factory creating cross-process leader leases per persistence provider.</summary>
    public static Func<IPersistenceContextProvider, ICastleSiegeLeaderLease?> LeaderLeaseFactory
    {
        get => _leaderLeaseFactory;
        set => _leaderLeaseFactory = value ?? CreateDefaultLeaderLease;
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
    public IReadOnlyList<CastleSiegeGuild> Guilds => [.. (this._data?.Guilds ?? []).OrderBy(x => x.Side).ThenByDescending(x => x.IsAllianceMaster).ThenBy(x => x.GuildName, StringComparer.Ordinal)];

    /// <inheritdoc />
    public bool IsEventRunning => this.State == CastleSiegeState.Start;

    /// <summary>Gets a value indicating whether this server decides about the siege and stores it.</summary>
    public bool IsDeciding => this._shared.HasProcessLease && (this._gameContext is not IGameServerContext server || this._shared.IsDeciding(server.Id));

    /// <summary>Gets the battle of the server which decides. Only there is something on the map.</summary>
    private CastleSiegeBattle LeadingBattle => this.IsDeciding ? this.Battle : this._shared.LeadingBattle ?? this.Battle;

    private DateTime LocalNow => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(this._gameContext.Clock.UtcNow, DateTimeKind.Utc), this.TimeZone);

    private TimeZoneInfo TimeZone => (this._gameContext as GameContext)?.ServerTimeZone ?? TimeZoneInfo.Local;

    /// <inheritdoc />
    public bool IsSpawnWaveActive(byte waveNumber) => false;

    /// <summary>Goes on with the timetable, and with the battle. It's called every second.</summary>
    /// <returns>The task.</returns>
    public async ValueTask UpdateAsync()
    {
        if (this._shared.EnsureProcessLease())
        {
            this._nextRefresh = default;
        }

        await this.TakeTurnAsync(this.RefreshAsync).ConfigureAwait(false);
        for (var (isUpToDate, hasChanged) = (false, true); this.IsReady && hasChanged; isUpToDate = true)
        {
            var previous = this.State;
            await this.TakeTurnAsync(async () => hasChanged = await this.TryGoOnAsync().ConfigureAwait(false)).ConfigureAwait(false);
            if (hasChanged || !isUpToDate)
            {
                await this.Battle.UpdateAsync().ConfigureAwait(false);
            }

            if (!hasChanged)
            {
                break;
            }

            await this.AnnounceStateAsync().ConfigureAwait(false);
            if (this.IsDeciding && this._gameContext.PlugInManager.GetPlugInPoint<ICastleSiegeStateChangedPlugIn>() is { } plugIn)
            {
                await plugIn.CastleSiegeStateChangedAsync(this._gameContext, this, previous).ConfigureAwait(false);
            }
        }

        if (this.IsReady)
        {
            await this.AnnounceAsync().ConfigureAwait(false);
        }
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
        }).ConfigureAwait(false);
        if (result)
        {
            Interlocked.Exchange(ref this._openTribute, 0);
            await this.ShowTaxRatesAsync().ConfigureAwait(false);
        }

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

        return new(period.State, period.Start, period.End, this.GetBattleStart(now), name, master, period.End > now ? period.End - now : TimeSpan.Zero);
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

    /// <summary>Sends a command of the leader of an alliance to its side on the battlefield. A refused one isn't answered.</summary>
    /// <param name="player">The leader.</param>
    /// <param name="team">The team.</param>
    /// <param name="x">The column.</param>
    /// <param name="y">The row.</param>
    /// <param name="command">The command.</param>
    /// <returns>The task.</returns>
    public async ValueTask SendCommandAsync(Player player, byte team, byte x, byte y, CastleSiegeCommandType command)
    {
        // Refused ones count, too.
        var last = this._lastCommands.GetValue(player, _ => new(DateTime.MinValue));
        var now = this._gameContext.Clock.UtcNow;
        lock (last)
        {
            if (now - last.Value < CommandInterval)
            {
                return;
            }

            last.Value = now;
        }

        if (!this.IsEventRunning
            || team >= TeamCount
            || !Enum.IsDefined(command)
            || !IsOn(player, this.Configuration?.CastleSiegeMapDefinition)
            || await CastleSiegeMember.FindAsync(player).ConfigureAwait(false) is not { IsAllianceMaster: true } member
            || (this.GetSide(member) is var side && side == CastleSiegeJoinSide.None))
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

    /// <summary>Releases this process's cross-process leader lease so another process can take over.</summary>
    public void ReleaseProcessLease() => this._shared.ReleaseProcessLease();

    /// <summary>Gets the side of a member of a guild.</summary>
    /// <param name="member">The member.</param>
    /// <returns>The side.</returns>
    internal CastleSiegeJoinSide GetSide(CastleSiegeMember member) => this._data?.Guilds.FirstOrDefault(x => x.GuildId == member.GuildId)?.Side ?? CastleSiegeJoinSide.None;

    private static ICastleSiegeLeaderLease? CreateDefaultLeaderLease(IPersistenceContextProvider provider)
        => provider is IDatabaseIdentityProvider { DatabaseKey: { Length: > 0 } key } ? new CastleSiegeLeaderLease(key) : null;

    private static bool IsOn(Player player, GameMapDefinition? map) => map is not null && player.CurrentMap?.Definition.Number == map.Number;

    private DateTime GetBattleStart(DateTime now) => this.State switch
    {
        CastleSiegeState.Start => this.Period.Start,
        CastleSiegeState.Ready => this.Period.End,
        _ => CastleSiegePeriod.FindNextStart(this.Configuration!.StateSchedule, CastleSiegeState.Start, now) ?? this.Period.End,
    };

    /// <summary>Reads and stores the data now and then, and begins with the present state.</summary>
    private async ValueTask RefreshAsync()
    {
        if (this.Configuration is not { } settings || !CastleSiegePeriod.IsPossible(settings.StateSchedule))
        {
            return;
        }

        var now = this._gameContext.Clock.UtcNow;
        if (now >= this._nextTributeStore)
        {
            await this.StoreTributeAsync().ConfigureAwait(false);
        }

        if (!this.IsReady || now >= this._nextRefresh)
        {
            await this.LoadAsync().ConfigureAwait(false);
        }

        if (!this.IsReady)
        {
            await this.BeginAsync().ConfigureAwait(false);
        }
    }

    private async ValueTask LoadAsync()
    {
        this._data = await this._storage.LoadAsync().ConfigureAwait(false);
        this._nextRefresh = this._gameContext.Clock.UtcNow + RefreshInterval;
    }

    /// <summary>Begins with the state of the timetable. Guilds which are still chosen before the choice are those of a week whose end was missed.</summary>
    private async ValueTask BeginAsync()
    {
        this.Period = this.FindLeadingPeriod() ?? CastleSiegePeriod.FindUsual(this.Configuration!.StateSchedule.ToList(), this.LocalNow);
        (this._isShifted, this._timetable) = (false, this.DescribeTimetable());
        if (this.IsDeciding)
        {
            if (this.State >= CastleSiegeState.Notify)
            {
                await this.ChooseMissingAsync().ConfigureAwait(false);
            }
            else if (this._data?.Guilds.Count > 0)
            {
                await this.ForgetGuildsAsync().ConfigureAwait(false);
            }

            await this.CreateMissingStructuresAsync().ConfigureAwait(false);
            this.TellState();
        }

        this.IsReady = true;
    }

    /// <summary>Goes to the next state, if it's time for it.</summary>
    /// <returns><c>false</c> if the present state stays.</returns>
    private async ValueTask<bool> TryGoOnAsync()
    {
        if (this.Configuration is not { } settings || !CastleSiegePeriod.IsPossible(settings.StateSchedule))
        {
            return false;
        }

        var (now, before, timetable) = (this.LocalNow, this.Period, this.DescribeTimetable());
        var schedule = settings.StateSchedule.ToList();
        if (!this.IsDeciding && this.FindLeadingPeriod() is { } leading)
        {
            this.Period = leading;
        }
        else if (this.IsDeciding && this._shared.TakeForcedState() is { } forced && (forced != CastleSiegeState.Start || !this.IsEventRunning))
        {
            (this.Period, this._isShifted) = (CastleSiegePeriod.Shift(schedule, forced, now), true);
        }
        else if (timetable != this._timetable && !this._isShifted)
        {
            this.Period = CastleSiegePeriod.FindUsual(schedule, now);
        }
        else if (now >= before.End)
        {
            if (now - before.End > LongestBreak)
            {
                await this.BeginAsync().ConfigureAwait(false);
                return this.Period != before;
            }

            this.Period = before.GetNext(schedule, this._isShifted);
            this._isShifted &= before.State != CastleSiegeState.EndCycle;
        }

        this._timetable = timetable;
        if (!this.IsDeciding)
        {
            var hasChanged = this.Period != before;
            this._nextRefresh = hasChanged ? default : this._nextRefresh;
            return hasChanged;
        }

        if (this.Period != before)
        {
            await this.EnterStateAsync().ConfigureAwait(false);
        }

        this.TellState();
        return this.Period != before;
    }

    private string DescribeTimetable() => string.Join(' ', this.Configuration!.StateSchedule.Select(x => $"{x.State} {x.DayOfWeek} {x.Hour}:{x.Minute}"));

    /// <summary>Does what belongs to a new state.</summary>
    private async ValueTask EnterStateAsync()
    {
        switch (this.State)
        {
            case CastleSiegeState.RegisterGuild:
                await this.LoadAsync().ConfigureAwait(false);
                break;
            case CastleSiegeState.Notify:
                await this.ChooseAsync().ConfigureAwait(false);
                break;
            case CastleSiegeState.Ready or CastleSiegeState.Start:
                await this.ChooseMissingAsync().ConfigureAwait(false);
                break;
            case CastleSiegeState.EndCycle:
                await this.ForgetGuildsAsync().ConfigureAwait(false);
                break;
            default:
                // Nothing is stored.
                break;
        }
    }

    private ValueTask ChooseMissingAsync() => this._data?.Guilds.Count > 0 ? default : this.ChooseAsync();

    private async ValueTask ChooseAsync()
    {
        var registrations = await this._storage.LoadRegistrationsAsync().ConfigureAwait(false);
        var selector = new CastleSiegeAttackerChoice(this._gameContext);
        this._data = await this._storage.ChangeAsync((storage, data) => selector.SelectAsync(registrations, this.Configuration!.MaxAttackingGuilds, storage, data)).ConfigureAwait(false);
    }

    /// <summary>Removes the registrations and the chosen guilds.</summary>
    private async ValueTask ForgetGuildsAsync()
    {
        await this._storage.ChangeRegistrationsAsync(async (storage, all) =>
        {
            foreach (var registration in all)
            {
                await storage.DeleteAsync(registration).ConfigureAwait(false);
            }

            return true;
        }).ConfigureAwait(false);
        this._data = await this._storage.ChangeAsync(CastleSiegeAttackerChoice.ClearAsync).ConfigureAwait(false);
    }

    /// <summary>Tells the other servers of this process the state.</summary>
    private void TellState() => (this._shared.Leading, this._shared.LeadingBattle) = (new(this.Period, this._gameContext.Clock.UtcNow), this.Battle);

    /// <summary>Finds the state of the server which decides. Without it, or if it runs somewhere else, there is only the timetable.</summary>
    private CastleSiegePeriod? FindLeadingPeriod()
        => !this.IsDeciding && this._shared.Leading is { } leading && (this._gameContext.Clock.UtcNow - leading.Seen).Duration() <= RefreshInterval ? leading.Period : null;

    private ValueTask ChangeDataAsync(Action<CastleSiegeData> change) => this.TakeTurnAsync(() => this.StoreChangeAsync((_, data) =>
    {
        change(data);
        return default;
    }));

    /// <remarks>Only the one who has the turn may call it.</remarks>
    private async ValueTask StoreChangeAsync(Func<IContext, CastleSiegeData, ValueTask> change)
    {
        await this.StoreTributeAsync().ConfigureAwait(false);
        this._data = await this._storage.ChangeAsync(change).ConfigureAwait(false);
    }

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
        private readonly Lock _lock = new();
        private readonly ICastleSiegeLeaderLease? _lease;
        private bool _hasProcessLease;
        private int _forcedState = -1;
        private DateTime _firstRegistration;
        private (bool HasCastle, byte Id)? _deciding;

        public SharedState(ICastleSiegeLeaderLease? lease)
        {
            this._lease = lease;
            this._hasProcessLease = lease is null;
            if (this._lease is not null)
            {
                this._lease.LeaseLost += this.OnLeaseLost;
            }
        }

        public SemaphoreSlim Turn { get; } = new(1);

        /// <summary>Gets a value indicating whether this process holds the cross-process leader lease.</summary>
        public bool HasProcessLease
        {
            get
            {
                lock (this._lock)
                {
                    if (this._hasProcessLease && this._lease is not null && !this._lease.IsHeld)
                    {
                        this._hasProcessLease = false;
                    }

                    return this._hasProcessLease;
                }
            }
        }

        /// <summary>Gets or sets the state of the server which decides, and when it was told.</summary>
        public Lead? Leading { get; set; }

        /// <summary>Gets or sets the battle of the server which decides.</summary>
        public CastleSiegeBattle? LeadingBattle { get; set; }

        /// <summary>Attempts to acquire or verify the cross-process leader lease.</summary>
        /// <returns><c>true</c> if ownership transitioned from unheld to held.</returns>
        public bool EnsureProcessLease()
        {
            lock (this._lock)
            {
                if (this._lease is null)
                {
                    return false;
                }

                var wasHeld = this._hasProcessLease && this._lease.IsHeld;
                if (this._lease.TryAcquire())
                {
                    this._hasProcessLease = true;
                    return !wasHeld;
                }

                this._hasProcessLease = false;
                return false;
            }
        }

        /// <summary>Releases the cross-process leader lease so another process can take over.</summary>
        public void ReleaseProcessLease()
        {
            lock (this._lock)
            {
                if (this._lease is null)
                {
                    return;
                }

                this._lease.Release();
                this._hasProcessLease = false;
            }
        }

        /// <summary>Adds a server which runs. In the time of the start the best one is chosen, and later nobody else anymore.</summary>
        /// <param name="id">The number of the server.</param>
        /// <param name="hasCastle">Whether it has the map of the castle.</param>
        /// <param name="now">The time.</param>
        public void Register(byte id, bool hasCastle, DateTime now)
        {
            lock (this._lock)
            {
                if (this._deciding is null)
                {
                    this._firstRegistration = now;
                }

                if (this._deciding is not { } deciding
                    || (now - this._firstRegistration <= ChoiceTime && (hasCastle != deciding.HasCastle ? hasCastle : id < deciding.Id)))
                {
                    this._deciding = (hasCastle, id);
                }
            }
        }

        public bool IsDeciding(byte id)
        {
            lock (this._lock)
            {
                return this._deciding?.Id == id;
            }
        }

        public void Force(CastleSiegeState state) => Interlocked.Exchange(ref this._forcedState, (int)state);

        public CastleSiegeState? TakeForcedState() => Interlocked.Exchange(ref this._forcedState, -1) is var state && state >= 0 ? (CastleSiegeState)state : null;

        private void OnLeaseLost()
        {
            lock (this._lock)
            {
                this._hasProcessLease = false;
            }
        }
    }

    private sealed record Lead(CastleSiegePeriod Period, DateTime Seen);
}

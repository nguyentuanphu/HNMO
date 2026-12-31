// <copyright file="HostedMiniGame.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;

/// <summary>A mini game which runs by itself: it opens, waits for players, is played, ends, and brings everybody back.</summary>
public class HostedMiniGame : MiniGameContext, IDeathObserver
{
    private static readonly TimeSpan ShortestTime = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan OneMinute = TimeSpan.FromMinutes(1);

    private readonly GameContext _gameContext;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _gameEnd = new();
    private readonly TaskCompletionSource _isFinished = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _isStopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _isOver = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _changeLock = new();
    private readonly List<MiniGameTerrainChange> _shownChanges = [];
    private readonly Guid _refundInstanceId = Guid.NewGuid();
    private int _waitingRefunded;
    private TaskCompletionSource? _skip;
    private MiniGameProgress? _progress;
    private DateTime _startedAt;
    private MiniGameSpawnWaveRunner? _waves;
    private int _isDisposed;

    /// <summary>Initializes a new instance of the <see cref="HostedMiniGame"/> class.</summary>
    /// <param name="definition">What it is.</param>
    /// <param name="gameContext">The running game.</param>
    public HostedMiniGame(MiniGameDefinition definition, GameContext gameContext)
        : base(definition, gameContext.MapInitializer.CreateMap(definition.Entrance?.Map ?? throw new ArgumentException("The mini game has no entrance.", nameof(definition))))
    {
        this._gameContext = gameContext;
        this._logger = gameContext.LoggerFactory.CreateLogger(this.GetType());
        this.EnterEndsAtUtc = gameContext.Clock.UtcNow + this.EnterTime;
        this.Map.DeathObserver = this;
        this.Map.ObjectAdded += this.OnObjectAddedAsync;
    }

    /// <summary>Gets the time at which the entrance closes.</summary>
    public DateTime EnterEndsAtUtc { get; }

    /// <summary>Gets who has won, if somebody has.</summary>
    public virtual Player? Winner => null;

    /// <summary>Gets the change which comes next, if the game runs and there is one.</summary>
    public MiniGameChangeEvent? NextChange => this._progress?.Next;

    /// <summary>Gets the number of kills which are still necessary for the next change.</summary>
    public int MissingKills => this._progress?.MissingKills ?? 0;

    /// <summary>Gets the number of kills which the next change needs as a whole.</summary>
    public int NecessaryKills => this._progress?.NecessaryKills ?? 0;

    /// <summary>Gets the time which is left.</summary>
    public TimeSpan RemainingTime
    {
        get
        {
            var left = this.Definition.GameDuration + this.PreparationDuration - (this._gameContext.Clock.UtcNow - this._startedAt);
            return left < TimeSpan.Zero ? TimeSpan.Zero : left > this.Definition.GameDuration ? this.Definition.GameDuration : left;
        }
    }

    /// <summary>Gets the unique identifier used for waiting-room refund tracking.</summary>
    internal Guid RefundInstanceId => this._refundInstanceId;

    /// <summary>Gets the running game.</summary>
    protected internal GameContext GameContext => this._gameContext;

    /// <summary>Gets the time since the beginning.</summary>
    protected TimeSpan ElapsedTime => this._gameContext.Clock.UtcNow - this._startedAt;

    /// <summary>Gets the shortest time during which players can enter.</summary>
    protected virtual TimeSpan MinimumEnterDuration => ShortestTime;

    /// <summary>Gets the time between the closing of the entrance and the beginning.</summary>
    protected virtual TimeSpan CountdownDuration => ShortestTime;

    /// <summary>Gets a time after the beginning which isn't a part of the duration of the game.</summary>
    protected virtual TimeSpan PreparationDuration => TimeSpan.Zero;

    /// <summary>Gets the lowest number of players with which the game begins.</summary>
    protected virtual int MinimumPlayerCount => this.Definition.MinimumPlayerCount > 0
        ? this.Definition.MinimumPlayerCount
        : (this.Definition.Type is MiniGameType.ChaosCastle or MiniGameType.IllusionTemple ? 2 : 1);

    /// <summary>Gets a value indicating whether the game ends when nobody is there at the beginning.</summary>
    protected virtual bool NeedsPlayersAtStart => true;

    /// <summary>Gets the number of players at the beginning.</summary>
    protected int StartPlayerCount { get; private set; }

    /// <summary>Gets a token which is cancelled when the game ends.</summary>
    protected CancellationToken GameEndedToken => this._gameEnd.Token;

    /// <summary>Gets the time during which players can enter before the beginning.</summary>
    protected virtual TimeSpan EnterTime => this.Definition.EnterDuration > this.MinimumEnterDuration ? this.Definition.EnterDuration : this.MinimumEnterDuration;

    /// <inheritdoc />
    public override bool IsSpawnWaveActive(byte waveNumber) => this.IsEventRunning && this._waves?.IsActive(waveNumber) is true;

    /// <summary>Ends the waiting before the game, if it's just going on.</summary>
    /// <remarks>Unconfirmed: it also ends the short waiting after the entrance has closed. Later nothing can be skipped.</remarks>
    /// <returns><c>false</c> if there is nothing to skip.</returns>
    public bool SkipCurrentWait() => Volatile.Read(ref this._skip)?.TrySetResult() is true;

    /// <summary>Ends the game early, for example because somebody has won.</summary>
    public void FinishEvent() => this._isFinished.TrySetResult();

    /// <inheritdoc />
    async ValueTask IDeathObserver.OnDeathAsync(IAttackable killed, DeathInformation death)
    {
        if (this.IsEventRunning)
        {
            await this.RunLoggedAsync(() => this.OnKilledAsync(killed, death)).ConfigureAwait(false);
            await this.CountAsync(killed).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this._isDisposed, 1) != 0)
        {
            return;
        }

        var wasWaiting = this.State is MiniGameState.Open or MiniGameState.Closed;
        this.State = MiniGameState.Disposed;
        await this._gameEnd.CancelAsync().ConfigureAwait(false);
        if (wasWaiting)
        {
            await this.RefundWaitingAsync().ConfigureAwait(false);
        }

        foreach (var player in this.Players.Union(this.Map.GetObjects().OfType<Player>()).ToList())
        {
            await this.RunLoggedAsync(() => this.SendAwayAsync(player)).ConfigureAwait(false);
        }

        this.Map.ObjectAdded -= this.OnObjectAddedAsync;
        this.Map.DeathObserver = null;
        this.Map.Clear();
        await base.DisposeAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    internal override ValueTask OnLeftAsync(Player player, Point position) => this.TakeQuestItemsAsync(player, position);

    /// <summary>Records the entry fee and ticket consumed for <paramref name="player"/> so they can be refunded if the waiting room is cancelled or stopped.</summary>
    /// <param name="player">The player.</param>
    /// <param name="fee">The Zen entry fee paid.</param>
    /// <param name="ticketCopy">A copy of the consumed ticket, if any.</param>
    /// <param name="originalTicketItemId">The original item identifier when a multi-use ticket was decremented.</param>
    /// <param name="ticketWasMultiUse"><c>true</c> if one use was decremented from an existing multi-use ticket.</param>
    /// <param name="ticketUses">The exact number of uses consumed.</param>
    /// <param name="isBound">Whether the consumed ticket was bound.</param>
    internal void RecordEntry(
        Player player,
        int fee,
        TemporaryItem? ticketCopy,
        Guid? originalTicketItemId,
        bool ticketWasMultiUse,
        int ticketUses,
        bool isBound)
    {
        if (player.SelectedCharacter is not { } character)
        {
            return;
        }

        MiniGameRefundStore.ForContext(this._gameContext).RecordEntry(
            this._refundInstanceId,
            character.Id,
            player.Account?.LoginName ?? string.Empty,
            this.Definition.Type,
            this.Definition.GameLevel,
            fee,
            ticketCopy,
            originalTicketItemId,
            ticketWasMultiUse,
            ticketUses,
            isBound,
            this._gameContext.Clock.UtcNow);
    }

    /// <summary>Records the entry ticket consumed for <paramref name="player"/> so it can be refunded if the game gives up.</summary>
    /// <param name="player">The player.</param>
    /// <param name="ticketCopy">A single-piece copy of the consumed ticket.</param>
    /// <param name="isBound">Whether the consumed ticket was bound.</param>
    internal void RecordEntryTicket(Player player, TemporaryItem ticketCopy, bool isBound)
        => this.RecordEntry(player, this.Definition.EntranceFee, ticketCopy, originalTicketItemId: null, ticketWasMultiUse: false, ticketUses: Math.Max(1, (int)Math.Round(ticketCopy.Durability)), isBound);

    /// <summary>Begins. The game doesn't belong to what its first player is just doing.</summary>
    internal void Start() => _ = BackgroundWork.StartAsync(this.RunAsync);

    /// <summary>Ends the game at once, whatever it does.</summary>
    /// <returns>A task which ends when it's over.</returns>
    internal Task StopAsync()
    {
        if (this.State is MiniGameState.Open or MiniGameState.Closed)
        {
            MiniGameRefundStore.ForContext(this._gameContext).MarkGameCancelled(this._refundInstanceId);
        }

        this._isStopped.TrySetResult();
#pragma warning disable VSTHRD003 // The game doesn't need any thread.
        return this._isOver.Task;
#pragma warning restore VSTHRD003
    }

    /// <summary>Is called when the game has just been made and opens.</summary>
    /// <returns>The task.</returns>
    protected virtual ValueTask OnOpenedAsync() => default;

    /// <summary>Is called when the game begins, before the monsters come.</summary>
    /// <param name="players">Who is there.</param>
    /// <returns>The task.</returns>
    protected virtual ValueTask OnGameStartAsync(IReadOnlyCollection<Player> players) => default;

    /// <summary>Lets the monsters come which are there from the beginning.</summary>
    /// <returns>The task.</returns>
    protected virtual ValueTask SpawnAtStartAsync() => this._gameContext.MapInitializer.InitializeNpcsOnEventStartAsync(this.Map, this);

    /// <summary>Does something later, unless the game has ended until then. An error is logged.</summary>
    /// <param name="delay">The time until then.</param>
    /// <param name="action">What it does.</param>
    protected void RunLater(TimeSpan delay, Func<ValueTask> action) => this.RunLater(delay, action, this.GameEndedToken);

    /// <summary>Does something later. An error is logged.</summary>
    /// <param name="delay">The time until then.</param>
    /// <param name="action">What it does.</param>
    /// <param name="cancellation">Says that it isn't needed any more.</param>
    protected void RunLater(TimeSpan delay, Func<ValueTask> action, CancellationToken cancellation)
    {
        // The time counts from now.
        var time = this._gameContext.Clock.Delay(delay, cancellation);
        _ = BackgroundWork.StartAsync(async () =>
        {
            try
            {
#pragma warning disable VSTHRD003 // It only waits for the clock.
                await time.ConfigureAwait(false);
#pragma warning restore VSTHRD003
                await this.RunLoggedAsync(action).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The game has ended.
            }
        });
    }

    /// <summary>Does something again and again until the game ends. An error is logged, and it goes on.</summary>
    /// <param name="action">What it does.</param>
    /// <param name="interval">The time between; by default a second.</param>
    /// <param name="isFirstAtOnce">Whether the first time is now, and not after the interval.</param>
    /// <param name="isNeeded">Says whether it goes on; by default until the game ends.</param>
    protected void StartTicking(Func<ValueTask> action, TimeSpan? interval = null, bool isFirstAtOnce = false, Func<bool>? isNeeded = null)
        => this.StartTicking(action, interval, isFirstAtOnce, this.GameEndedToken, isNeeded);

    /// <summary>Does something again and again. An error is logged, and it goes on.</summary>
    /// <param name="action">What it does.</param>
    /// <param name="interval">The time between; by default a second.</param>
    /// <param name="isFirstAtOnce">Whether the first time is now, and not after the interval.</param>
    /// <param name="cancellation">Ends it.</param>
    /// <param name="isNeeded">Says whether it goes on; by default until it's cancelled.</param>
    protected void StartTicking(Func<ValueTask> action, TimeSpan? interval, bool isFirstAtOnce, CancellationToken cancellation, Func<bool>? isNeeded = null) => _ = BackgroundWork.StartAsync(async () =>
    {
        try
        {
            var isDue = isFirstAtOnce;
            while (!cancellation.IsCancellationRequested)
            {
                if (!isDue)
                {
                    await this._gameContext.Clock.Delay(interval ?? TickInterval, cancellation).ConfigureAwait(false);
                }

                isDue = false;
                if (isNeeded?.Invoke() is false)
                {
                    return;
                }

                await this.RunLoggedAsync(action).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // It isn't needed any more.
        }
    });

    /// <summary>Counts somebody like a kill for the next change.</summary>
    /// <param name="target">Who it is.</param>
    /// <returns>The task.</returns>
    protected ValueTask CountAsync(IAttackable target) => this.ApplyAsync(this._progress?.Count(target) ?? []);

    /// <summary>Is called when a player has come to the map. It mustn't wait for anything.</summary>
    /// <param name="player">The player.</param>
    protected virtual void OnPlayerArrived(Player player)
    {
    }

    /// <summary>Is called for each death while the game runs.</summary>
    /// <param name="killed">Who was killed.</param>
    /// <param name="death">How it happened.</param>
    /// <returns>The task.</returns>
    protected virtual ValueTask OnKilledAsync(IAttackable killed, DeathInformation death) => default;

    /// <summary>Determines whether somebody disappears when the game ends.</summary>
    /// <param name="npc">Who it is.</param>
    /// <returns><c>false</c> for those who were there from the beginning.</returns>
    protected virtual bool IsRemovedAtEnd(NonPlayerCharacter npc) => npc.SpawnArea.SpawnTrigger != SpawnTrigger.Automatic;

    /// <summary>Is called after a change has come.</summary>
    /// <param name="change">The change.</param>
    /// <returns>The task.</returns>
    protected virtual ValueTask OnChangedAsync(MiniGameChangeEvent change) => default;

    /// <summary>Waits until the game is finished or its time is over.</summary>
    /// <returns>The task.</returns>
    protected virtual Task WaitForEndAsync() => this.WaitAsync(Longer(this.Definition.GameDuration, ShortestTime) + this.PreparationDuration, this._isFinished);

    /// <summary>Waits until the game is finished, however long it takes.</summary>
    /// <returns>The task.</returns>
#pragma warning disable VSTHRD003 // They don't need any thread.
    protected Task WaitUntilFinishedAsync() => Task.WhenAny(this._isFinished.Task, this._isStopped.Task);
#pragma warning restore VSTHRD003

    /// <summary>Is called after the end, for the scores and the rewards.</summary>
    /// <param name="finishers">Who is still there.</param>
    /// <returns>The task.</returns>
    protected virtual ValueTask GameEndedAsync(IReadOnlyCollection<Player> finishers) => default;

    /// <inheritdoc />
    /// <remarks>Without any player the game has nothing to wait for.</remarks>
    protected override void OnPlayerRemoved(Player player)
    {
        if (this.IsEventRunning && this.PlayerCount == 0)
        {
            this.FinishEvent();
        }
    }

    /// <summary>Gets the item of the quest which a player carries.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The item, or <c>null</c>.</returns>
    protected Item? FindQuestItem(Player player) => player.Inventory?.Items.FirstOrDefault(this.IsQuestItem);

    /// <summary>Takes the items of the quest from a player. As long as the game runs, they fall to the ground, so that others can go on.</summary>
    /// <param name="player">The player.</param>
    /// <param name="position">Where the player stood.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: after the end they are gone, so that nobody brings them to the next game.</remarks>
    protected async ValueTask TakeQuestItemsAsync(Player player, Point position)
    {
        if (this.FindQuestItem(player) is null)
        {
            return;
        }

        await player.RunPersistenceExclusiveAsync(async () =>
        {
            while (this.FindQuestItem(player) is { } item)
            {
                var copy = new TemporaryItem();
                copy.AssignValues(item);
                if (!await player.TryUseUpAsync(item).ConfigureAwait(false))
                {
                    this._logger.LogError("The item {Item} of the mini game {Type} can't be taken from the player {Player}.", item, this.Definition.Type, player);
                    return;
                }

                if (this.IsEventRunning)
                {
                    await this.DropAsync(copy, position).ConfigureAwait(false);
                }
            }
        }).ConfigureAwait(false);
    }

    /// <summary>Lets an item of the quest fall to the ground. Everybody may take it.</summary>
    /// <param name="item">The item.</param>
    /// <param name="position">The place.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: it lies there as long as every other item.</remarks>
    protected async ValueTask DropAsync(Item item, Point position)
        => await this.Map.TryAddDropAsync(new DroppedItem(item, position, this.Map, this._gameContext.Configuration.ItemDropDuration, null, this._gameContext.Clock)).ConfigureAwait(false);

    /// <summary>Shows something to all players.</summary>
    /// <typeparam name="TView">The type of the view.</typeparam>
    /// <param name="action">What is shown.</param>
    protected void ShowToAll<TView>(Func<TView, ValueTask> action)
        where TView : class, IViewPlugIn
    {
        foreach (var player in this.Players)
        {
            player.Show(action);
        }
    }

    /// <summary>Shows a golden message to all players.</summary>
    /// <param name="make">Makes the text. If it's empty, nothing is shown.</param>
    protected void ShowGoldenMessage(Func<string?> make) => this.Players.ShowMessage(make);

    /// <summary>Does something whose failure doesn't stop the game.</summary>
    /// <param name="action">What it does.</param>
    /// <returns>The task.</returns>
    protected async ValueTask RunLoggedAsync(Func<ValueTask> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            this._logger.LogError(exception, "Something failed in the mini game {Type} {Level}.", this.Definition.Type, this.Definition.GameLevel);
        }
    }

    /// <summary>Changes the map, also for whoever comes later.</summary>
    /// <param name="changes">The changes.</param>
    protected void ChangeTerrain(IReadOnlyList<MiniGameTerrainChange> changes)
    {
        List<MiniGameTerrainChange> shown = [.. changes.Where(x => x.IsClientUpdateRequired)];
        lock (this._changeLock)
        {
            foreach (var change in changes)
            {
                for (int x = change.StartX; x <= change.EndX; x++)
                {
                    for (int y = change.StartY; y <= change.EndY; y++)
                    {
                        this.Map.Terrain.ApplyTerrainAttribute((byte)x, (byte)y, (byte)change.TerrainAttribute, change.SetTerrainAttribute);
                    }
                }
            }

            this._shownChanges.AddRange(shown);
        }

        // Whoever is still loading the map gets them all on the arrival.
        foreach (var player in this.Players.Where(x => x.CurrentMap == this.Map))
        {
            ShowChanges(player, shown);
        }
    }

    /// <summary>Brings a player to the safe map.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: to a random spawn gate of it.</remarks>
    protected async ValueTask SendAwayAsync(Player player)
    {
        if ((this.Map.Definition.SafezoneMap ?? this.Map.Definition).ExitGates.Where(x => x.IsSpawnGate).ToList().SelectRandom(Rand.GetRandomizer()) is not { } gate
            || gate.Map == this.Map.Definition
            || !await player.WarpToAsync(gate).ConfigureAwait(false))
        {
            this._logger.LogError("The player {Player} can't be brought away from the mini game {Type}.", player, this.Definition.Type);
        }

        player.LeaveMiniGame(this);
    }

    private static TimeSpan Longer(TimeSpan first, TimeSpan second) => first > second ? first : second;

    private static void ShowChanges(Player player, IEnumerable<MiniGameTerrainChange> changes)
    {
        foreach (var group in changes.GroupBy(x => (x.TerrainAttribute, x.SetTerrainAttribute)))
        {
            var areas = group.Select(x => (x.StartX, x.StartY, x.EndX, x.EndY)).ToList();
            player.Show<IChangeTerrainAttributesViewPlugin>(x => x.ChangeAttributesAsync(group.Key.TerrainAttribute, group.Key.SetTerrainAttribute, areas));
        }
    }

    private async Task RunAsync()
    {
        try
        {
            await this.PlayAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            this._logger.LogError(exception, "The mini game {Type} {Level} has failed.", this.Definition.Type, this.Definition.GameLevel);
        }
        finally
        {
            await this.RunLoggedAsync(() => this._gameContext.MiniGames.RemoveAsync(this)).ConfigureAwait(false);
            this._isOver.TrySetResult();
        }
    }

    private async Task PlayAsync()
    {
        await this.RunLoggedAsync(this.OnOpenedAsync).ConfigureAwait(false);
        await this.RunLoggedAsync(() => this._gameContext.PlugInManager.GetPlugInPoint<IMiniGameEntranceOpenedPlugIn>()?.MiniGameEntranceOpenedAsync(this) ?? default).ConfigureAwait(false);
        await this.WaitForPlayersAsync().ConfigureAwait(false);
        this.State = MiniGameState.Closed;
        if (this._isStopped.Task.IsCompleted)
        {
            await this.RefundWaitingAsync().ConfigureAwait(false);
            return;
        }

        if (this.PlayerCount < this.MinimumPlayerCount)
        {
            await this.GiveUpAsync().ConfigureAwait(false);
            return;
        }

        if (this.CountdownDuration > TimeSpan.Zero)
        {
            this.ShowToAll<IUpdateMiniGameStateViewPlugIn>(x => x.UpdateStateAsync(this.Definition.Type, MiniGameState.Closed));
            await this.WaitForSkipAsync(this.CountdownDuration).ConfigureAwait(false);
        }

        if (this._isStopped.Task.IsCompleted)
        {
            await this.RefundWaitingAsync().ConfigureAwait(false);
            return;
        }

        var waves = await this.BeginAsync().ConfigureAwait(false);
        await this.WaitForEndAsync().ConfigureAwait(false);
        await this.EndAsync(waves).ConfigureAwait(false);

        // As before, it's never less than a minute.
        await this.WaitAsync(Longer(this.Definition.ExitDuration - ShortestTime, ShortestTime)).ConfigureAwait(false);
        this.ShowToAll<IUpdateMiniGameStateViewPlugIn>(x => x.UpdateStateAsync(this.Definition.Type, MiniGameState.Ended));
        await this.WaitAsync(ShortestTime).ConfigureAwait(false);
    }

    /// <summary>Waits minute by minute. If the game is for everybody, somebody else announces it.</summary>
    private async Task WaitForPlayersAsync()
    {
        var left = this.EnterTime;
        while (left >= OneMinute)
        {
            if (this.Definition.MapCreationPolicy != MiniGameMapCreationPolicy.Shared)
            {
                this.ShowGoldenMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.MiniGameStartsInMinutesFormat, this.Definition.Name, (int)left.TotalMinutes));
            }

            if (!await this.WaitForSkipAsync(OneMinute).ConfigureAwait(false))
            {
                return;
            }

            left -= OneMinute;
        }

        if (left > TimeSpan.Zero)
        {
            await this.WaitForSkipAsync(left).ConfigureAwait(false);
        }
    }

    /// <summary>There are too few players. They get their Zen fee and entry ticket (preserving binding and exact uses) back, or persisted for later delivery.</summary>
    private async ValueTask GiveUpAsync()
    {
        this.ShowGoldenMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.MiniGameCantStartWithLessThanPlayers, this.MinimumPlayerCount));
        await this.RefundWaitingAsync().ConfigureAwait(false);
    }

    private async ValueTask RefundWaitingAsync()
    {
        if (Interlocked.Exchange(ref this._waitingRefunded, 1) != 0)
        {
            return;
        }

        var store = MiniGameRefundStore.ForContext(this._gameContext);
        store.MarkGameCancelled(this._refundInstanceId);

        foreach (var player in this.Players)
        {
            if (player.SelectedCharacter is { } character
                && this.Definition.EntranceFee > 0
                && !store.HasEntry(this._refundInstanceId, character.Id))
            {
                store.RecordEntry(
                    this._refundInstanceId,
                    character.Id,
                    player.Account?.LoginName ?? string.Empty,
                    this.Definition.Type,
                    this.Definition.GameLevel,
                    this.Definition.EntranceFee,
                    ticketCopy: null,
                    originalTicketItemId: null,
                    ticketWasMultiUse: false,
                    ticketUses: 0,
                    ticketIsBound: false,
                    this._gameContext.Clock.UtcNow,
                    readyForRefund: true);
            }

            await this.RunLoggedAsync(async () => _ = await store.DeliverForPlayerAsync(player, this._refundInstanceId, this._logger).ConfigureAwait(false)).ConfigureAwait(false);
        }
    }

    private async ValueTask<Task> BeginAsync()
    {
        MiniGameRefundStore.ForContext(this._gameContext).ClearGameEntries(this._refundInstanceId);

        var players = this.Players;
        this.StartPlayerCount = players.Count;
        this._progress = new(this.Definition.ChangeEvents, players.Count);
        this._startedAt = this._gameContext.Clock.UtcNow;
        this.State = MiniGameState.Playing;
        if (this.NeedsPlayersAtStart && (players.Count == 0 || this.PlayerCount == 0))
        {
            this.FinishEvent();
        }

        await this.RunLoggedAsync(() => this.OnGameStartAsync(players)).ConfigureAwait(false);
        await this.ApplyAsync(this._progress.Begin()).ConfigureAwait(false);
        await this.RunLoggedAsync(this.SpawnAtStartAsync).ConfigureAwait(false);
        this._waves = new(this.Definition.SpawnWaves, this._gameContext.Clock, this.BeginWaveAsync);
        var waves = this._waves.RunAsync(this._gameEnd.Token);
        await this.RunLoggedAsync(() => this._gameContext.PlugInManager.GetPlugInPoint<IMiniGameStartedPlugIn>()?.MiniGameStartedAsync(this, players) ?? default).ConfigureAwait(false);
        return waves;
    }

    private async ValueTask BeginWaveAsync(MiniGameSpawnWave wave)
    {
        this.ShowGoldenMessage(() => wave.Message.ToString());
        await this.RunLoggedAsync(() => this._gameContext.MapInitializer.InitializeNpcsOnWaveStartAsync(this.Map, this, wave.WaveNumber)).ConfigureAwait(false);
    }

    private async ValueTask EndAsync(Task waves)
    {
        this.State = MiniGameState.Ended;
        await this._gameEnd.CancelAsync().ConfigureAwait(false);
#pragma warning disable VSTHRD003 // The waves only wait for the clock.
        await waves.ConfigureAwait(false);
#pragma warning restore VSTHRD003
        foreach (var npc in this.Map.GetObjects().OfType<NonPlayerCharacter>().Where(this.IsRemovedAtEnd).ToList())
        {
            await this.RunLoggedAsync(async () =>
            {
                (npc as IDisposable)?.Dispose();
                await this.Map.RemoveAsync(npc).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }

        var finishers = this.Players;
        await this.RunLoggedAsync(() => this.GameEndedAsync(finishers)).ConfigureAwait(false);
        await this.RunLoggedAsync(() => this._gameContext.PlugInManager.GetPlugInPoint<IMiniGameEndedPlugIn>()?.MiniGameEndedAsync(this, this.Winner, finishers) ?? default).ConfigureAwait(false);
    }

    private async ValueTask ApplyAsync(IReadOnlyList<MiniGameChangeEvent> changes)
    {
        foreach (var change in changes)
        {
            await this.RunLoggedAsync(() => this.ApplyAsync(change)).ConfigureAwait(false);
        }
    }

    private async ValueTask ApplyAsync(MiniGameChangeEvent change)
    {
        this.ShowGoldenMessage(() => change.Message.ToString());
        this.ChangeTerrain([.. change.TerrainChanges]);
        if (change.SpawnArea is { } area)
        {
            await this._gameContext.MapInitializer.InitializeSpawnAsync(this.Map, area, this).ConfigureAwait(false);
        }

        await this.OnChangedAsync(change).ConfigureAwait(false);
    }

    private ValueTask OnObjectAddedAsync(BucketItemEventArgs<ILocateable> args)
    {
        if (args.Item is Player player)
        {
            List<MiniGameTerrainChange> changes;
            lock (this._changeLock)
            {
                changes = [.. this._shownChanges];
            }

            // One by one, because a later change can take an earlier one back.
            changes.ForEach(x => ShowChanges(player, [x]));
            this.OnPlayerArrived(player);
        }

        return default;
    }

    private Task WaitAsync(TimeSpan time) => this.WaitAsync(time, this._isStopped);

    /// <summary>Waits until somebody skips it.</summary>
    /// <returns><c>false</c> if it was skipped.</returns>
    private async ValueTask<bool> WaitForSkipAsync(TimeSpan time)
    {
        var skip = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Volatile.Write(ref this._skip, skip);
        await this.WaitAsync(time, skip).ConfigureAwait(false);
        Volatile.Write(ref this._skip, null);
        return !skip.Task.IsCompleted && !this._isStopped.Task.IsCompleted;
    }

    private async Task WaitAsync(TimeSpan time, TaskCompletionSource end)
    {
        using var isDone = new CancellationTokenSource();
#pragma warning disable VSTHRD003 // They don't need any thread.
        await Task.WhenAny(this._gameContext.Clock.Delay(time, isDone.Token), end.Task, this._isStopped.Task).ConfigureAwait(false);
#pragma warning restore VSTHRD003
        await isDone.CancelAsync().ConfigureAwait(false);
    }
}

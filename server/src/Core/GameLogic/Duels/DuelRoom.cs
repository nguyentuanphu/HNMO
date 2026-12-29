// <copyright file="DuelRoom.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Duel;

/// <summary>One duel of two players, from the question to the end.</summary>
/// <remarks>
/// Until the answer, whoever ends the duel also cleans up. After a yes only <see cref="RunAsync"/> or a failed start does it; everybody
/// else just changes the state. The lock of a player may be taken within the one of the room, but not the other way.
/// Unconfirmed: whoever gives up, goes away or disconnects during the fight loses; before it nobody wins, and the fee is gone. If one of
/// the two can't get to the area, both get back the fee. A question for a trade or a party, and a trade, end when the player is brought
/// to the area or away from it.
/// </remarks>
public sealed class DuelRoom
{
    private const int Countdown = 5;
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan EndDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan WayLimit = TimeSpan.FromSeconds(Countdown - 1);

    private readonly Lock _lock = new();
    private readonly DuelRoomManager _manager;
    private readonly DuelConfiguration _settings;
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _bothGone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly LatestViews _healthViews = new();
    private volatile IReadOnlyList<Player> _spectators = [];

    // It's only changed under the lock, but read without it: whoever reads it can have the lock of a fight.
    private volatile DuelState _state = DuelState.DuelRequested;
    private DuelScore _score;
    private Player? _winner;
    private int _fee;

    /// <summary>Initializes a new instance of the <see cref="DuelRoom"/> class.</summary>
    /// <param name="manager">Knows the rooms.</param>
    /// <param name="settings">The stored settings.</param>
    /// <param name="area">The area.</param>
    /// <param name="requester">The one who asks for the duel.</param>
    /// <param name="opponent">The other player.</param>
    internal DuelRoom(DuelRoomManager manager, DuelConfiguration settings, DuelArea area, Player requester, Player opponent)
    {
        this._manager = manager;
        this._settings = settings;
        this.Area = area;
        this.Index = area.Index;
        this.Requester = requester;
        this.Opponent = opponent;
    }

    /// <summary>Gets the area.</summary>
    public DuelArea Area { get; }

    /// <summary>Gets the index of the area.</summary>
    public short Index { get; }

    /// <summary>Gets the one who asked for the duel.</summary>
    public Player Requester { get; }

    /// <summary>Gets the other one.</summary>
    public Player Opponent { get; }

    /// <summary>Gets the state.</summary>
    public DuelState State => this._state;

    /// <summary>Gets the score.</summary>
    public DuelScore Score
    {
        get
        {
            lock (this._lock)
            {
                return this._score;
            }
        }
    }

    /// <summary>Gets everybody who watches.</summary>
    public IReadOnlyList<Player> Spectators => this._spectators;

    /// <summary>Gets the two players and everybody who watches.</summary>
    public IReadOnlyList<Player> AllPlayers => [this.Requester, this.Opponent, .. this._spectators];

    /// <summary>Gets where everybody goes at the end.</summary>
    internal ExitGate? Exit => this._settings.Exit;

    /// <summary>Gets the other one of the two.</summary>
    /// <param name="player">One of the two.</param>
    /// <returns>The other one; <c>null</c> for somebody who only watches.</returns>
    public Player? GetOpponent(Player player) => player == this.Requester ? this.Opponent : player == this.Opponent ? this.Requester : null;

    /// <summary>Determines whether the area is on a map.</summary>
    /// <param name="map">The map.</param>
    /// <returns><c>true</c> if it is.</returns>
    internal bool IsOn(GameMap map) => this.Area.FirstPlayerGate?.Map == map.Definition;

    /// <summary>Brings both players into the room, before the other one is asked.</summary>
    /// <returns><c>false</c> if one of them isn't free any more. Then the room is free again.</returns>
    internal bool TryBegin()
    {
        if (this.Requester.TryEnterDuel(this) && this.Opponent.TryEnterDuel(this) && this.State == DuelState.DuelRequested)
        {
            return true;
        }

        this.TryMove(DuelState.DuelRequested, DuelState.DuelCancelled);
        this.Close();
        return false;
    }

    /// <summary>Notes that the other player has accepted.</summary>
    /// <returns><c>false</c> if there is an answer already.</returns>
    internal bool TryAccept() => this.TryMove(DuelState.DuelRequested, DuelState.DuelAccepted);

    /// <summary>Ends the duel because it can't start.</summary>
    /// <param name="state">The last state.</param>
    internal void Fail(DuelState state)
    {
        this.TryMove(DuelState.DuelAccepted, state);
        this.Close();
    }

    /// <summary>Brings both to the area and lets them fight, without letting the caller wait for the other one.</summary>
    /// <param name="fee">What each of the two has paid.</param>
    internal void Start(int fee)
    {
        this._fee = fee;
        RunSeparately(this.Requester, this.RunAsync);
    }

    /// <summary>Lets somebody watch.</summary>
    /// <param name="player">Who wants to watch.</param>
    /// <returns><c>null</c> if it's not possible at the moment; otherwise whether there is room for one more.</returns>
    internal bool? TryAddSpectator(Player player)
    {
        lock (this._lock)
        {
            if (this._state is not (DuelState.DuelAccepted or DuelState.DuelStarted))
            {
                return null;
            }

            if (!player.IsAlive || player.IsInGuildWar || player.HasOfferedItems)
            {
                return null;
            }

            if (this._spectators.Count >= this._settings.MaximumSpectatorsPerDuelRoom)
            {
                return false;
            }

            if (!player.TryEnterDuel(this))
            {
                return null;
            }

            this.ShowAll<IDuelSpectatorAddedPlugIn>(x => x.SpectatorAddedAsync(player));
            this._spectators = [.. this._spectators, player];
            this.Initialize(player);
            player.Show<IShowDuelScoreUpdatePlugIn>(x => x.UpdateScoreAsync(this));
            this.ShowSpectators();
            RunSeparately(player, () => player.SetHiddenAsync(Player.Disguise.Spectator, true));
            return true;
        }
    }

    /// <summary>Brings a player to a gate of the area. If one of the two can't go there, the duel doesn't start.</summary>
    /// <param name="player">The player.</param>
    /// <param name="gate">The gate.</param>
    /// <returns>The task.</returns>
    internal async ValueTask BringToAsync(Player player, ExitGate? gate)
    {
        var isGone = gate is null ? false : await player.WarpForDuelAsync(this, gate, false, WayLimit).ConfigureAwait(false);
        if (isGone is null)
        {
            this.SendTo(player, gate);
        }
        else if (isGone is false)
        {
            if (player.IsLeaving || !this.TryGiveUpStart(player))
            {
                this.Leave(player);
            }
        }
        else if (player.DuelRoom != this)
        {
            // The duel has ended before the player was on the way.
            await this.SendAwayAsync(player).ConfigureAwait(false);
        }
    }

    /// <summary>Brings a player from the area to the exit, if it's still there.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: without an exit the player stays.</remarks>
    internal async ValueTask SendAwayAsync(Player player)
    {
        if (this.Exit is { } exit && await player.WarpForDuelAsync(this, exit, true, null).ConfigureAwait(false) is null)
        {
            RunSeparately(player, () => this.SendAwayAsync(player));
        }
    }

    /// <summary>Lets a player go. If it's one of the two, that ends the duel.</summary>
    /// <param name="player">The player.</param>
    internal void Leave(Player player)
    {
        lock (this._lock)
        {
            if (this.GetOpponent(player) is not { } other)
            {
                this.RemoveSpectator(player);
                return;
            }

            if (this._state != DuelState.DuelRequested)
            {
                this.EndWith(other);
                if (player.IsLeaving && other.IsLeaving)
                {
                    this._bothGone.TrySetResult();
                }

                return;
            }

            this._state = DuelState.DuelCancelled;
            other.Show<IShowDuelRequestResultPlugIn>(x => x.ShowDuelRequestResultAsync(DuelStartResult.Refused, player));
        }

        this.Close();
    }

    /// <summary>Counts a kill, if one of the two has killed the other one.</summary>
    /// <param name="killer">The killer.</param>
    /// <param name="killed">Who was killed.</param>
    internal void AddKill(Player killer, Player killed)
    {
        lock (this._lock)
        {
            if (this._state != DuelState.DuelStarted || this.GetOpponent(killer) != killed)
            {
                return;
            }

            this._score = this._score.Add(killer == this.Requester);
            this.ShowAll<IShowDuelScoreUpdatePlugIn>(x => x.UpdateScoreAsync(this));
            if (this._score.IsOver(this._settings.MaximumScore))
            {
                this.EndWith(killer);
            }
        }
    }

    /// <summary>Runs something without what the caller holds, such as the turn of a player to change stored data.</summary>
    private static void RunSeparately(Player player, Func<ValueTask> action)
        => ThreadPool.UnsafeQueueUserWorkItem(_ => _ = player.RunLoggedAsync(action), null);

    /// <summary>Ends a duel before the fight, because one of the two can't get to the area.</summary>
    /// <param name="player">Who can't get there.</param>
    /// <returns><c>false</c> if the player only watches, or if the fight has begun or the duel has ended.</returns>
    private bool TryGiveUpStart(Player player)
    {
        // Whoever leaves the game waits for the lock before the save, so the fee is stored too.
        lock (this._lock)
        {
            if (this._state != DuelState.DuelAccepted || this.GetOpponent(player) is null)
            {
                return false;
            }

            this._state = DuelState.DuelStartFailed;
            foreach (var payer in new[] { this.Requester, this.Opponent })
            {
                payer.TryRemoveMoney(-this._fee);
                payer.Show<IShowDuelRequestResultPlugIn>(x => x.ShowDuelRequestResultAsync(DuelStartResult.FailedByError, this.GetOpponent(payer)!));
            }

            this._ended.TrySetResult();
            return true;
        }
    }

    /// <summary>Ends an accepted or running duel. It's called under the lock.</summary>
    private void EndWith(Player winner)
    {
        if (this._state == DuelState.DuelStarted)
        {
            this._winner = winner;
            this._state = DuelState.DuelFinished;
        }
        else if (this._state == DuelState.DuelAccepted)
        {
            this._state = DuelState.DuelCancelled;
        }

        this._ended.TrySetResult();
    }

    private bool TryMove(DuelState from, DuelState to)
    {
        lock (this._lock)
        {
            if (this._state != from)
            {
                return false;
            }

            this._state = to;
            return true;
        }
    }

    private async ValueTask RunAsync()
    {
        this.SendTo(this.Requester, this.Area.FirstPlayerGate);
        this.SendTo(this.Opponent, this.Area.SecondPlayerGate);
        this.Initialize(this.Requester);
        this.Initialize(this.Opponent);
        for (var seconds = Countdown; seconds > 0 && !this._ended.Task.IsCompleted; seconds--)
        {
            var left = seconds;
            Player[] duelists = [this.Requester, this.Opponent];
            duelists.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.DuelBattleBeginsInSecondsFormat, left), Interfaces.MessageType.BlueNormal);
            await this.WaitAsync(Second, this._ended.Task).ConfigureAwait(false);
        }

        if (this.TryMove(DuelState.DuelAccepted, DuelState.DuelStarted))
        {
            this.ShowAll<IShowDuelScoreUpdatePlugIn>(x => x.UpdateScoreAsync(this));
        }

        // Unconfirmed: the health is shown each second.
        while (!this._ended.Task.IsCompleted)
        {
            foreach (var player in this.AllPlayers)
            {
                this._healthViews.Show<IDuelHealthUpdatePlugIn>(player, x => x.UpdateHealthAsync(this));
            }

            await this.WaitAsync(Second, this._ended.Task).ConfigureAwait(false);
        }

        if (this._winner is { } winner)
        {
            var loser = this.GetOpponent(winner)!;
            this.ShowAll<IDuelFinishedPlugIn>(x => x.DuelFinishedAsync(winner, loser));
            await this.WaitAsync(EndDelay, this._bothGone.Task).ConfigureAwait(false);
        }

        this.Close();
    }

    /// <summary>Waits for a while, or until something has happened.</summary>
    private async ValueTask WaitAsync(TimeSpan time, Task end)
    {
        using var source = new CancellationTokenSource();
#pragma warning disable VSTHRD003 // It never waits for anything else.
        await Task.WhenAny(this.Requester.GameContext.Clock.Delay(time, source.Token), end).ConfigureAwait(false);
#pragma warning restore VSTHRD003
        await source.CancelAsync().ConfigureAwait(false);
    }

    /// <summary>Lets a player go to a gate, without waiting for the client.</summary>
    private void SendTo(Player player, ExitGate? gate) => RunSeparately(player, () => this.BringToAsync(player, gate));

    /// <summary>Lets everybody go. The state doesn't allow any new spectators any more.</summary>
    private void Close()
    {
        List<Player> leaving;
        HashSet<Player> spectators;
        lock (this._lock)
        {
            spectators = [.. this._spectators];
            leaving = [.. this.AllPlayers.Where(x => x.LeaveDuel(this))];
            this._spectators = [];
        }

        this._manager.Release(this);
        foreach (var player in leaving)
        {
            this.LetGo(player, spectators.Contains(player));
        }
    }

    private void LetGo(Player player, bool wasSpectator)
    {
        if (this._state is DuelState.DuelFinished || this._ended.Task.IsCompleted || wasSpectator)
        {
            player.Show<IDuelEndedPlugIn>(x => x.DuelEndedAsync());
        }

        if (wasSpectator)
        {
            RunSeparately(player, () => player.SetHiddenAsync(Player.Disguise.Spectator, false));
        }

        RunSeparately(player, () => this.SendAwayAsync(player));
    }

    /// <summary>Removes a spectator. It's called under the lock.</summary>
    private void RemoveSpectator(Player player)
    {
        if (!this._spectators.Contains(player))
        {
            return;
        }

        this._spectators = [.. this._spectators.Where(x => x != player)];
        player.LeaveDuel(this);
        player.Show<IDuelEndedPlugIn>(x => x.DuelEndedAsync());
        this.ShowAll<IDuelSpectatorRemovedPlugIn>(x => x.SpectatorRemovedAsync(player));
        this.ShowSpectators();
        RunSeparately(player, () => player.SetHiddenAsync(Player.Disguise.Spectator, false));
    }

    private void Initialize(Player player) => player.Show<IInitializeDuelPlugIn>(x => x.InitializeDuelAsync(this));

    private void ShowSpectators()
    {
        var spectators = this._spectators;
        this.ShowAll<IDuelSpectatorListUpdatePlugIn>(x => x.UpdateSpectatorListAsync([.. spectators]));
    }

    private void ShowAll<TView>(Func<TView, ValueTask> action)
        where TView : class, IViewPlugIn
    {
        foreach (var player in this.AllPlayers)
        {
            player.Show(action);
        }
    }
}

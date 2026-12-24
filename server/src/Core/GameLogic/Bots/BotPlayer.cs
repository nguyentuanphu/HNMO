// <copyright file="BotPlayer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.GameLogic.Offline;
using HNMO.Pathfinding;

/// <summary>A character which the server plays.</summary>
public sealed class BotPlayer : OfflinePlayer
{
    private static readonly TimeSpan OpponentTime = TimeSpan.FromMinutes(5);

    private readonly ConcurrentQueue<Func<ValueTask>> _pendingActions = new();
    private Aggression? _aggression;
    private volatile IAttackable? _objective;
    private int _isProgressPending;
    private int _isPartyAnswerPending;

    /// <summary>Initializes a new instance of the <see cref="BotPlayer"/> class.</summary>
    /// <param name="gameContext">The running game.</param>
    public BotPlayer(IGameContext gameContext)
        : base(gameContext)
    {
        this.MuHelperSettings = BotMuHelperSettings.Instance;
        this.Navigator = new(this);
    }

    /// <inheritdoc />
    public override bool RespawnAndContinue => true;

    /// <summary>Gets what decides where it hunts.</summary>
    public BotNavigator Navigator { get; }

    /// <summary>Gets or sets a value indicating whether it has to come anew, because it has become a master.</summary>
    public bool AwaitsMasterRestart { get; set; }

    /// <summary>Gets a value indicating whether it has to come anew, because it has failed too often. It only stands there until then.</summary>
    public bool AwaitsFaultRestart { get; private set; }

    /// <inheritdoc />
    /// <remarks>A bot remembers whoever has attacked it for five minutes, and pursues over twice the distance in which it hunts.</remarks>
    internal override Player? Opponent
        => this._aggression is { } last
            && this.GameContext.Clock.UtcNow < last.End
            && last.Player is { IsAlive: true, CurrentMap: { } map } player
            && map == this.CurrentMap
            && MovementHandler.GetDistance(this.Position, player.Position) <= 2 * BotMuHelperSettings.Instance.HuntingRange
            && BotPvpRules.IsLegalPvpTarget(this, player) ? player : null;

    /// <inheritdoc />
    internal override IAttackable? Objective => this._objective;

    /// <summary>Lets the bot do something at the beginning of its next step, so that it can't collide with a fight or with its items.</summary>
    /// <param name="action">What to do. If it fails, that's only logged.</param>
    public void AddPendingAction(Func<ValueTask> action) => this._pendingActions.Enqueue(action);

    /// <inheritdoc />
    public override async ValueTask StopAsync()
    {
        await this.Navigator.DisposeAsync().ConfigureAwait(false);
        await base.StopAsync().ConfigureAwait(false);
    }

    /// <summary>Notes that the bot is going to catch up with its progress.</summary>
    /// <returns><c>false</c>, if it's going to do so already.</returns>
    internal bool TryReserveProgress() => Interlocked.Exchange(ref this._isProgressPending, 1) == 0;

    /// <summary>What comes from now on needs another turn.</summary>
    internal void EndProgress() => Interlocked.Exchange(ref this._isProgressPending, 0);

    /// <summary>Notes that the bot is going to join somebody.</summary>
    /// <returns><c>false</c>, if it has been asked already.</returns>
    internal bool TryReservePartyAnswer() => Interlocked.Exchange(ref this._isPartyAnswerPending, 1) == 0;

    /// <summary>From now on it can be asked again.</summary>
    internal void EndPartyAnswer() => Interlocked.Exchange(ref this._isPartyAnswerPending, 0);

    /// <summary>Remembers who has attacked it. It only strikes back while that has no penalty.</summary>
    /// <param name="player">The player.</param>
    internal void SetOpponent(Player player) => this._aggression = new(player, this.GameContext.Clock.UtcNow + OpponentTime);

    /// <summary>Says what it attacks before all monsters.</summary>
    /// <param name="target">The target, if there is one.</param>
    internal void SetObjective(IAttackable? target) => this._objective = target;

    /// <summary>Lets it hunt around another place.</summary>
    /// <param name="place">The place.</param>
    internal void MoveHuntingOrigin(Point place) => this.HuntingOrigin = place;

    /// <inheritdoc />
    internal override async ValueTask DoPendingActionsAsync()
    {
        // What an action adds is for the next step.
        for (var count = this._pendingActions.Count; count > 0 && this._pendingActions.TryDequeue(out var action); count--)
        {
            await this.RunLoggedAsync(action).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    internal override void OnHelperFailed() => this.AwaitsFaultRestart = true;

    /// <inheritdoc />
    protected override void OnStarted() => this.Navigator.Start();

    private sealed record Aggression(Player Player, DateTime End);
}

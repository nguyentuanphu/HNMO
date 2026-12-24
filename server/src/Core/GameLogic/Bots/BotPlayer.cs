// <copyright file="BotPlayer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Collections.Concurrent;
using HNMO.GameLogic.Offline;
using HNMO.Pathfinding;

/// <summary>A character which the server plays.</summary>
public sealed class BotPlayer : OfflinePlayer
{
    private readonly ConcurrentQueue<Func<ValueTask>> _pendingActions = new();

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

    /// <summary>Lets the bot do something at the beginning of its next step, so that it can't collide with a fight or with its items.</summary>
    /// <param name="action">What to do. If it fails, that's only logged.</param>
    public void AddPendingAction(Func<ValueTask> action) => this._pendingActions.Enqueue(action);

    /// <inheritdoc />
    public override async ValueTask StopAsync()
    {
        await this.Navigator.DisposeAsync().ConfigureAwait(false);
        await base.StopAsync().ConfigureAwait(false);
    }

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
}

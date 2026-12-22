// <copyright file="PlayerMovement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.ComponentModel;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;

/// <summary>Moves a player, and compares what the client says with what the server knows.</summary>
/// <remarks>
/// The gate is held while a move is decided, so that no warp comes in between. A step of the walk doesn't take it: whoever
/// holds the gate ends the walk first.
/// </remarks>
internal sealed class PlayerMovement : IWalkerSubject, IDisposable
{
    private readonly Player _player;
    private readonly Lock _gate;
    private readonly Walker _walker;
    private readonly PositionCorrections _corrections;
    private int _clientIsElsewhere;

    /// <summary>Initializes a new instance of the <see cref="PlayerMovement"/> class.</summary>
    /// <param name="player">The player.</param>
    /// <param name="gate">The lock for changes of the player's map.</param>
    /// <param name="clock">The clock.</param>
    public PlayerMovement(Player player, Lock gate, IClock clock)
    {
        this._player = player;
        this._gate = gate;
        this._walker = new(this, true, clock);
        this._corrections = new(clock);
    }

    /// <summary>Gets the end of the current walk.</summary>
    public Point WalkTarget => this._walker.WalkTarget;

    /// <summary>Gets a value indicating whether the player walks.</summary>
    public bool IsWalking => this._walker.IsWalking;

    /// <summary>Gets the steps of the current walk, the last one first.</summary>
    public IReadOnlyList<WalkingStep> Steps => this._walker.Steps;

    /// <inheritdoc />
    bool IWalkerSubject.IsActive => this._player is { IsAlive: true, IsTeleporting: false, CurrentMap: not null };

    private bool CanMove => this._player.Attributes is { } attributes
        && !(attributes[Stats.IsFrozen] > 0 || attributes[Stats.IsStunned] > 0 || attributes[Stats.IsAsleep] > 0);

    /// <summary>Walks as the client wants. The first step begins where the client is.</summary>
    /// <param name="target">The end of the walk.</param>
    /// <param name="steps">The steps.</param>
    /// <returns>The task.</returns>
    public async ValueTask WalkToAsync(Point target, ReadOnlyMemory<WalkingStep> steps)
    {
        if (this._player.CurrentMap is not { } map)
        {
            Volatile.Write(ref this._clientIsElsewhere, 1);
            if (this._player.CurrentMap is not null)
            {
                await this.ResynchronizeAfterMapChangeAsync().ConfigureAwait(false);
            }

            return;
        }

        if (!this.CanMove)
        {
            await this.HoldAsync().ConfigureAwait(false);
            return;
        }

        // Unconfirmed: what a plug-in refuses is answered in the same way as a blocked first step.
        if (steps.IsEmpty || !await this.IsAllowedAsync(target, steps).ConfigureAwait(false) || WalkRules.CutAtObstacle(map.Terrain, steps) is not { IsEmpty: false } free)
        {
            await this.RejectAsync().ConfigureAwait(false);
            return;
        }

        if (free.Length < steps.Length)
        {
            target = free.Span[^1].To;
        }

        WalkTicket ticket = default;
        WalkingStep? charged = null;
        ValueTask<bool>? shown = null;
        lock (this._gate)
        {
            if (this._player.CurrentMap != map)
            {
                return;
            }

            var client = free.Span[0].From;
            var isOnWalk = this.IsWalking && this._walker.IsPointOfWalk(client);
            var largestOffset = StepDelays.GetWalkStartOffset(isOnWalk ? this.GetLagOffset() : null);
            this.Halt();
            if (WalkRules.CanStartAt(map.Terrain, this._player.Position, client, largestOffset))
            {
                charged = this.Correct(client);
                this._player.Position = client;
                ticket = this._walker.Prepare(target, free);

                // Unconfirmed: the others are told once, at the start. The client already shows its own walk.
                shown = map.UpdatePositionAsync(this._player, MoveNotice.OnlyOthers);
            }
        }

        if (shown is not { } showing)
        {
            await this.RejectAsync().ConfigureAwait(false);
            return;
        }

        this.Charge(charged);
        await showing.ConfigureAwait(false);
        this._walker.Start(ticket);
    }

    /// <summary>Stops where the client says, if that's possible.</summary>
    /// <param name="stopPoint">The position of the client.</param>
    /// <returns>The task.</returns>
    public async ValueTask StopWalkAtAsync(Point stopPoint)
    {
        WalkingStep? charged = null;
        ValueTask<bool> shown;
        lock (this._gate)
        {
            if (this._player.CurrentMap is not { } map)
            {
                return;
            }

            StopVerdict verdict;
            if (this.IsWalking)
            {
                var (isOnWalk, lagOffset) = (this._walker.IsPointOfWalk(stopPoint), this.GetLagOffset());
                this.Halt();
                verdict = WalkRules.JudgeStopWhileWalking(map.Terrain, this._player.Position, stopPoint, isOnWalk, lagOffset);
            }
            else
            {
                verdict = WalkRules.JudgeStopWhileStanding(this._player.Position, stopPoint);
            }

            switch (verdict)
            {
                case StopVerdict.TakeOver:
                    charged = this.Correct(stopPoint);
                    shown = map.MoveAsync(this._player, stopPoint, MoveType.Instant, MoveNotice.OnlyOthers);
                    break;
                case StopVerdict.CorrectClient:
                    shown = map.MoveAsync(this._player, this._player.Position, MoveType.Instant);
                    break;
                default:
                    return;
            }
        }

        this.Charge(charged);
        await shown.ConfigureAwait(false);
    }

    /// <summary>Puts the player to another place of the map.</summary>
    /// <param name="target">The place.</param>
    /// <returns>The task.</returns>
    public async ValueTask MoveAsync(Point target)
    {
        ValueTask<bool> shown;
        lock (this._gate)
        {
            if (this._player.CurrentMap is not { } map)
            {
                return;
            }

            this.Halt();
            this._corrections.Reset();
            shown = map.MoveAsync(this._player, target, MoveType.Instant);
        }

        await shown.ConfigureAwait(false);
    }

    /// <summary>Puts the player to another place, because the client asks for it.</summary>
    /// <param name="target">The place.</param>
    /// <returns>The task.</returns>
    public ValueTask MoveByClientRequestAsync(Point target) => this.CanMove ? this.MoveAsync(target) : this.HoldAsync();

    /// <summary>Ends the walk for a change of the map. The caller holds the gate.</summary>
    public void Leave()
    {
        this.Halt();
        this._corrections.Reset();
    }

    /// <summary>Forgets that the client walked before it had a map.</summary>
    public void ForgetEarlyWalk() => Volatile.Write(ref this._clientIsElsewhere, 0);

    /// <summary>Puts the client to the position of the server, if it walked while the map changed.</summary>
    /// <returns>The task.</returns>
    public ValueTask ResynchronizeAfterMapChangeAsync()
        => Interlocked.Exchange(ref this._clientIsElsewhere, 0) != 0 ? this.ShowPositionAsync() : default;

    /// <inheritdoc />
    public void TakeStep(WalkingStep step)
    {
        this._player.Position = step.To;
        this._player.Rotation = step.Direction;
    }

    /// <inheritdoc />
    public TimeSpan GetStepDelay(WalkingStep step) => this.GetStepDelay(step.From, step);

    /// <inheritdoc />
    public async ValueTask OnStepPerformedAsync(WalkingStep step, TimeSpan delay)
    {
        if (this._player.CurrentMap is { } map)
        {
            await map.UpdatePositionAsync(this._player).ConfigureAwait(false);
        }

        this._player.GameContext.PlugInManager.GetPlugInPoint<IWalkStepPlugIn>()?.WalkStepPerformed(this._player, step, delay);
    }

    /// <inheritdoc />
    public void OnWalkFailed(Exception exception) => this._player.Logger.LogError(exception, "The walk of a player failed.");

    /// <inheritdoc />
    public void Dispose() => this._walker.Dispose();

    private double GetLagOffset() => StepDelays.GetLagOffset(this._walker.TimeSinceLastStep ?? TimeSpan.Zero, this.GetStepDelay(this._player.Position, null));

    private TimeSpan GetStepDelay(Point from, WalkingStep? step)
    {
        var attributes = this._player.Attributes;
        var speed = attributes is null
            ? default
            : new WalkingSpeed(attributes[Stats.MovementSpeed], attributes[Stats.MovementSpeedUnderwater], attributes[Stats.MovementSpeedFactor], attributes[Stats.IsUnderwater] > 0);
        return StepDelays.ForPlayer(speed, this._player.CurrentMap?.Terrain.SafezoneMap[from.X, from.Y] is true, step);
    }

    private async ValueTask<bool> IsAllowedAsync(Point target, ReadOnlyMemory<WalkingStep> steps)
    {
        if (this._player.GameContext.PlugInManager.GetPlugInPoint<IWalkRequestValidationPlugIn>() is not { } plugIn)
        {
            return true;
        }

        var args = new CancelEventArgs();
        await plugIn.ValidateWalkRequestAsync(this._player, target, steps, args).ConfigureAwait(false);
        return !args.Cancel;
    }

    /// <summary>Ends the walk, also one which is prepared, but not started yet.</summary>
    private void Halt() => this._walker.Prepare(default, default);

    private WalkingStep? Correct(Point client)
    {
        var from = this._player.Position;
        return this._corrections.TryForgive(from, client, this.GetStepDelay(from, null)) ? null : new(from, client, Direction.Undefined);
    }

    private void Charge(WalkingStep? step)
    {
        if (step is { } charged)
        {
            var delay = this.GetStepDelay(charged.From, null);
            this._player.GameContext.PlugInManager.GetPlugInPoint<IWalkStepPlugIn>()?.WalkStepPerformed(this._player, charged, delay);
        }
    }

    private async ValueTask RejectAsync()
    {
        lock (this._gate)
        {
            this.Halt();
            this._corrections.Reset();
        }

        if (this._player.GameContext.PlugInManager.GetPlugInPoint<IMovementStateResetPlugIn>() is { } plugIn)
        {
            await plugIn.ResetMovementStateAsync(this._player).ConfigureAwait(false);
        }

        await this.ShowPositionAsync().ConfigureAwait(false);
    }

    private ValueTask HoldAsync()
    {
        lock (this._gate)
        {
            this.Halt();
        }

        return this.ShowPositionAsync();
    }

    private ValueTask ShowPositionAsync() => this._player.InvokeViewPlugInAsync<IObjectMovedPlugIn>(x => x.ObjectMovedAsync(this._player, MoveType.Instant));
}

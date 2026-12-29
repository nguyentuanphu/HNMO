// <copyright file="PlayerMovement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.SpeedChecks;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;

/// <summary>Moves a player, and compares what the client says with what the server knows.</summary>
/// <remarks>
/// The gate is held while a move is decided, so that no warp comes in between, but not while it's shown. A step of the walk
/// doesn't take it: whoever moves the player ends the walk first.
/// </remarks>
internal sealed class PlayerMovement : IWalkerSubject, IDisposable
{
    private readonly Player _player;
    private readonly Lock _gate;
    private readonly Walker _walker;
    private readonly PositionCorrections _corrections;
    private readonly PositionResyncThrottle _outOfRangeResync;
    private readonly ConcurrentQueue<(AreaChange Change, WalkingStep Step)> _steps = [];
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
        this._outOfRangeResync = new(clock);
    }

    /// <summary>Gets the end of the current walk.</summary>
    public Point WalkTarget => this._walker.WalkTarget;

    /// <summary>Gets a value indicating whether the player walks.</summary>
    public bool IsWalking => this._walker.IsWalking;

    /// <summary>Gets the steps of the current walk, the last one first.</summary>
    public IReadOnlyList<WalkingStep> Steps => this._walker.Steps;

    /// <inheritdoc />
    bool IWalkerSubject.IsActive => this._player is { IsAlive: true, IsTeleporting: false, CurrentMap: not null };

    /// <summary>Gets a value indicating whether the client may move the player. Unconfirmed: the dead are held like the frozen.</summary>
    private bool CanMove => this._player is { IsAlive: true, Attributes: { } attributes }
        && !(attributes[Stats.IsFrozen] > 0 || attributes[Stats.IsStunned] > 0 || attributes[Stats.IsAsleep] > 0);

    /// <summary>Walks as the client wants. The first step begins where the client is.</summary>
    /// <param name="target">The end of the walk.</param>
    /// <param name="steps">The steps.</param>
    /// <returns>The task.</returns>
    public async ValueTask WalkToAsync(Point target, ReadOnlyMemory<WalkingStep> steps)
    {
        if (this._player.CurrentMap is not { } map)
        {
            await this.RememberElsewhereAsync().ConfigureAwait(false);
            return;
        }

        if (!this.CanMove)
        {
            await this.HoldAsync().ConfigureAwait(false);
            return;
        }

        // Unconfirmed: what a plug-in refuses, and a walk with too many steps, is answered in the same way as a blocked first step.
        if (steps.IsEmpty || steps.Length > Walker.MaximumSteps || !await this.IsAllowedAsync(target, steps).ConfigureAwait(false) || WalkRules.CutAtObstacle(map.Terrain, steps) is not { IsEmpty: false } free)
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
        AreaChange? shown = null;
        var isMapChanged = false;
        lock (this._gate)
        {
            isMapChanged = this._player.CurrentMap != map;
            var client = free.Span[0].From;
            var isOnWalk = this.IsWalking && this._walker.IsPointOfWalk(client);

            // Unconfirmed: the largest offset is a setting, which is always the default here.
            var largestOffset = StepDelays.GetWalkStartOffset(isOnWalk ? this.GetLagOffset() : null);
            if (!isMapChanged)
            {
                this.Halt();
                if (WalkRules.CanStartAt(map.Terrain, this._player.Position, client, largestOffset)
                    && this._player.TryWhileAlive(() => charged = this.MoveTo(client)))
                {
                    ticket = this._walker.Prepare(target, free);

                    // Unconfirmed: the others are told once, at the start. The client already shows its own walk.
                    shown = map.QueueMove(this._player, null, MoveType.Walk, MoveNotice.OnlyOthers);
                }
            }
        }

        if (isMapChanged)
        {
            await this.RememberElsewhereAsync().ConfigureAwait(false);
            return;
        }

        if (shown is null)
        {
            await this.RejectAsync().ConfigureAwait(false);
            return;
        }

        this.Charge(charged);
        this._outOfRangeResync.Reset();
        await GameMap.ShowAsync(shown).ConfigureAwait(false);
        this._walker.Start(ticket);
    }

    /// <summary>Stops where the client says, if that's possible.</summary>
    /// <param name="stopPoint">The position of the client.</param>
    /// <returns>The task.</returns>
    public async ValueTask StopWalkAtAsync(Point stopPoint)
    {
        WalkingStep? charged = null;
        AreaChange? shown;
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

            if (verdict == StopVerdict.TakeOver && !this._player.TryWhileAlive(() => charged = this.MoveTo(stopPoint)))
            {
                verdict = StopVerdict.CorrectClient;
            }

            switch (verdict)
            {
                case StopVerdict.TakeOver:
                    shown = map.QueueMove(this._player, null, MoveType.Instant, MoveNotice.OnlyOthers);
                    break;
                case StopVerdict.CorrectClient:
                    shown = map.QueueMove(this._player, null, MoveType.Instant, MoveNotice.Everybody);
                    break;
                default:
                    return;
            }
        }

        this.Charge(charged);
        await GameMap.ShowAsync(shown).ConfigureAwait(false);
    }

    /// <summary>Puts the player to another place of the map.</summary>
    /// <param name="target">The place.</param>
    /// <returns>The task.</returns>
    public async ValueTask MoveAsync(Point target)
    {
        AreaChange? shown;
        lock (this._gate)
        {
            if (this._player.CurrentMap is not { } map)
            {
                return;
            }

            this.Halt();
            this._corrections.Reset();
            this._outOfRangeResync.Reset();
            shown = map.QueueMove(this._player, target, MoveType.Instant, MoveNotice.Everybody);
        }

        await GameMap.ShowAsync(shown).ConfigureAwait(false);
    }

    /// <summary>Puts the player to another place in an instant. The others see it disappear and appear.</summary>
    /// <param name="target">The place.</param>
    /// <returns>The task.</returns>
    public async ValueTask TeleportAsync(Point target)
    {
        AreaChange? shown;
        lock (this._gate)
        {
            if (this._player.CurrentMap is not { } map || !this.CanMove)
            {
                return;
            }

            this.Halt();
            this._corrections.Reset();
            this._outOfRangeResync.Reset();
            this._player.IsTeleporting = true;
            shown = map.QueueMove(this._player, target, MoveType.Teleport, MoveNotice.OnlyOthers);
        }

        try
        {
            await GameMap.ShowAsync(shown).ConfigureAwait(false);
            await this._player.InvokeViewPlugInAsync<ITeleportPlugIn>(x => x.ShowTeleportedAsync()).ConfigureAwait(false);
        }
        finally
        {
            this._player.IsTeleporting = false;
        }
    }

    /// <summary>Puts the player to another place, because the client asks for it. That's only possible while a developer debugs the server; otherwise the client is put back.</summary>
    /// <param name="target">The place.</param>
    /// <returns>The task.</returns>
    public ValueTask MoveByClientRequestAsync(Point target)
        => this._player.CurrentMap is null ? default : Debugger.IsAttached && this.CanMove ? this.MoveAsync(target) : this.HoldAsync();

    /// <summary>Ends the walk for a change of the map. The caller holds the gate.</summary>
    public void Leave()
    {
        this.Halt();
        this._corrections.Reset();
        this._outOfRangeResync.Reset();
    }

    /// <summary>Ends the walk at the death.</summary>
    public void Die() => this.Halt();

    /// <summary>Forgets that the client walked before it had a map.</summary>
    public void ForgetEarlyWalk() => Volatile.Write(ref this._clientIsElsewhere, 0);

    /// <summary>Puts the client to the position of the server, if it walked while the map changed.</summary>
    /// <returns>The task.</returns>
    public ValueTask ResynchronizeAfterMapChangeAsync()
        => Interlocked.Exchange(ref this._clientIsElsewhere, 0) != 0 ? this.ShowPositionAsync() : default;

    /// <summary>Resynchronizes the client's view of the player position after an out-of-range skill attempt, throttled to 1/s per move.</summary>
    /// <returns>The task.</returns>
    public ValueTask ResynchronizeOutOfRangeAsync()
        => this._player.CurrentMap is not null && this._outOfRangeResync.TryAcquire() ? this.ShowPositionAsync() : default;

    /// <inheritdoc />
    public void TakeStep(WalkingStep step)
    {
        // No step follows after the death, and others see both in this order.
        if (this._player.CurrentMap?.QueueStep(this._player, MoveNotice.Nobody, () => this._player.TryWhileAlive(() =>
            {
                this._player.Position = step.To;
                this._player.Rotation = step.Direction;
            })) is { } change)
        {
            this._steps.Enqueue((change, step));
        }
    }

    /// <inheritdoc />
    public TimeSpan GetStepDelay(WalkingStep step) => this.GetStepDelay(step.From, step);

    /// <inheritdoc />
    public async ValueTask OnStepPerformedAsync(WalkingStep step, TimeSpan delay)
    {
        // More than one can wait, if showing the last one took a while.
        while (this._steps.TryDequeue(out var performed))
        {
            this._outOfRangeResync.Reset();
            await performed.Change.ShowAsync().ConfigureAwait(false);
            this._player.GameContext.PlugInManager.GetPlugInPoint<IWalkStepPlugIn>()?.WalkStepPerformed(this._player, performed.Step, delay);
        }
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
        if (!await CheatChecks.IsAllowedAsync(this._player, (x, e) => x.WalkCheatCheckAsync(this._player, steps, e), SpeedHackViolationSeverity.Soft).ConfigureAwait(false))
        {
            return false;
        }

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

    /// <summary>Puts the player where its client is.</summary>
    /// <returns>The step to charge for it; <c>null</c> if it's forgiven.</returns>
    private WalkingStep? MoveTo(Point client)
    {
        var from = this._player.Position;
        this._player.Position = client;
        return this._corrections.TryForgive(from, client, this.GetStepDelay(from, null)) ? null : new(from, client, Direction.Undefined);
    }

    private void Charge(WalkingStep? step)
    {
        if (step is { } charged)
        {
            // Missing: the spec names a time of the last change of the position here, but nothing which uses it.
            var delay = this.GetStepDelay(charged.From, null);
            this._player.GameContext.PlugInManager.GetPlugInPoint<IWalkStepPlugIn>()?.WalkStepPerformed(this._player, charged, delay);
        }
    }

    /// <summary>The client walked where the player isn't any more. It's put back when it's on the new map.</summary>
    private async ValueTask RememberElsewhereAsync()
    {
        Volatile.Write(ref this._clientIsElsewhere, 1);
        if (this._player.CurrentMap is not null)
        {
            await this.ResynchronizeAfterMapChangeAsync().ConfigureAwait(false);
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

        if (this._player.GameContext.PlugInManager.GetPlugInPoint<ISpeedHackCheatCheckPlugIn>() is { } check)
        {
            await check.ResetMovementStateAsync(this._player).ConfigureAwait(false);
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

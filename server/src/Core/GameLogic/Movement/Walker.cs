// <copyright file="Walker.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Diagnostics;
using System.Threading;
using HNMO.Pathfinding;

/// <summary>
/// Moves an object along a path, step by step. A step takes effect at once; then the walker waits for its time.
/// </summary>
public sealed class Walker : IDisposable
{
    /// <summary>The largest number of steps of a walk.</summary>
    public const int MaximumSteps = 16;

    private readonly object _sync = new();
    private readonly IWalkerSubject _subject;
    private readonly bool _isPaced;
    private readonly IClock _clock;
    private Walk? _walk;
    private long _lastNumber;
    private long? _lastStepAt;
    private bool _isDisposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="Walker"/> class.
    /// </summary>
    /// <param name="subject">The object to move.</param>
    /// <param name="isPaced">
    /// Whether the first step of a walk keeps the distance to the last step of the walk before, as for players.
    /// </param>
    /// <param name="clock">The clock; by default the one of the operating system.</param>
    public Walker(IWalkerSubject subject, bool isPaced, IClock? clock = null)
    {
        this._subject = subject;
        this._isPaced = isPaced;
        this._clock = clock ?? SystemClock.Instance;
    }

    /// <summary>Gets the target of the walk. Without a walk it is the default point.</summary>
    public Point WalkTarget
    {
        get
        {
            lock (this._sync)
            {
                return this._walk?.Target ?? default;
            }
        }
    }

    /// <summary>Gets a value indicating whether there is a walk. A walk to the default point doesn't count.</summary>
    public bool IsWalking => this.WalkTarget != default;

    /// <summary>Gets all steps of the walk, also those which are done. The last step comes first.</summary>
    public IReadOnlyList<WalkingStep> Steps
    {
        get
        {
            lock (this._sync)
            {
                return this._walk?.Steps.Reverse().ToArray() ?? [];
            }
        }
    }

    /// <summary>Gets the time since the last step of any walk, or <c>null</c> if there was none.</summary>
    public TimeSpan? TimeSinceLastStep
    {
        get
        {
            lock (this._sync)
            {
                return this._lastStepAt is { } time ? this.GetElapsedSince(time) : null;
            }
        }
    }

    /// <summary>Replaces the walk by a new one, which begins with <see cref="Start"/>.</summary>
    /// <param name="target">The target.</param>
    /// <param name="steps">The steps, at most <see cref="MaximumSteps"/>.</param>
    /// <returns>The ticket for the start; the default value if the walker is disposed.</returns>
    public WalkTicket Prepare(Point target, ReadOnlyMemory<WalkingStep> steps)
    {
        lock (this._sync)
        {
            if (this._isDisposed)
            {
                return default;
            }

            if (steps.Length > MaximumSteps)
            {
                throw new ArgumentException($"A walk has at most {MaximumSteps} steps.", nameof(steps));
            }

            this._walk?.Cancel();
            this._walk = new Walk(++this._lastNumber, target, steps.ToArray());
            return new WalkTicket(this._lastNumber);
        }
    }

    /// <summary>Begins a prepared walk, unless a newer one was prepared.</summary>
    /// <param name="ticket">The ticket of the walk.</param>
    public void Start(WalkTicket ticket)
    {
        Walk walk;
        lock (this._sync)
        {
            if (this._walk is not { IsStarted: false } prepared || prepared.Number != ticket.Number)
            {
                return;
            }

            walk = prepared;
            walk.IsStarted = true;
        }

        _ = this.RunAsync(walk);
    }

    /// <summary>Ends the running walk. A walk which is only prepared still starts.</summary>
    public void Stop()
    {
        lock (this._sync)
        {
            if (this._walk is { IsStarted: true } walk)
            {
                this.End(walk);
            }
        }
    }

    /// <summary>Determines whether a tile belongs to the walk, including its start and the tiles already passed.</summary>
    /// <param name="point">The tile.</param>
    /// <returns><c>true</c> if it belongs to the walk.</returns>
    public bool IsPointOfWalk(Point point)
    {
        lock (this._sync)
        {
            return this._walk is { } walk && (walk.Target == point || walk.Steps.Any(step => step.From == point || step.To == point));
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (this._sync)
        {
            this._isDisposed = true;
            this._walk?.Cancel();
            this._walk = null;
        }
    }

    private async Task RunAsync(Walk walk)
    {
        try
        {
            await this.WaitForFirstStepAsync(walk).ConfigureAwait(false);
            await this.TakeStepsAsync(walk).ConfigureAwait(false);
            this.End(walk);
        }
        catch (OperationCanceledException exception) when (exception.CancellationToken == walk.Cancellation)
        {
            // The walk was replaced or stopped, so it has already ended.
        }
        catch (Exception exception)
        {
            this.End(walk);
            this._subject.OnWalkFailed(exception);
        }
    }

    private async Task WaitForFirstStepAsync(Walk walk)
    {
        if (this._isPaced && walk.Steps.Length > 0 && this.TimeSinceLastStep is { } sinceLastStep)
        {
            var wait = StepDelays.GetRemaining(sinceLastStep, this._subject.GetStepDelay(walk.Steps[0]));
            if (wait > TimeSpan.Zero)
            {
                await this._clock.Delay(wait, walk.Cancellation).ConfigureAwait(false);
            }
        }
    }

    private async Task TakeStepsAsync(Walk walk)
    {
        var lateness = TimeSpan.Zero;
        foreach (var step in walk.Steps)
        {
            var begin = this._clock.GetTimestamp();
            if (!this.TryTakeStep(walk, step))
            {
                return;
            }

            var delay = this._subject.GetStepDelay(step);
            await this._subject.OnStepPerformedAsync(step, delay).ConfigureAwait(false);

            var wait = delay - lateness;
            if (wait > TimeSpan.Zero)
            {
                // A stop doesn't end this wait. The next step isn't taken then.
                await this._clock.Delay(wait).ConfigureAwait(false);
                lateness = this.GetElapsedSince(begin) - delay;
            }
            else
            {
                lateness -= delay;
            }
        }
    }

    private bool TryTakeStep(Walk walk, WalkingStep step)
    {
        // The lock guarantees that no step follows after another walk or a stop.
        lock (this._sync)
        {
            // The walk is compared last, because the subject may end it when it is asked.
            if (!this._subject.IsActive || this._walk != walk)
            {
                return false;
            }

            this._subject.TakeStep(step);
            this._lastStepAt = this._clock.GetTimestamp();
            return true;
        }
    }

    private void End(Walk walk)
    {
        lock (this._sync)
        {
            walk.Cancel();
            if (this._walk == walk)
            {
                this._walk = null;
            }
        }
    }

    private TimeSpan GetElapsedSince(long timestamp) => Stopwatch.GetElapsedTime(timestamp, this._clock.GetTimestamp());

    /// <summary>
    /// A path with its target.
    /// </summary>
    private sealed class Walk(long number, Point target, WalkingStep[] steps)
    {
        private readonly CancellationTokenSource _cancellation = new();

        public long Number { get; } = number;

        public Point Target { get; } = target;

        public WalkingStep[] Steps { get; } = steps;

        public bool IsStarted { get; set; }

        public CancellationToken Cancellation => this._cancellation.Token;

        public void Cancel() => this._cancellation.Cancel();
    }
}

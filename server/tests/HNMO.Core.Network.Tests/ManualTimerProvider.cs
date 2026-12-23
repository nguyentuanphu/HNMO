// <copyright file="ManualTimerProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Network.Tests;

using System.Threading;

/// <summary>A time which only goes on when a test says so. Its timers fire inside of <see cref="Advance"/>.</summary>
internal sealed class ManualTimerProvider : TimeProvider
{
    private readonly Lock _lock = new();
    private readonly List<ManualTimer> _timers = [];
    private TimeSpan _now;

    /// <summary>Gets the number of timers which will still fire.</summary>
    public int RunningTimers
    {
        get
        {
            lock (this._lock)
            {
                return this._timers.Count;
            }
        }
    }

    /// <inheritdoc />
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <inheritdoc />
    public override long GetTimestamp()
    {
        lock (this._lock)
        {
            return this._now.Ticks;
        }
    }

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddTicks(this.GetTimestamp());

    /// <inheritdoc />
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, () => callback(state));
        timer.Change(dueTime, period);
        return timer;
    }

    /// <summary>Lets time go by, and fires what is due in between, in its order.</summary>
    /// <param name="seconds">The time.</param>
    public void Advance(double seconds)
    {
        TimeSpan end;
        lock (this._lock)
        {
            end = this._now + TimeSpan.FromSeconds(seconds);
        }

        while (this.TakeNext(end) is { } timer)
        {
            timer.Fire();
        }
    }

    private ManualTimer? TakeNext(TimeSpan end)
    {
        lock (this._lock)
        {
            if (this._timers.Where(x => x.Due <= end).MinBy(x => x.Due) is not { } next)
            {
                this._now = end;
                return null;
            }

            this._now = next.Due;
            next.Due += next.Period;
            if (next.Period <= TimeSpan.Zero)
            {
                this._timers.Remove(next);
            }

            return next;
        }
    }

    private sealed class ManualTimer(ManualTimerProvider owner, Action fire) : ITimer
    {
        public TimeSpan Due { get; set; }

        public TimeSpan Period { get; private set; }

        public void Fire() => fire();

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (owner._lock)
            {
                owner._timers.Remove(this);
                if (dueTime >= TimeSpan.Zero)
                {
                    (this.Due, this.Period) = (owner._now + dueTime, period);
                    owner._timers.Add(this);
                }
            }

            return true;
        }

        public void Dispose() => this.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        public ValueTask DisposeAsync()
        {
            this.Dispose();
            return default;
        }
    }
}

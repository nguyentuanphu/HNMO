// <copyright file="ManualClock.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Diagnostics;
using System.Threading;

/// <summary>
/// A clock which only moves when a test says so. Delays end within <see cref="Advance"/>.
/// </summary>
internal sealed class ManualClock : IClock
{
    private static readonly DateTime Beginning = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private readonly System.Threading.Lock _lock = new();
    private readonly List<(DateTime End, TaskCompletionSource Source)> _delays = [];

    private DateTime _now = Beginning;

    /// <summary>Gets or sets a difference of the wall clock, as if somebody had set it. Delays and timestamps ignore it.</summary>
    public TimeSpan Shift { get; set; }

    /// <summary>Gets or sets what happens once when somebody measures the time.</summary>
    public Action? OnTimestamp { get; set; }

    public DateTime UtcNow => this._now + this.Shift;

    /// <summary>Gets the lengths of all delays so far, in milliseconds.</summary>
    public List<double> Delays { get; } = [];

    public int RunningDelays
    {
        get
        {
            lock (this._lock)
            {
                return this._delays.Count(delay => !delay.Source.Task.IsCompleted);
            }
        }
    }

    public bool IsWaiting(double milliseconds)
    {
        lock (this._lock)
        {
            return this._delays.Exists(delay => delay.End == this._now.AddMilliseconds(milliseconds) && !delay.Source.Task.IsCompleted);
        }
    }

    public void Advance(double milliseconds)
    {
        List<(DateTime End, TaskCompletionSource Source)> over;
        lock (this._lock)
        {
            this._now = this._now.AddMilliseconds(milliseconds);
            over = [.. this._delays.Where(delay => delay.End <= this._now).OrderBy(delay => delay.End)];
            over.ForEach(delay => this._delays.Remove(delay));
        }

        over.ForEach(delay => delay.Source.TrySetResult());
    }

    public long GetTimestamp()
    {
        var action = this.OnTimestamp;
        this.OnTimestamp = null;
        action?.Invoke();
        return (this._now - Beginning).Ticks * (Stopwatch.Frequency / TimeSpan.TicksPerSecond);
    }

    public Task Delay(TimeSpan delay, CancellationToken cancellationToken = default)
    {
        if (delay <= TimeSpan.Zero)
        {
            lock (this._lock)
            {
                this.Delays.Add(delay.TotalMilliseconds);
            }

            return cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;
        }

        var source = new TaskCompletionSource();
        lock (this._lock)
        {
            this.Delays.Add(delay.TotalMilliseconds);
            this._delays.Add((this._now + delay, source));
        }

        cancellationToken.Register(() => source.TrySetCanceled(cancellationToken));
        return source.Task;
    }
}

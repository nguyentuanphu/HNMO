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
    private readonly List<(DateTime End, TaskCompletionSource Source)> _delays = [];

    private DateTime _now = Beginning;

    /// <summary>Gets or sets a difference of the wall clock, as if somebody had set it. Delays and timestamps ignore it.</summary>
    public TimeSpan Shift { get; set; }

    public DateTime UtcNow => this._now + this.Shift;

    /// <summary>Gets the lengths of all delays so far, in milliseconds.</summary>
    public List<double> Delays { get; } = [];

    public int RunningDelays => this._delays.Count(delay => !delay.Source.Task.IsCompleted);

    public void Advance(double milliseconds)
    {
        this._now = this._now.AddMilliseconds(milliseconds);
        foreach (var delay in this._delays.Where(delay => delay.End <= this._now).OrderBy(delay => delay.End).ToList())
        {
            this._delays.Remove(delay);
            delay.Source.TrySetResult();
        }
    }

    public long GetTimestamp() => (this._now - Beginning).Ticks * (Stopwatch.Frequency / TimeSpan.TicksPerSecond);

    public Task Delay(TimeSpan delay, CancellationToken cancellationToken = default)
    {
        this.Delays.Add(delay.TotalMilliseconds);
        var source = new TaskCompletionSource();
        cancellationToken.Register(() => source.TrySetCanceled(cancellationToken));
        this._delays.Add((this._now + delay, source));
        return source.Task;
    }
}

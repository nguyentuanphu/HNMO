// <copyright file="JumpingTime.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Threading;

/// <summary>A clock which jumps to the end of each waiting time at once.</summary>
internal sealed class JumpingTime : TimeProvider
{
    private long _now;

    /// <summary>Gets the time since the start.</summary>
    public TimeSpan Now => new(Interlocked.Read(ref this._now));

    /// <inheritdoc />
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <inheritdoc />
    public override long GetTimestamp() => Interlocked.Read(ref this._now);

    /// <inheritdoc />
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (dueTime < TimeSpan.Zero)
        {
            return TimeProvider.System.CreateTimer(callback, state, dueTime, period);
        }

        Interlocked.Add(ref this._now, dueTime.Ticks);
        return TimeProvider.System.CreateTimer(callback, state, TimeSpan.Zero, period);
    }
}

// <copyright file="BotTestClock.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using System.Threading;

/// <summary>
/// The clock the bots of a test run plan with: it runs as many times faster as the run itself, so that a trip to the shop
/// or a change of the map comes after the same amount of play as at normal speed.
/// </summary>
internal sealed class BotTestClock : TimeProvider
{
    /// <summary>The shortest time between two shots of a timer.</summary>
    internal static readonly TimeSpan MinimumPeriod = TimeSpan.FromMilliseconds(5);

    private readonly int _speed;
    private readonly DateTimeOffset _start = DateTimeOffset.UtcNow;
    private readonly long _startTimestamp = System.GetTimestamp();

    /// <summary>
    /// Initializes a new instance of the <see cref="BotTestClock"/> class.
    /// </summary>
    /// <param name="speed">How many times faster it runs.</param>
    public BotTestClock(int speed)
    {
        this._speed = Math.Max(1, speed);
    }

    /// <summary>
    /// Shortens a time by the speed of a run.
    /// </summary>
    /// <param name="normal">The normal time.</param>
    /// <param name="speed">How many times faster the run is.</param>
    /// <returns>The time to use, never shorter than <see cref="MinimumPeriod"/>.</returns>
    public static TimeSpan Shorten(TimeSpan normal, int speed)
    {
        if (speed <= 1 || normal <= MinimumPeriod)
        {
            return normal;
        }

        var shortened = normal / speed;
        return shortened < MinimumPeriod ? MinimumPeriod : shortened;
    }

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => this._start + (System.GetElapsedTime(this._startTimestamp) * this._speed);

    /// <inheritdoc />
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        => System.CreateTimer(callback, state, Shorten(dueTime, this._speed), Shorten(period, this._speed));
}

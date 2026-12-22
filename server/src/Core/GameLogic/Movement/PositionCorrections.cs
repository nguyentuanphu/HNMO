// <copyright file="PositionCorrections.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Diagnostics;
using HNMO.Pathfinding;

/// <summary>
/// Forgives small differences between the position of a client and the server, so that they don't count as speeding.
/// The forgiven distance is limited and recovers with half of the walking speed. It isn't thread-safe.
/// </summary>
public sealed class PositionCorrections
{
    private const double LargestCorrection = 1.5;
    private const double Capacity = 3.0;
    private const double RecoveredTilesPerStep = 0.5;

    private readonly IClock _clock;
    private long _lastCorrectionAt;

    /// <summary>
    /// Initializes a new instance of the <see cref="PositionCorrections"/> class.
    /// </summary>
    /// <param name="clock">The clock; by default the one of the operating system.</param>
    public PositionCorrections(IClock? clock = null)
    {
        this._clock = clock ?? SystemClock.Instance;
        this._lastCorrectionAt = this._clock.GetTimestamp();
    }

    /// <summary>Gets the forgiven distance which has not recovered yet, in tiles.</summary>
    public double Forgiven { get; private set; }

    /// <summary>Forgives a correction if it is small and enough distance is left.</summary>
    /// <param name="from">The position of the server.</param>
    /// <param name="to">The position of the client.</param>
    /// <param name="stepDelay">The time which a step takes.</param>
    /// <returns><c>false</c> if the speed check has to count the correction as a step.</returns>
    public bool TryForgive(Point from, Point to, TimeSpan stepDelay)
    {
        if (from == to)
        {
            return true;
        }

        var distance = from.EuclideanDistanceTo(to);
        if (distance > LargestCorrection)
        {
            return false;
        }

        var now = this._clock.GetTimestamp();
        var recovered = StepDelays.CountSteps(Stopwatch.GetElapsedTime(this._lastCorrectionAt, now), stepDelay) * RecoveredTilesPerStep;
        this._lastCorrectionAt = now;
        this.Forgiven = Math.Max(0.0, this.Forgiven - recovered);
        if (this.Forgiven + distance > Capacity)
        {
            return false;
        }

        this.Forgiven += distance;
        return true;
    }

    /// <summary>Forgets the forgiven distance, because the player was moved instantly.</summary>
    public void Reset()
    {
        this.Forgiven = 0.0;
        this._lastCorrectionAt = this._clock.GetTimestamp();
    }
}

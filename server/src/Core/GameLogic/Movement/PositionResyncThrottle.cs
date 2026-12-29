// <copyright file="PositionResyncThrottle.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Diagnostics;
using System.Threading;

/// <summary>Throttles out-of-range skill position resyncs to at most once per second, resetting when the player moves.</summary>
public sealed class PositionResyncThrottle
{
    /// <summary>The minimum delay between consecutive resyncs without movement.</summary>
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(1);

    private readonly IClock _clock;
    private readonly Lock _gate = new();
    private bool _hasResynced;
    private long _lastResyncTimestamp;

    /// <summary>Initializes a new instance of the <see cref="PositionResyncThrottle"/> class.</summary>
    /// <param name="clock">The clock; defaults to <see cref="SystemClock.Instance"/>.</param>
    public PositionResyncThrottle(IClock? clock = null)
    {
        this._clock = clock ?? SystemClock.Instance;
    }

    /// <summary>Tries to permit a position resync now.</summary>
    /// <returns><c>true</c> if a resync is allowed now; <c>false</c> if throttled.</returns>
    public bool TryAcquire()
    {
        lock (this._gate)
        {
            var now = this._clock.GetTimestamp();
            if (this._hasResynced && Stopwatch.GetElapsedTime(this._lastResyncTimestamp, now) < MinimumInterval)
            {
                return false;
            }

            this._hasResynced = true;
            this._lastResyncTimestamp = now;
            return true;
        }
    }

    /// <summary>Resets the throttle because the player moved, teleported, or changed maps.</summary>
    public void Reset()
    {
        lock (this._gate)
        {
            this._hasResynced = false;
            this._lastResyncTimestamp = 0;
        }
    }
}

// <copyright file="LorenDeepEventState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.S6Events;

using System.Threading;

/// <summary>Thread-safe runtime state machine for the Loren Deep event.</summary>
public sealed class LorenDeepEventState
{
    private readonly Lock _lock = new();
    private bool _isActive;
    private bool _isSpecialRaid;
    private DateTime? _startedAtUtc;
    private DateTime? _endsAtUtc;

    /// <summary>Gets a value indicating whether Loren Deep is currently active.</summary>
    public bool IsActive
    {
        get
        {
            lock (this._lock)
            {
                return this._isActive;
            }
        }
    }

    /// <summary>Gets a value indicating whether the active run selected the special raid wave.</summary>
    public bool IsSpecialRaid
    {
        get
        {
            lock (this._lock)
            {
                return this._isSpecialRaid;
            }
        }
    }

    /// <summary>Starts Loren Deep selecting common assault vs special raid by configured weights.</summary>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <param name="duration">Event duration.</param>
    /// <param name="commonWeight">Weight for common assault.</param>
    /// <param name="specialWeight">Weight for special raid.</param>
    /// <param name="random">Random source.</param>
    /// <returns><c>true</c> if started.</returns>
    public bool TryStart(DateTime utcNow, TimeSpan duration, int commonWeight, int specialWeight, IRandomizer random)
    {
        lock (this._lock)
        {
            if (this._isActive)
            {
                return false;
            }

            var cWeight = Math.Max(0, commonWeight);
            var sWeight = Math.Max(0, specialWeight);
            var total = cWeight + sWeight;
            this._isSpecialRaid = total > 0 && random.NextInt(0, total) >= cWeight;
            this._isActive = true;
            this._startedAtUtc = utcNow;
            this._endsAtUtc = utcNow + duration;
            return true;
        }
    }

    /// <summary>Stops the active Loren Deep run.</summary>
    /// <returns><c>true</c> if a running event was stopped.</returns>
    public bool Stop()
    {
        lock (this._lock)
        {
            if (!this._isActive)
            {
                return false;
            }

            this._isActive = false;
            return true;
        }
    }
}

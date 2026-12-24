// <copyright file="ClientClock.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SpeedChecks;

/// <summary>Compares the clock of a client with the one of the server.</summary>
public static class ClientClock
{
    private const uint LongestTime = 3_600_000;

    /// <summary>Compares the time between two reports.</summary>
    /// <param name="previous">The time of the client at the last report, in milliseconds.</param>
    /// <param name="current">The time of the client now.</param>
    /// <param name="serverElapsed">How many milliseconds are over on the server.</param>
    /// <param name="tolerance">How many milliseconds the client may be ahead.</param>
    /// <returns>The time of the client between the reports, whether its clock has begun again, and whether it's ahead.</returns>
    public static (uint Elapsed, bool IsReset, bool IsAhead) Compare(uint previous, uint current, double serverElapsed, int tolerance)
    {
        // It goes on with 0 after the highest number.
        var elapsed = unchecked(current - previous);
        var isReset = elapsed > LongestTime;
        return (elapsed, isReset, !isReset && elapsed > serverElapsed + Math.Max(0, tolerance));
    }
}

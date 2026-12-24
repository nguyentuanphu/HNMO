// <copyright file="CastleSiegeCrown.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

/// <summary>Counts for how long the crown has been held.</summary>
/// <remarks>All attempts of all attacking sides share the time.</remarks>
public sealed class CastleSiegeCrown
{
    /// <summary>The most which counts for a single step.</summary>
    public static readonly TimeSpan LongestStep = TimeSpan.FromSeconds(2);

    /// <summary>Gets the time so far.</summary>
    public TimeSpan AccumulatedTime { get; private set; }

    /// <summary>Counts a step of an attempt.</summary>
    /// <param name="elapsed">The time since the last step.</param>
    /// <param name="holdTimeSeconds">For how long the crown must be held.</param>
    /// <returns><c>true</c> if the crown is taken.</returns>
    public bool Hold(TimeSpan elapsed, int holdTimeSeconds)
    {
        this.AccumulatedTime += Limit(elapsed);
        return this.AccumulatedTime >= TimeSpan.FromSeconds(holdTimeSeconds);
    }

    /// <summary>Ends an attempt. At least one second is left for the next one.</summary>
    /// <param name="holdTimeSeconds">For how long the crown must be held.</param>
    public void Interrupt(int holdTimeSeconds)
    {
        var limit = TimeSpan.FromSeconds(Math.Max(holdTimeSeconds, 1) - 1);
        this.AccumulatedTime = this.AccumulatedTime < limit ? this.AccumulatedTime : limit;
    }

    /// <summary>Begins anew.</summary>
    public void Reset() => this.AccumulatedTime = TimeSpan.Zero;

    /// <summary>Limits a step.</summary>
    /// <param name="elapsed">The time since the last step.</param>
    /// <returns>The time which counts.</returns>
    internal static TimeSpan Limit(TimeSpan elapsed) => elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed > LongestStep ? LongestStep : elapsed;
}

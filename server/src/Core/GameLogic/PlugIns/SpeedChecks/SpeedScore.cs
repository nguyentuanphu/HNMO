// <copyright file="SpeedScore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SpeedChecks;

/// <summary>How often a player was too fast lately, and how often it was warned.</summary>
public sealed class SpeedScore
{
    private readonly Queue<DateTime> _warnings = [];
    private (DateTime Time, double Value) _score;
    private DateTime? _lastWarning;

    /// <summary>Gets what is left of a score after some time.</summary>
    /// <param name="score">The score.</param>
    /// <param name="elapsed">The time.</param>
    /// <param name="halfLife">After how many minutes the half is gone.</param>
    /// <returns>The rest.</returns>
    public static double Decay(double score, TimeSpan elapsed, double halfLife) => halfLife > 0 ? score * Math.Pow(0.5, elapsed.TotalMinutes / halfLife) : score;

    /// <summary>Adds something to the score.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="now">The present time.</param>
    /// <param name="weight">How much.</param>
    /// <returns>Whether it's too much now.</returns>
    public SpeedHackViolationSeverity Add(SpeedHackDetectConfiguration settings, DateTime now, double weight)
    {
        this._score = (now, Decay(this._score.Value, now - this._score.Time, settings.ViolationScoreHalfLifeMinutes) + weight);
        return this._score.Value >= settings.ViolationScoreRejectThreshold ? SpeedHackViolationSeverity.Reject : SpeedHackViolationSeverity.Soft;
    }

    /// <summary>Counts a warning, unless the last one was just before.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="now">The present time.</param>
    /// <returns>The number of warnings which aren't forgotten yet; <c>null</c> if this one doesn't count.</returns>
    public int? AddWarning(SpeedHackDetectConfiguration settings, DateTime now)
    {
        if (now - this._lastWarning < TimeSpan.FromSeconds(settings.AlertDebounceSeconds))
        {
            return null;
        }

        while (this._warnings.TryPeek(out var first) && now - first > TimeSpan.FromHours(settings.WarningHistoryHours))
        {
            this._warnings.Dequeue();
        }

        this._warnings.Enqueue(now);
        this._lastWarning = now;
        return this._warnings.Count;
    }
}

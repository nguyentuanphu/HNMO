// <copyright file="EngagementStoreState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

/// <summary>Root persisted state for daily quests, free-only pass, and weekly rankings.</summary>
public sealed class EngagementStoreState
{
    /// <summary>Gets or sets daily quest progress keyed by <c>{realm}:{season}:{dayKey}:{accountHash}</c>.</summary>
    public Dictionary<string, EngagementDailyQuestProgress> DailyProgress { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets season pass points keyed by <c>{realm}:{season}:{accountHash}</c>.</summary>
    public Dictionary<string, int> SeasonPoints { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets permanent free-pass claim markers keyed by <c>{realm}:{season}:{accountHash}:{tier}</c>.</summary>
    public HashSet<string> ClaimMarkers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets weekly ranking entries keyed by <c>{realm}:{category}:{weekKey}:{accountHash}</c>.</summary>
    public Dictionary<string, EngagementRankingEntry> RankingEntries { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets immutable weekly snapshots keyed by <c>{realm}:{category}:{weekKey}</c>.</summary>
    public Dictionary<string, EngagementWeeklySnapshot> Snapshots { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets per-realm last processed ISO week key to detect missed Sunday cutovers.</summary>
    public Dictionary<string, string> LastProcessedWeekByRealm { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

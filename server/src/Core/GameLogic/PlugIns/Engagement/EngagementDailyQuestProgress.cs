// <copyright file="EngagementDailyQuestProgress.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

/// <summary>Daily quest progress for one account on one host-local calendar day.</summary>
public sealed class EngagementDailyQuestProgress
{
    /// <summary>Gets or sets per-quest progress capped at each quest's target count.</summary>
    public Dictionary<string, int> CountsByQuestId { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets quest IDs already completed and credited points on this day.</summary>
    public HashSet<string> CompletedQuestIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

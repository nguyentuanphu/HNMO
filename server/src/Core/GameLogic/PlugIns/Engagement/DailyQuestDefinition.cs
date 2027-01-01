// <copyright file="DailyQuestDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

/// <summary>Host-configured daily quest definition.</summary>
public sealed class DailyQuestDefinition
{
    /// <summary>Gets or sets the unique quest identifier.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the non-empty English title.</summary>
    public string TitleEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the non-empty Vietnamese title.</summary>
    public string TitleVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the quest objective type.</summary>
    public EngagementQuestObjective Objective { get; set; }

    /// <summary>Gets or sets the required completion count (at least 1).</summary>
    public int TargetCount { get; set; } = 1;

    /// <summary>Gets or sets the season points granted once upon daily completion (non-negative).</summary>
    public int PointsReward { get; set; }

    /// <summary>Gets or sets a value indicating whether this quest is post-Classic and rejected in Classic mode.</summary>
    public bool PostClassic { get; set; }
}

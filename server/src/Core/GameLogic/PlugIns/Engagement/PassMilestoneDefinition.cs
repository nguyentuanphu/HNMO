// <copyright file="PassMilestoneDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Engagement;

/// <summary>Host-configured free-only milestone pass entry.</summary>
public sealed class PassMilestoneDefinition
{
    /// <summary>Gets or sets the milestone tier number (at least 1).</summary>
    public int Tier { get; set; } = 1;

    /// <summary>Gets or sets the required season points to claim this tier (non-negative).</summary>
    public int RequiredPoints { get; set; }

    /// <summary>Gets or sets the non-empty English title.</summary>
    public string TitleEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the non-empty Vietnamese title.</summary>
    public string TitleVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the non-empty bound gift-box reward.</summary>
    public EngagementRewardConfig Reward { get; set; } = new();

    /// <summary>Gets or sets a value indicating whether this milestone is post-Classic and rejected in Classic mode.</summary>
    public bool PostClassic { get; set; }
}

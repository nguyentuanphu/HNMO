// <copyright file="DifficultySnapshot.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Difficulty;

/// <summary>What a difficulty preset has replaced. It's stored with the settings, so it's still there after a restart.</summary>
public sealed class DifficultySnapshot
{
    /// <summary>Gets or sets a value indicating whether the difficulty was switched on.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Gets or sets the name of the earlier preset; empty, when there was none.</summary>
    [StringLength(20)]
    public string Preset { get; set; } = string.Empty;

    /// <summary>Gets or sets the percentage of the experience.</summary>
    public int ExperiencePercent { get; set; } = 100;

    /// <summary>Gets or sets the percentage of the item drops.</summary>
    public int ItemDropPercent { get; set; } = 100;

    /// <summary>Gets or sets the percentage of the chance of jewels.</summary>
    public int JewelDropPercent { get; set; } = 100;

    /// <summary>Gets or sets the percentage of the Zen of monsters.</summary>
    public int ZenDropPercent { get; set; } = 100;

    /// <summary>Gets or sets the percentage of the Zen of events.</summary>
    public int EventZenPercent { get; set; } = 100;

    /// <summary>Gets or sets the percentage of the Zen of world bosses.</summary>
    public int BossZenPercent { get; set; } = 100;

    /// <summary>Gets or sets the percentages of the Chaos Machine from +10 on.</summary>
    public List<int> UpgradePercents { get; set; } = [];

    /// <summary>Gets or sets the reset tiers which the preset has changed.</summary>
    public List<ResetTierChange> ResetTiers { get; set; } = [];
}

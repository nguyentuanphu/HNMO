// <copyright file="DifficultyConfiguration.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Difficulty;

/// <summary>
/// The difficulty of the server, on top of all other rates: 100 % leaves everything as the host has set it elsewhere.
/// </summary>
public sealed class DifficultyConfiguration
{
    /// <summary>The lowest percentage.</summary>
    public const int MinimumPercent = 10;

    /// <summary>The highest percentage of the experience.</summary>
    public const int MaximumExperiencePercent = 100_000;

    /// <summary>The highest percentage of everything else.</summary>
    public const int MaximumPercent = 1000;

    /// <summary>Gets or sets the name of the preset which was applied last; empty, when there is none.</summary>
    [StringLength(20)]
    public string Preset { get; set; } = string.Empty;

    /// <summary>Gets or sets the percentage of the experience, of the master experience too.</summary>
    [Range(MinimumPercent, MaximumExperiencePercent)]
    public int ExperiencePercent { get; set; } = 100;

    /// <summary>Gets or sets the percentage of the item drops of monsters.</summary>
    [Range(MinimumPercent, MaximumPercent)]
    public int ItemDropPercent { get; set; } = 100;

    /// <summary>Gets or sets the percentage of the chance of jewels within the item drops.</summary>
    [Range(MinimumPercent, MaximumPercent)]
    public int JewelDropPercent { get; set; } = 100;

    /// <summary>Gets or sets the percentage of the Zen which monsters drop.</summary>
    [Range(MinimumPercent, MaximumPercent)]
    public int ZenDropPercent { get; set; } = 100;

    /// <summary>Gets or sets the percentage of the Zen which events give.</summary>
    [Range(MinimumPercent, MaximumPercent)]
    public int EventZenPercent { get; set; } = 100;

    /// <summary>Gets or sets the percentage of the Zen which world bosses give.</summary>
    [Range(MinimumPercent, MaximumPercent)]
    public int BossZenPercent { get; set; } = 100;

    /// <summary>Gets or sets the percentages of the success rate of the Chaos Machine from +10 on, one for each level; a missing one is 100.</summary>
    public List<int> UpgradePercents { get; set; } = [];

    /// <summary>Gets or sets what was set before the last preset, to go back to it; <c>null</c>, when there is nothing to go back to.</summary>
    public DifficultySnapshot? Previous { get; set; }
}

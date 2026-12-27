// <copyright file="StatConsumableDefinitionConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Configuration for one stat-point consumable item.</summary>
public class StatConsumableDefinitionConfig
{
    /// <summary>Gets or sets the item group.</summary>
    public int ItemGroup { get; set; }

    /// <summary>Gets or sets the item number.</summary>
    public int ItemNumber { get; set; }

    /// <summary>Gets or sets the English name.</summary>
    public string NameEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese name.</summary>
    public string NameVi { get; set; } = string.Empty;

    /// <summary>Gets or sets how many stat points each use grants (up to the cap).</summary>
    public int PointsPerUse { get; set; }

    /// <summary>Gets or sets an optional override for <see cref="TalismansAndStatConsumablesConfiguration.GlobalStatPointsCap"/>.</summary>
    public int? MaxCapOverride { get; set; }

    /// <summary>Gets or sets the target stat bucket (<c>levelUpPoints</c>, <c>str</c>, <c>agi</c>, <c>vit</c>, <c>ene</c>, or <c>cmd</c>).</summary>
    public string TargetBucket { get; set; } = "levelUpPoints";
}

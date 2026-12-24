// <copyright file="ResetConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Properties;

/// <summary>The settings of the resets.</summary>
public class ResetConfiguration
{
    /// <summary>Gets or sets the highest number of resets; 0 for no limit.</summary>
    [Display(Name = nameof(PlugInResources.ResetConfiguration_ResetLimit_Name), ResourceType = typeof(PlugInResources))]
    public int? ResetLimit { get; set; }

    /// <summary>Gets or sets the level which is needed.</summary>
    [Display(Name = nameof(PlugInResources.ResetConfiguration_RequiredLevel_Name), ResourceType = typeof(PlugInResources))]
    public int RequiredLevel { get; set; } = 400;

    /// <summary>Gets or sets the level after the reset.</summary>
    [Display(Name = nameof(PlugInResources.ResetConfiguration_LevelAfterReset_Name), ResourceType = typeof(PlugInResources))]
    public int LevelAfterReset { get; set; } = 10;

    /// <summary>Gets or sets the price.</summary>
    [Display(Name = nameof(PlugInResources.ResetConfiguration_RequiredMoney_Name), ResourceType = typeof(PlugInResources))]
    public int RequiredMoney { get; set; } = 1;

    /// <summary>Gets or sets a value indicating whether the price is multiplied by the number of the reset.</summary>
    [Display(Name = nameof(PlugInResources.ResetConfiguration_MultiplyRequiredMoneyByResetCount_Name), ResourceType = typeof(PlugInResources))]
    public bool MultiplyRequiredMoneyByResetCount { get; set; } = true;

    /// <summary>Gets or sets the item which is needed, if there is one.</summary>
    [Display(Name = nameof(PlugInResources.ResetConfiguration_RequiredResetItem_Name), ResourceType = typeof(PlugInResources))]
    public ItemDefinition? RequiredResetItem { get; set; }

    /// <summary>Gets or sets how many of these items are needed. Without anything it's none.</summary>
    [Display(Name = nameof(PlugInResources.ResetConfiguration_ItemCostTiers_Name), ResourceType = typeof(PlugInResources))]
    public IList<ResetItemCostTier> ItemCostTiers { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether the stats begin again as well.</summary>
    [Display(Name = nameof(PlugInResources.ResetConfiguration_ResetStats_Name), ResourceType = typeof(PlugInResources))]
    public bool ResetStats { get; set; } = true;

    /// <summary>Gets or sets the points for a reset, if the character has no value of its own.</summary>
    [Display(Name = nameof(PlugInResources.ResetConfiguration_PointsPerReset_Name), ResourceType = typeof(PlugInResources))]
    public int PointsPerReset { get; set; } = 1500;

    /// <summary>Gets or sets the points by the number of the reset. They replace <see cref="PointsPerReset"/>.</summary>
    [Display(Name = nameof(PlugInResources.ResetConfiguration_PointsTiers_Name), ResourceType = typeof(PlugInResources))]
    public IList<ResetPointTier> PointsTiers { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether the points are multiplied by the number of the reset.</summary>
    [Display(Name = nameof(PlugInResources.ResetConfiguration_MultiplyPointsByResetCount_Name), ResourceType = typeof(PlugInResources))]
    public bool MultiplyPointsByResetCount { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the points replace the free ones, instead of being added. With tiers these are the points of all resets.</summary>
    [Display(Name = nameof(PlugInResources.ResetConfiguration_ReplacePointsPerReset_Name), ResourceType = typeof(PlugInResources))]
    public bool ReplacePointsPerReset { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the character goes home.</summary>
    [Display(Name = nameof(PlugInResources.ResetConfiguration_MoveHome_Name), ResourceType = typeof(PlugInResources))]
    public bool MoveHome { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the player goes back to its characters.</summary>
    [Display(Name = nameof(PlugInResources.ResetConfiguration_LogOut_Name), ResourceType = typeof(PlugInResources))]
    public bool LogOut { get; set; } = true;
}

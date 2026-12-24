// <copyright file="UpgradeItemLevelConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Properties;

/// <summary>The settings of a jewel which raises the level of an item.</summary>
public class UpgradeItemLevelConfiguration
{
    /// <summary>Gets or sets the chance in percent.</summary>
    [Display(Name = nameof(PlugInResources.UpgradeItemLevelConfiguration_SuccessRatePercentage_Name), Description = nameof(PlugInResources.UpgradeItemLevelConfiguration_SuccessRatePercentage_Description), ResourceType = typeof(PlugInResources))]
    public byte SuccessRatePercentage { get; set; }

    /// <summary>Gets or sets what is added to the chance if the item has luck, in percent.</summary>
    [Display(Name = nameof(PlugInResources.UpgradeItemLevelConfiguration_SuccessRateBonusWithLuckPercentage_Name), Description = nameof(PlugInResources.UpgradeItemLevelConfiguration_SuccessRateBonusWithLuckPercentage_Description), ResourceType = typeof(PlugInResources))]
    public byte SuccessRateBonusWithLuckPercentage { get; set; }

    /// <summary>Gets or sets the lowest level of the item at which the jewel can be used.</summary>
    [Display(Name = nameof(PlugInResources.UpgradeItemLevelConfiguration_MinimumLevel_Name), Description = nameof(PlugInResources.UpgradeItemLevelConfiguration_MinimumLevel_Description), ResourceType = typeof(PlugInResources))]
    public byte MinimumLevel { get; set; }

    /// <summary>Gets or sets the highest level of the item at which the jewel can be used.</summary>
    [Display(Name = nameof(PlugInResources.UpgradeItemLevelConfiguration_MaximumLevel_Name), Description = nameof(PlugInResources.UpgradeItemLevelConfiguration_MaximumLevel_Description), ResourceType = typeof(PlugInResources))]
    public byte MaximumLevel { get; set; }

    /// <summary>Gets or sets how many levels a success adds.</summary>
    [Display(Name = nameof(PlugInResources.UpgradeItemLevelConfiguration_LevelAmount_Name), Description = nameof(PlugInResources.UpgradeItemLevelConfiguration_LevelAmount_Description), ResourceType = typeof(PlugInResources))]
    public byte LevelAmount { get; set; } = 1;

    /// <summary>Gets or sets the kinds of items on which the jewel can be used. Without any, it can be used on all.</summary>
    [Display(Name = nameof(PlugInResources.UpgradeItemLevelConfiguration_AllowedItems_Name), Description = nameof(PlugInResources.UpgradeItemLevelConfiguration_AllowedItems_Description), ResourceType = typeof(PlugInResources))]
    public ICollection<ItemDefinition> AllowedItems { get; set; } = new List<ItemDefinition>();

    /// <summary>Gets or sets the kinds of items on which the jewel can't be used.</summary>
    [Display(Name = nameof(PlugInResources.UpgradeItemLevelConfiguration_DisallowedItems_Name), Description = nameof(PlugInResources.UpgradeItemLevelConfiguration_DisallowedItems_Description), ResourceType = typeof(PlugInResources))]
    public ICollection<ItemDefinition> DisallowedItems { get; set; } = new List<ItemDefinition>();

    /// <summary>Gets or sets the level from which on a failure takes all levels. Below, it takes one.</summary>
    [Display(Name = nameof(PlugInResources.UpgradeItemLevelConfiguration_ResetToLevel0WhenFailMinLevel_Name), Description = nameof(PlugInResources.UpgradeItemLevelConfiguration_ResetToLevel0WhenFailMinLevel_Description), ResourceType = typeof(PlugInResources))]
    public byte ResetToLevel0WhenFailMinLevel { get; set; }
}

// <copyright file="UpgradeItemLevelConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using HNMO.DataModel.Configuration.Items;

/// <summary>The settings of a jewel which raises the level of an item.</summary>
public class UpgradeItemLevelConfiguration
{
    /// <summary>Gets or sets the chance in percent.</summary>
    public byte SuccessRatePercentage { get; set; }

    /// <summary>Gets or sets what is added to the chance if the item has luck, in percent.</summary>
    public byte SuccessRateBonusWithLuckPercentage { get; set; }

    /// <summary>Gets or sets the lowest level of the item at which the jewel can be used.</summary>
    public byte MinimumLevel { get; set; }

    /// <summary>Gets or sets the highest level of the item at which the jewel can be used.</summary>
    public byte MaximumLevel { get; set; }

    /// <summary>Gets or sets how many levels a success adds.</summary>
    public byte LevelAmount { get; set; } = 1;

    /// <summary>Gets or sets the kinds of items on which the jewel can be used. Without any, it can be used on all.</summary>
    public ICollection<ItemDefinition> AllowedItems { get; set; } = new List<ItemDefinition>();

    /// <summary>Gets or sets the kinds of items on which the jewel can't be used.</summary>
    public ICollection<ItemDefinition> DisallowedItems { get; set; } = new List<ItemDefinition>();

    /// <summary>Gets or sets the level from which on a failure takes all levels. Below, it takes one.</summary>
    public byte ResetToLevel0WhenFailMinLevel { get; set; }
}

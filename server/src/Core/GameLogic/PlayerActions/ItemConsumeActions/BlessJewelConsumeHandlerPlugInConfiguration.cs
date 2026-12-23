// <copyright file="BlessJewelConsumeHandlerPlugInConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using HNMO.DataModel.Configuration.Items;

/// <summary>The settings of the Jewel of Bless.</summary>
public class BlessJewelConsumeHandlerPlugInConfiguration : UpgradeItemLevelConfiguration
{
    /// <summary>Gets or sets the kinds of items which the jewel repairs instead, such as the spirit of a pet.</summary>
    public ICollection<ItemDefinition> RepairTargetItems { get; set; } = new List<ItemDefinition>();
}

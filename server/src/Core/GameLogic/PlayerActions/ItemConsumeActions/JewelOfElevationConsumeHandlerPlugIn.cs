// <copyright file="JewelOfElevationConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Uses a Jewel of Elevation (14:161) to elevate an eligible item's level by +1 up to +15.</summary>
[Guid("B2200012-4E12-4F55-9A11-000000000161")]
[PlugIn]
[Display(Name = nameof(PlugInResources.JewelOfElevationConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.JewelOfElevationConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class JewelOfElevationConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    private const byte MaximumLevel = 15;

    /// <inheritdoc />
    public override ItemIdentifier Key => new(161, 14);

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (!await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false)
            || targetItem is null
            || targetItem.Definition is not { Group: <= 12 }
            || player.Inventory?.GetItem(targetItem.ItemSlot) != targetItem
            || targetItem.Level >= MaximumLevel)
        {
            return false;
        }

        targetItem.Level++;
        player.Show<IItemUpgradedPlugIn>(x => x.ItemUpgradedAsync(targetItem));
        return true;
    }
}

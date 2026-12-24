// <copyright file="BlessJewelConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Uses a Jewel of Bless. It raises an item up to +6 and always works, or it repairs the spirit of a pet.</summary>
/// <remarks>Unconfirmed: the settings of the host name the items for the repair. Without them there are none, because they are stored data.</remarks>
[Guid("E95A0292-B3B4-4E8C-AC5A-7F3DB4F01A37")]
[PlugIn]
[Display(Name = nameof(PlugInResources.BlessJewelConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.BlessJewelConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class BlessJewelConsumeHandlerPlugIn : UpgradeItemLevelJewelConsumeHandlerPlugIn<BlessJewelConsumeHandlerPlugInConfiguration>
{
    /// <inheritdoc />
    public override ItemIdentifier Key => new(13, 14);

    /// <inheritdoc />
    public override object CreateDefaultConfig() => new BlessJewelConsumeHandlerPlugInConfiguration { SuccessRatePercentage = 100, MaximumLevel = 5 };

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (targetItem?.Definition is not { } definition
            || !this.GetSettings().RepairTargetItems.Contains(definition)
            || targetItem.Durability >= player.GameContext.ItemPrices.GetMaximumDurability(targetItem))
        {
            return await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false);
        }

        if (!await this.CanModifyAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false))
        {
            return false;
        }

        player.Repair(targetItem);
        return true;
    }
}

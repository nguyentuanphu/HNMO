// <copyright file="InventoryExtensionConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Uses a Magic Backpack (<c>14:162</c>) from the inventory bag to unlock an additional bag extension.</summary>
[Guid("2D6F4B1E-8C94-4A73-B5D1-7E0F9C3A1624")]
[PlugIn]
[Display(Name = nameof(PlugInResources.InventoryExtensionConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.InventoryExtensionConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class InventoryExtensionConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => new(162, 14);

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (!await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false))
        {
            return false;
        }

        var delivery = player.GameContext.PlugInManager.GetStrategyProvider<ItemIdentifier, ICashShopProductDeliveryPlugIn>()?[this.Key]
            as InventoryExtensionDeliveryPlugIn
            ?? new InventoryExtensionDeliveryPlugIn();
        if (await delivery.DeliverAsync(player, null!).ConfigureAwait(false) != Views.CashShop.CashShopUseResult.Success)
        {
            return false;
        }

        await delivery.DeliveredAsync(player, null!).ConfigureAwait(false);
        return true;
    }
}

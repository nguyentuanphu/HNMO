// <copyright file="MagicBackpackConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Consume handler for the Magic Backpack in the inventory, which a player got as a drop, a gift or a reward and not from the cash shop storage.
/// It adds the same inventory extension with the same limit.
/// </summary>
[Guid("6C0B7F0E-3C55-4D0B-9B7B-2C6B5A0E8D41")]
[PlugIn]
[Display(Name = nameof(PlugInResources.MagicBackpackConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.MagicBackpackConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class MagicBackpackConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => InventoryExtensionDeliveryPlugIn.MagicBackpack;

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (!this.CheckPreconditions(player, item))
        {
            return false;
        }

        var delivery = player.GameContext.PlugInManager.GetStrategy<ItemIdentifier, ICashShopProductDeliveryPlugIn>(this.Key) as InventoryExtensionDeliveryPlugIn;
        if (!InventoryExtensionDeliveryPlugIn.TryExtendInventory(player, delivery?.Configuration))
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.InventoryExtensionLimitReached)).ConfigureAwait(false);
            return false;
        }

        await this.ConsumeSourceItemAsync(player, item).ConfigureAwait(false);
        await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CashShopInventoryExtended)).ConfigureAwait(false);
        return true;
    }
}

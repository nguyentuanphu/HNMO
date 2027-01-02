// <copyright file="SellItemToNpcAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Sells an item to a merchant.</summary>
public class SellItemToNpcAction
{
    /// <summary>Sells an item of the bag to the merchant with whom the player is talking.</summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The slot of the item.</param>
    /// <returns><c>true</c> if it's sold.</returns>
    /// <remarks>Unconfirmed: worn items can't be sold, and somebody who would have too much money afterwards can't sell anything.</remarks>
    public async ValueTask<bool> SellItemAsync(Player player, byte slot)
    {
        var isSold = false;
        await player.RunPersistenceExclusiveAsync(async () => isSold = await SellAsync(player, slot).ConfigureAwait(false)).ConfigureAwait(false);
        return isSold;
    }

    private static async ValueTask<bool> SellAsync(Player player, byte slot)
    {
        void ShowFailure() => player.Show<IItemSoldToNpcPlugIn>(x => x.ItemSoldToNpcAsync(false));
        var restrictions = player.GameContext.Restrictions;
        if (player.IsOutlaw
            || player.Merchant is not { } merchant
            || slot < StorageLayout.Inventory.SingleSlotCount
            || slot == EquipmentSlots.PentagramSlot
            || player.Inventory is not { } inventory
            || inventory.GetItem(slot) is not { Definition: { } definition } item)
        {
            ShowFailure();
            return false;
        }

        if (!definition.IsSellableToNpc || restrictions.IsBound(item))
        {
            ShowFailure();
            player.ShowMessage(() => PlayerMessage.ItemCannotBeSoldToNpc);
            return false;
        }

        if (await restrictions.RefuseLockedAsync(player, RestrictedAction.Sell, item, ShowFailure).ConfigureAwait(false))
        {
            return false;
        }

        // The values are read before, because a deleted item may lose its options.
        var copy = new TemporaryItem();
        copy.AssignValues(item);
        if (player.GameContext.ItemPrices.GetSellingPrice(item) is not { } price
            || price is < 0 or > int.MaxValue
            || !await inventory.RemoveItemAsync(item).ConfigureAwait(false))
        {
            ShowFailure();
            return false;
        }

        if (!player.TryAddMoney((int)price))
        {
            await inventory.AddItemAsync(slot, item).ConfigureAwait(false);
            ShowFailure();
            return false;
        }

        await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        ActivityLogEmitter.EmitMerchantSell(player, copy, price, merchant);
        player.Show<IItemSoldToNpcPlugIn>(x => x.ItemSoldToNpcAsync(true));
        if (player.GameContext.PlugInManager.GetPlugInPoint<IItemSoldToMerchantPlugIn>() is { } plugIn)
        {
            await plugIn.ItemSoldAsync(player, copy, merchant).ConfigureAwait(false);
        }

        await TemporaryStorageReturner.TryPlacePendingItemsLiveAsync(player).ConfigureAwait(false);
        return true;
    }
}

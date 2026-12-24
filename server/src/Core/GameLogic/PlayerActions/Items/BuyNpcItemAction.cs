// <copyright file="BuyNpcItemAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using System.ComponentModel;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Buys an item from a merchant.</summary>
public class BuyNpcItemAction
{
    /// <summary>Buys an item from the merchant with whom the player is talking.</summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The slot of the item in the store.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: a bought item never goes on a stack, an outlaw is only told that it failed, and the space counts before the money.</remarks>
    public ValueTask BuyItemAsync(Player player, byte slot) => player.RunPersistenceExclusiveAsync(async () =>
    {
        void ShowFailure(Func<string>? reason = null)
        {
            player.Show<IBuyNpcItemFailedPlugIn>(x => x.BuyNpcItemFailedAsync());
            if (reason is not null)
            {
                player.ShowMessage(reason);
            }
        }

        if (player.IsOutlaw
            || player.Merchant is not { } merchant
            || merchant.Definition.MerchantStore?.Items.FirstOrDefault(x => x.ItemSlot == slot) is not { Definition: not null } offer
            || player.Inventory is not { } inventory
            || player.GameContext.ItemPrices.GetBuyingPrice(offer) is not { } price)
        {
            ShowFailure();
            return;
        }

        if (inventory.CheckInvSpace(offer) is null)
        {
            ShowFailure(() => PlayerMessage.InventoryFull);
            return;
        }

        var plugIns = player.GameContext.PlugInManager;
        if (plugIns.GetPlugInPoint<INpcItemPurchasePlugIn>() is { } purchase)
        {
            var args = new CancelEventArgs();
            await purchase.ItemPurchasingAsync(player, offer, merchant, args).ConfigureAwait(false);
            if (args.Cancel)
            {
                ShowFailure();
                return;
            }
        }

        if (!await player.GameContext.CastleSiegeTaxes.TryPayStoreCostAsync(player, price).ConfigureAwait(false))
        {
            ShowFailure(() => PlayerMessage.NotEnoughMoney);
            return;
        }

        // Only the one who has the turn puts something into the bag, so the space is still there.
        var item = player.CreateStoredItem(offer);
        if (!await inventory.AddItemAsync(item).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The free space is gone.");
        }

        player.Show<INpcItemBoughtPlugIn>(x => x.NpcItemBoughtAsync(item));
        if (plugIns.GetPlugInPoint<IItemBoughtFromMerchantPlugIn>() is { } bought)
        {
            await player.RunLoggedAsync(() => bought.ItemBoughtAsync(player, item, merchant)).ConfigureAwait(false);
        }
    });
}

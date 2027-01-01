// <copyright file="BuyNpcItemAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.GameLogic.ActivityLog;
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
            || merchant.Definition.MerchantStore?.Items.FirstOrDefault(x => x.ItemSlot == slot) is not { Definition: { IsActive: true } } offer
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
        var purchase = plugIns.GetPlugInPoint<INpcItemPurchasePlugIn>();
        var args = new NpcItemPurchaseArgs(offer);
        if (purchase is not null)
        {
            await purchase.BeforePurchaseAsync(player, merchant, args).ConfigureAwait(false);
            if (args.Cancel)
            {
                ShowFailure();
                return;
            }
        }

        var bought = args.ReplacementItem ?? offer;
        if (bought.Definition?.IsActive is not true)
        {
            ShowFailure();
            return;
        }

        if (bought != offer && inventory.CheckInvSpace(bought) is null)
        {
            ShowFailure(() => PlayerMessage.InventoryFull);
            return;
        }

        if (!await player.GameContext.CastleSiegeTaxes.TryPayStoreCostAsync(player, args.Price ?? price).ConfigureAwait(false))
        {
            ShowFailure(() => PlayerMessage.NotEnoughMoney);
            return;
        }

        // Only the one who has the turn puts something into the bag, so the space is still there.
        var item = player.CreateStoredItem(bought);
        if (!await inventory.AddItemAsync(item).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The free space is gone.");
        }

        player.Show<INpcItemBoughtPlugIn>(x => x.NpcItemBoughtAsync(item));
        ActivityLogEmitter.EmitMerchantBuy(player, item, args.Price ?? price, merchant);
        if (plugIns.GetPlugInPoint<IItemBoughtFromMerchantPlugIn>() is { } purchased)
        {
            player.RunLogged(() => purchased.ItemBought(player, item, offer, merchant));
        }

        if (purchase is not null)
        {
            await player.RunLoggedAsync(() => purchase.AfterPurchaseAsync(player, merchant, args, item)).ConfigureAwait(false);
        }
    });
}

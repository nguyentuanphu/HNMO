// <copyright file="BuyRequestAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.PlayerStore;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.PlayerShop;

/// <summary>Buys something from the store of another player.</summary>
/// <remarks>
/// The request has no price, so what the buyer has last seen counts. If the seller has changed it since, nothing is bought, and the buyer
/// sees the new list. Unconfirmed: which result belongs to which refusal where the specification names none, that space is checked before money, and that the
/// buyer gets the new list afterwards. Missing: taxes on a sale, and sellers whose client is gone.
/// </remarks>
public class BuyRequestAction
{
    /// <summary>Buys an item.</summary>
    /// <param name="player">The buyer.</param>
    /// <param name="requestedPlayer">The seller.</param>
    /// <param name="slot">The slot of the item in the store.</param>
    /// <returns>The task. If the buyer is just changing stored data, it doesn't wait for the purchase.</returns>
    public async ValueTask BuyItemAsync(Player player, Player requestedPlayer, byte slot)
    {
        if (await player.GameContext.Restrictions.RefuseInRealmAsync(player, RestrictedAction.Store).ConfigureAwait(false))
        {
            return;
        }

        if (player == requestedPlayer || player.Account is not { } account || account == requestedPlayer.Account)
        {
            await ShowResultAsync(player, requestedPlayer, ItemBuyResult.ItemBlock, null).ConfigureAwait(false);
            return;
        }

        if (requestedPlayer.ShopStorage is not { } store)
        {
            await ShowResultAsync(player, requestedPlayer, ItemBuyResult.ShopNotOpened, null).ConfigureAwait(false);
            return;
        }

        var offer = player.GetShownOffer(store, slot);

        // The seller can be buying from the buyer at the same moment. So nobody may wait for the store or for the other one with its own turn.
        var buying = PersistenceTurns.RunSeparatelyAsync(() => player.RunLoggedAsync(() => BuyAsync(player, requestedPlayer, store, slot, offer)));
        if (!player.IsChangingStoredData)
        {
            await buying.ConfigureAwait(false);
        }
    }

    private static ValueTask ShowResultAsync(Player buyer, Player seller, ItemBuyResult result, Item? item)
        => buyer.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(x => x.ShowResultAsync(seller, result, item));

    private static async ValueTask BuyAsync(Player buyer, Player seller, IShopStorage store, byte slot, ShownOffer offer)
    {
        ItemBuyResult? result;
        var item = offer.Item;
        await store.StoreLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var (first, second) = PersistenceTurns.Sort(buyer, seller);
            result = await first.RunPersistenceExclusiveAsync(
                () => second.RunPersistenceExclusiveAsync(() => ExchangeAsync(buyer, seller, store, slot, offer))).ConfigureAwait(false);
        }
        finally
        {
            store.StoreLock.Release();
        }

        if (result is null)
        {
            // They are saved never again, so nothing is given back.
            await PersistenceTurns.DisconnectWithoutSaveAsync(buyer, seller).ConfigureAwait(false);
            return;
        }

        await ShowResultAsync(buyer, seller, result.Value, result == ItemBuyResult.Success ? item : null).ConfigureAwait(false);
        if (result != ItemBuyResult.Success)
        {
            if (store.StoreOpen && ShownStore.GetCurrent(store, slot) != offer)
            {
                await buyer.ShowStoreAsync(seller, true).ConfigureAwait(false);
            }

            return;
        }

        seller.Show<IItemSoldByPlayerShopPlugIn>(x => x.ItemSoldByPlayerShopAsync(slot, buyer));
        if (buyer.GameContext.PlugInManager.GetPlugInPoint<IItemSoldToOtherPlayerPlugIn>() is { } plugIn)
        {
            await buyer.RunLoggedAsync(() => plugIn.ItemSoldAsync(seller, item!, buyer)).ConfigureAwait(false);
        }

        if (store.StoreOpen)
        {
            await buyer.ShowStoreAsync(seller, true).ConfigureAwait(false);
        }
    }

    /// <summary>Checks everything but the payment. It runs in the turn of both players.</summary>
    private static ItemBuyResult? GetRefusal(Player buyer, Player seller, IShopStorage store, byte slot, ShownOffer offer)
    {
        if (buyer.HasOfferedItems || seller.HasOfferedItems)
        {
            return ItemBuyResult.ItemBlock;
        }

        if (seller.ShopStorage != store || !store.StoreOpen)
        {
            return ItemBuyResult.ShopNotOpened;
        }

        if (!buyer.IsAlive || buyer.CurrentMap is null || buyer.CurrentMap != seller.CurrentMap || !NpcAttack.IsInRange(buyer.Position, seller.Position, buyer.InfoRange)
            || buyer.SavesDisabled || seller.SavesDisabled)
        {
            return ItemBuyResult.NotAvailable;
        }

        if (!store.ContainsSlot(slot))
        {
            return ItemBuyResult.InvalidShopSlot;
        }

        var restrictions = buyer.GameContext.Restrictions;
        if (buyer.Account is not null && seller.Account is not null)
        {
            var buyerIsTest = restrictions.IsTestAccount(buyer.Account) || CashShopTestSpeedUpTracker.HasUsed(buyer.Account.GetAccountId());
            var sellerIsTest = restrictions.IsTestAccount(seller.Account) || CashShopTestSpeedUpTracker.HasUsed(seller.Account.GetAccountId());
            if (buyerIsTest != sellerIsTest)
            {
                return ItemBuyResult.ItemBlock;
            }
        }

        if (offer.Item is not { } item
            || store.GetItem(slot) != item
            || restrictions.IsBound(item)
            || restrictions.IsSalePending(seller, slot)
            || AntiDupe.DuplicateItemDetector.IsItemFrozen(seller, item)
            || (AccountSafetyPlugIn.Find(seller.GameContext)?.IsItemLocked(seller, item) ?? false))
        {
            return ItemBuyResult.ItemBlock;
        }

        return ShopPrice.Of(item) switch
        {
            var price when price != offer.Price => ItemBuyResult.NameMismatchOrPriceMissing,
            null => ItemBuyResult.NameMismatchOrPriceMissing,
            { } price when !ShopPrices.IsAllowed(buyer.GameContext, price) => ItemBuyResult.LackOfPriceCurrency,
            _ => buyer.Inventory?.CheckInvSpace(item) is null ? ItemBuyResult.MoneyOverflowOrNotEnoughSpace : null,
        };
    }

    /// <summary>Exchanges the item and the price, and saves. It runs in the turn of both players.</summary>
    /// <returns>The result; <c>null</c> if it's unknown what is stored.</returns>
    private static async ValueTask<ItemBuyResult?> ExchangeAsync(Player buyer, Player seller, IShopStorage store, byte slot, ShownOffer offer)
    {
        if (GetRefusal(buyer, seller, store, slot, offer) is { } refusal)
        {
            return refusal;
        }

        var (bag, item, price) = (buyer.Inventory!, offer.Item!, offer.Price!.Value);
        var exchange = ShopPrices.CreateExchange(buyer, seller, price);
        if (await exchange.GetRefusalAsync().ConfigureAwait(false) is { } reason)
        {
            return reason;
        }

        if (!await store.RemoveItemAsync(item).ConfigureAwait(false))
        {
            return ItemBuyResult.ItemBlock;
        }

        var isKept = false;
        var restrictions = seller.GameContext.Restrictions as PlayerRestrictions;
        var sellerCharacter = seller.SelectedCharacter;
        var markedPending = restrictions is not null && sellerCharacter is not null;
        if (markedPending)
        {
            restrictions!.MarkSalePending(sellerCharacter!, slot);
        }

        var saveSettled = false;
        try
        {
            ShopPrice.Set(item, null);
            var placedInBag = false;
            for (var attempt = 0; attempt < 3 && !placedInBag; attempt++)
            {
                if (bag.CheckInvSpace(item) is { } targetSlot)
                {
                    placedInBag = await bag.AddItemAsync(targetSlot, item).ConfigureAwait(false);
                }
                else
                {
                    break;
                }
            }

            if (!placedInBag || !await exchange.PayAsync().ConfigureAwait(false))
            {
                return ItemBuyResult.MoneyOverflowOrNotEnoughSpace;
            }

            var saved = await PersistenceTurns.SaveAsync(buyer, seller, [item], exchange.PaidItems).ConfigureAwait(false);
            saveSettled = saved != TradeSaveResult.Unknown;
            isKept = saved != TradeSaveResult.NotSaved;
            if (saved == TradeSaveResult.Saved)
            {
                exchange.ShowPayment();
                ActivityLogEmitter.EmitPersonalStoreSale(seller, buyer, item, price);
                if (seller is Offline.OfflinePlayer { IsOffTrade: true } offlineSeller)
                {
                    offlineSeller.NotifyOffTradeStoreMutated();
                }

                if (store.Items.Count == 0)
                {
                    await new CloseStoreAction().CloseStoreAsync(seller).ConfigureAwait(false);
                }
            }
            else if (!isKept)
            {
                buyer.ShowMessage(() => buyer.GetText("Purchase couldn't be saved. Nothing was exchanged.", "Không thể lưu giao dịch mua. Không có gì bị thay đổi."));
                seller.ShowMessage(() => seller.GetText("Purchase couldn't be saved. Nothing was exchanged.", "Không thể lưu giao dịch mua. Không có gì bị thay đổi."));
            }

            return saved switch
            {
                TradeSaveResult.Saved => ItemBuyResult.Success,
                TradeSaveResult.NotSaved => ItemBuyResult.NotAvailable,
                _ => null,
            };
        }
        finally
        {
            if (!isKept)
            {
                await exchange.TakeBackAsync().ConfigureAwait(false);
                await bag.RemoveItemAsync(item).ConfigureAwait(false);
                ShopPrice.Set(item, price);
                if (!await store.AddItemAsync(slot, item).ConfigureAwait(false) && store.StoreOpen)
                {
                    store.StoreOpen = false;
                    try
                    {
                        await store.AddItemAsync(slot, item).ConfigureAwait(false);
                    }
                    finally
                    {
                        store.StoreOpen = true;
                    }
                }

                if (markedPending)
                {
                    restrictions!.ClearPendingSale(sellerCharacter!, slot);
                }
            }
            else if (saveSettled && markedPending)
            {
                restrictions!.ClearPendingSale(sellerCharacter!, slot);
            }
        }
    }
}

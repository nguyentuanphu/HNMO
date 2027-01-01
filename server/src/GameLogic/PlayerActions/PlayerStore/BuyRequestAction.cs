// <copyright file="BuyRequestAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.PlayerStore;

using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Action to buy an item from another player shop.
/// </summary>
public class BuyRequestAction
{
    private static readonly TimeSpan SaveBeforeSaleTimeout = TimeSpan.FromSeconds(3);

    private readonly CloseStoreAction _closeStoreAction = new();

    /// <summary>
    /// Buys the item from another player shop.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="requestedPlayer">The requested player.</param>
    /// <param name="slot">The slot.</param>
    public async ValueTask BuyItemAsync(Player player, Player requestedPlayer, byte slot)
    {
        using var loggerScope = player.Logger.BeginScope(this.GetType());
        if (requestedPlayer.IsTemplatePlayer || player.IsTemplatePlayer)
        {
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.ItemBlock, null)).ConfigureAwait(false);
            return;
        }

        if (TestModeGameSpeed.MustNotExchangeGoods(player, requestedPlayer))
        {
            await TestModeGameSpeed.ShowExchangeRefusedAsync(player).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.ItemBlock, null)).ConfigureAwait(false);
            return;
        }

        if (ReferenceEquals(player, requestedPlayer)
            || (player.Account is { } buyerAccount
                && requestedPlayer.Account is { } sellerAccount
                && (ReferenceEquals(buyerAccount, sellerAccount)
                    || (buyerAccount.GetId() != Guid.Empty && buyerAccount.GetId() == sellerAccount.GetId()))))
        {
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.ItemBlock, null)).ConfigureAwait(false);
            return;
        }

        if (player.BackupInventory is not null || requestedPlayer.BackupInventory is not null)
        {
            // A trade or a crafting window of the buyer or the seller is open: a cancel (or a disconnect)
            // rolls that inventory back to its backup, which would undo one half of the purchase.
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.Undefined, null)).ConfigureAwait(false);
            return;
        }

        if (!await SeesTheStoreAsync(player, requestedPlayer).ConfigureAwait(false))
        {
            // Only from within view range of the store (owner, 21 Nov 2026): the store is opened by clicking it.
            player.Logger.LogDebug("Store of {0} is out of view range of {1}", requestedPlayer.SelectedCharacter?.Name, player.SelectedCharacter?.Name);
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.ShopNotOpened, null)).ConfigureAwait(false);
            return;
        }

        if (!(requestedPlayer.ShopStorage?.StoreOpen ?? false))
        {
            player.Logger.LogDebug("Store not open, Character {0}", requestedPlayer.SelectedCharacter?.Name);
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.ShopNotOpened, null)).ConfigureAwait(false);
            return;
        }

        if (slot < InventoryConstants.FirstStoreItemSlotIndex)
        {
            player.Logger.LogWarning("Store Slot too low: {0}, possible hacker", slot);
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.InvalidShopSlot, null)).ConfigureAwait(false);
            return;
        }

        var item = requestedPlayer.ShopStorage.GetItem(slot);
        if (item?.GetStorePrice() is not { } price)
        {
            player.Logger.LogDebug("Item unavailable, Slot {0}", slot);
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.NameMismatchOrPriceMissing, null)).ConfigureAwait(false);
            return;
        }

        // Checked here, and not only when the item is moved into the store: the store may
        // contain it since before the item rules existed.
        if (item.Definition is { IsPersonalStoreSellable: false } || item.IsBoundToOwner())
        {
            player.Logger.LogWarning(
                "Player {0} tried to buy {1} from the store of {2}, which its item definition doesn't allow to sell in a personal store.",
                player,
                item,
                requestedPlayer);
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ItemCannotBeSoldInPersonalStore)).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.ItemBlock, null)).ConfigureAwait(false);
            return;
        }

        if (PlugIns.AccountSafety.AccountSafetyPlugIn.Get(player.GameContext) is { } safety
            && await safety.RefuseLockedItemAsync(requestedPlayer, item).ConfigureAwait(false))
        {
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.ItemBlock, null)).ConfigureAwait(false);
            return;
        }

        using var botPurchase = Bots.BotStore.BeginPurchase(requestedPlayer, player, item: item);
        if (botPurchase is { IsAllowed: false })
        {
            if (botPurchase.IsSeasonSoldOut)
            {
                var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
                await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(p => p.ShowMessageAsync(
                    isVi ? "Hôm nay đã bán hết rồi." : "Sold out for today.",
                    MessageType.BlueNormal)).ConfigureAwait(false);
            }
            else
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.StoreSellsNoMoreToday), botPurchase.MaximumPerDay).ConfigureAwait(false);
            }

            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.ItemBlock, null)).ConfigureAwait(false);
            return;
        }

        if (price.Kind != ShopPriceKind.Zen && !player.SupportsShopCurrencies())
        {
            // The client can't show such items, so it should never request them.
            player.Logger.LogWarning("Player {0} tried to buy {1} with a price in {2} from the store of {3}, which its client can't show.", player, item, price.Kind, requestedPlayer);
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.ItemBlock, null)).ConfigureAwait(false);
            return;
        }

        if (!ShopPrices.IsAllowed(player.GameContext, price))
        {
            player.Logger.LogDebug("The price of item {0} isn't allowed.", item);
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.PlayerShopCurrencyNotAllowed), player.GetCurrencyName(price)).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.ItemBlock, null)).ConfigureAwait(false);
            return;
        }

        var exchange = ShopPrices.GetExchange(price.Kind);
        var fundsResult = exchange.CheckFunds(player, price);
        if (fundsResult != ShopPaymentResult.Success)
        {
            await this.ShowPaymentFailedAsync(player, requestedPlayer, price, fundsResult).ConfigureAwait(false);
            return;
        }

        // Check Inv Space
        var freeslot = player.Inventory?.CheckInvSpace(item);
        if (freeslot is null)
        {
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.MoneyOverflowOrNotEnoughSpace, null)).ConfigureAwait(false);
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.InventoryNotEnoughSpace)).ConfigureAwait(false);
            return;
        }

        bool itemSold = false;
        ShopPurchase? completedPurchase = null;
        var checkedItem = item;
        // Hold both players' persistence locks in a deterministic order OUTSIDE StoreLock (matching CloseStoreAction and
        // PlayerStorePendingSaleReconciler), and keep all item/price/space checks + pre-sale save + commit/undo inside StoreLock.
        var (firstLockPlayer, secondLockPlayer) = OrderPlayersForPersistenceLock(player, requestedPlayer);
        using var saveTimeout = new CancellationTokenSource(SaveBeforeSaleTimeout);
        var locksAcquired = false;
        try
        {
            await firstLockPlayer.RunPersistenceExclusiveAsync(
                () => secondLockPlayer.RunPersistenceExclusiveAsync(async () =>
                {
                    locksAcquired = true;
                    using (await requestedPlayer.ShopStorage.StoreLock.LockAsync().ConfigureAwait(false))
                    {
                        if (!requestedPlayer.ShopStorage.StoreOpen)
                        {
                            player.Logger.LogDebug("Store not open anymore, Character {0}", requestedPlayer.SelectedCharacter?.Name);
                            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.ShopNotOpened, null)).ConfigureAwait(false);
                            return;
                        }

                        item = requestedPlayer.ShopStorage.GetItem(slot);
                        if (item is null)
                        {
                            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.InvalidShopSlot, null)).ConfigureAwait(false);
                            return;
                        }

                        if (!ReferenceEquals(item, checkedItem))
                        {
                            // The checks above (sellable, account safety lock, currency) were made for the item which was in the
                            // slot then. The slot holds another item now (the store was closed and opened again meanwhile), so the
                            // buy is refused instead of selling an item which wasn't checked.
                            player.Logger.LogDebug("The item in store slot {0} changed during the buy request.", slot);
                            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.NameMismatchOrPriceMissing, null)).ConfigureAwait(false);
                            return;
                        }

                        if (item.GetStorePrice() is not { } currentPrice || currentPrice.Amount != price.Amount || !currentPrice.HasSameCurrency(price))
                        {
                            // The seller can't change prices while the store is open, but the slot may contain another item by now.
                            player.Logger.LogDebug("The price of the item changed, Slot {0}", slot);
                            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.NameMismatchOrPriceMissing, null)).ConfigureAwait(false);
                            return;
                        }

                        if (botPurchase?.IsPriceAllowed(item, currentPrice) is false)
                        {
                            player.Logger.LogDebug("The merchants pay more for the item in slot {0} by now.", slot);
                            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.NameMismatchOrPriceMissing, null)).ConfigureAwait(false);
                            return;
                        }

                        // K3: bound status is checked again under the lock, right before the payment: the item may have been bound
                        // since the check above (the account editor binds existing items).
                        if (item.IsBoundToOwner())
                        {
                            player.Logger.LogWarning("Player {0} tried to buy {1} from the store of {2}, which is bound now.", player, item, requestedPlayer);
                            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ItemCannotBeSoldInPersonalStore)).ConfigureAwait(false);
                            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.ItemBlock, null)).ConfigureAwait(false);
                            return;
                        }

                        // The free slot is checked again for the item read under the lock, right before the payment: the buyer's
                        // inventory may have filled up since the first check (e.g. by a buy at another store at the same time).
                        freeslot = player.Inventory?.CheckInvSpace(item);
                        if (freeslot is null)
                        {
                            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.MoneyOverflowOrNotEnoughSpace, null)).ConfigureAwait(false);
                            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.InventoryNotEnoughSpace)).ConfigureAwait(false);
                            return;
                        }

                        if (PlayerStorePendingSaleStore.IsItemOrSlotLocked(requestedPlayer, item, slot))
                        {
                            player.Logger.LogDebug("Store item {0} in slot {1} of {2} is locked by a pending purchase.", item, slot, requestedPlayer.SelectedCharacter?.Name);
                            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.ItemBlock, null)).ConfigureAwait(false);
                            return;
                        }

                        if (!await TrySaveBeforeSaleInsideLockAsync(requestedPlayer, player).ConfigureAwait(false)
                            || !await TrySaveBeforeSaleInsideLockAsync(player, player).ConfigureAwait(false))
                        {
                            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.Undefined, null)).ConfigureAwait(false);
                            return;
                        }

                        player.Logger.LogDebug("BuyRequest, Item Price: {0} {1}", price.Amount, price.PriceItem?.ToString() ?? price.CoinType?.ToString() ?? "zen");
                        using var itemContext = requestedPlayer.GameContext.PersistenceContextProvider.CreateNewTradeContext();
                        var purchase = new ShopPurchase(player, requestedPlayer, price, itemContext) { Item = item, ItemSlot = slot };
                        var ownsAttempt = price.Kind == ShopPriceKind.AccountCoin && PlayerStorePendingSaleStore.TryBeginActiveAttempt(purchase.OperationId);
                        try
                        {
                            var paymentResult = await exchange.TryPayAsync(purchase).ConfigureAwait(false);
                            if (paymentResult != ShopPaymentResult.Success)
                            {
                                await this.ShowPaymentFailedAsync(player, requestedPlayer, price, paymentResult).ConfigureAwait(false);
                                return;
                            }

                            // The item keeps its state: a new item is inserted, and changes which the seller didn't save yet are written.
                            itemContext.TakeOver(item, requestedPlayer.PersistenceContext);
                            await requestedPlayer.ShopStorage.RemoveItemAsync(item).ConfigureAwait(false);
                            item.SetStorePrice(null);
                            if (!await TryPlaceInBuyerBagAsync(player, item, (byte)freeslot).ConfigureAwait(false))
                            {
                                player.Logger.LogCritical("Bought item {0} didn't fit into the inventory of {1} after the payment; refunding and returning item to store.", item, player.Name);
                                await UndoSaleAsync(purchase, item, slot).ConfigureAwait(false);
                                await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.MoneyOverflowOrNotEnoughSpace, null)).ConfigureAwait(false);
                                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.InventoryNotEnoughSpace)).ConfigureAwait(false);
                                return;
                            }

                            if (botPurchase is not null)
                            {
                                item.EnsureSerial();
                            }

                            var saveOutcome = await SaveSaleWithOutcomeAsync(purchase, item, itemContext).ConfigureAwait(false);
                            if (saveOutcome != SaleSaveOutcome.Saved)
                            {
                                if (saveOutcome == SaleSaveOutcome.FailedUncertainDisconnected || price.Kind == ShopPriceKind.AccountCoin)
                                {
                                    botPurchase?.KeepConsumed();

                                    // Keep PendingPlayerStoreSale persisted and locked (for AccountCoin) and avoid UndoSaleAsync when
                                    // commit outcome is uncertain; disconnect both sessions without saving so stale state cannot overwrite DB.
                                    if (price.Kind == ShopPriceKind.AccountCoin)
                                    {
                                        DisconnectCoinSaleSides(purchase);
                                    }

                                    await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.Undefined, null)).ConfigureAwait(false);
                                    return;
                                }

                                // Nothing of the sale was written: the item goes back into its store slot and the payment back to the buyer.
                                await UndoSaleAsync(purchase, item, slot).ConfigureAwait(false);
                                await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.Undefined, null)).ConfigureAwait(false);
                                return;
                            }

                            // Right after the save, before any message: the sale is done, also when a message fails.
                            botPurchase?.Complete(price);
                            if (botPurchase is not null)
                            {
                                Bots.BotStore.MarkBotSoldItem(item);
                            }
                            if (price.Kind == ShopPriceKind.AccountCoin)
                            {
                                PlayerStorePendingSaleStore.Remove(purchase.OperationId, player.Logger);
                            }
                        }
                        finally
                        {
                            if (ownsAttempt)
                            {
                                PlayerStorePendingSaleStore.EndActiveAttempt(purchase.OperationId);
                            }
                        }

                        player.PersistenceContext.AttachWithoutParent(item);
                        foreach (var (paymentItem, _) in purchase.PaymentItems)
                        {
                            requestedPlayer.PersistenceContext.AttachWithoutParent(paymentItem);
                        }

                        completedPurchase = purchase;
                        itemSold = true;
                    }
                }, saveTimeout.Token),
                saveTimeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (saveTimeout.IsCancellationRequested && !locksAcquired)
        {
            player.Logger.LogWarning("Persistence lock timed out for personal store sale between {Buyer} and {Seller}.", player.Name, requestedPlayer.Name);
            await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.Undefined, null)).ConfigureAwait(false);
            return;
        }

        if (!itemSold)
        {
            return;
        }

        await exchange.NotifySellerAsync(completedPurchase!).ConfigureAwait(false);
        await requestedPlayer.InvokeViewPlugInAsync<IItemSoldByPlayerShopPlugIn>(p => p.ItemSoldByPlayerShopAsync(slot, player)).ConfigureAwait(false);
        await requestedPlayer.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(slot)).ConfigureAwait(false);

        await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(requestedPlayer, ItemBuyResult.Success, item)).ConfigureAwait(false);
        await exchange.NotifyBuyerAsync(completedPurchase!).ConfigureAwait(false);

        var payout = completedPurchase!.SellerProceeds;
        var fee = Math.Max(0, price.Amount - payout);
        var saleText = price.Kind == ShopPriceKind.Zen
            ? (fee > 0 ? $"Price={price.Amount} Zen, Fee={fee} Zen, Payout={payout} Zen" : null)
            : (fee > 0
                ? $"{price.Amount} {player.GetCurrencyName(price)} (Fee={fee}, Payout={payout})"
                : $"{price.Amount} {player.GetCurrencyName(price)}");
        player.GameContext.PlugInManager.GetPlugInPoint<IItemSoldToOtherPlayerPlugIn>()?.ItemSold(requestedPlayer, item, player);
        PlugIns.AccountSafety.AccountSafetyPlugIn.Get(player.GameContext)?.RecordStoreSale(
            requestedPlayer,
            player,
            item,
            price.Kind == ShopPriceKind.Zen ? payout : 0,
            saleText);
        PlugIns.ActivityLog.ActivityLogPlugIn.Get(player.GameContext)?.RecordPersonalStore(
            requestedPlayer,
            player,
            item,
            price.Kind == ShopPriceKind.Zen ? payout : 0,
            saleText);
        ItemTraceHelper.RecordMove(
            item,
            "PersonalStore",
            requestedPlayer,
            player.Account?.LoginName,
            player.Name,
            fee > 0 ? $"Price={price.Amount} Fee={fee} Payout={payout} {price.Kind}" : $"Price={price.Amount} {price.Kind}");

        if (itemSold)
        {
            var hasRemaining = requestedPlayer.ShopStorage.Items.Any();
            if (hasRemaining)
            {
                // this update may be sent to other players as well which are currently looking at the store
                await player.InvokeViewPlugInAsync<Views.PlayerShop.IShowShopItemListPlugIn>(p => p.ShowShopItemListAsync(requestedPlayer, true)).ConfigureAwait(false);
            }
            else
            {
                await this._closeStoreAction.CloseStoreAsync(requestedPlayer).ConfigureAwait(false);
            }

            if (requestedPlayer is OfflinePlayer { IsOffTrade: true } offTrader)
            {
                if (!hasRemaining && offTrader.OffTradeStopWhenSoldOut && offTrader.AccountLoginName is { } offLogin)
                {
                    offTrader.LiveSessionTracker.StopReason = LiveStopReason.SoldOut;
                    await requestedPlayer.GameContext.OfflinePlayerManager.StopAsync(offLogin).ConfigureAwait(false);
                }
                else
                {
                    offTrader.MarkOffTradePendingSave();
                }
            }
        }
    }

    /// <summary>
    /// Determines whether the buyer sees the seller, i.e. whether the seller is in the buyer's view range.
    /// </summary>
    /// <param name="buyer">The buyer.</param>
    /// <param name="seller">The seller.</param>
    /// <returns><c>true</c>, if the buyer observes the seller.</returns>
    internal static async ValueTask<bool> SeesTheStoreAsync(Player buyer, Player seller)
    {
        if (ReferenceEquals(buyer, seller))
        {
            return true;
        }

        using var readerLock = await seller.ObserverLock.ReaderLockAsync().ConfigureAwait(false);
        return seller.Observers.Contains(buyer);
    }

    /// <summary>
    /// Saves a sale. A sale for Zen or items is written in one database transaction: the new owner of the item and of the
    /// items which pay it, the Zen of the buyer (minus the price) and of the seller (plus the price) and a receipt. So a
    /// stop of the server after the sale can't leave the buyer with the item and the payment, or the seller with both.
    /// Prices in account coins, and storages without a database (e.g. in memory), are saved without a receipt.
    /// </summary>
    /// <param name="purchase">The purchase.</param>
    /// <param name="item">The sold item, already in the buyer's inventory.</param>
    /// <param name="itemContext">The context of the sale.</param>
    /// <returns><c>false</c>, if the sale wasn't written; it has to be taken back then.</returns>
    private enum SaleSaveOutcome
    {
        Saved,
        FailedBeforeCommit,
        FailedUncertainDisconnected,
    }

    internal static async ValueTask<bool> SaveSaleAsync(ShopPurchase purchase, Item item, IContext itemContext)
        => await SaveSaleWithOutcomeAsync(purchase, item, itemContext).ConfigureAwait(false) == SaleSaveOutcome.Saved;

    private static async ValueTask<SaleSaveOutcome> SaveSaleWithOutcomeAsync(ShopPurchase purchase, Item item, IContext itemContext)
    {
        if (purchase.Price.Kind is ShopPriceKind.Zen or ShopPriceKind.Item
            && purchase.Price.Amount > 0
            && itemContext is IAtomicTradeContext atomic
            && ActualStorageOf(purchase.Buyer.Inventory?.ItemStorage) is { } buyerStorage
            && ActualStorageOf(purchase.Seller.Inventory?.ItemStorage) is { } sellerStorage
            && buyerStorage.GetId() != Guid.Empty
            && sellerStorage.GetId() != Guid.Empty
            && purchase.Buyer.Account?.GetId() is { } accountId
            && accountId != Guid.Empty)
        {
            var amount = purchase.Price.Amount;
            var sellerAmount = purchase.Price.Kind == ShopPriceKind.Zen ? purchase.SellerProceeds : amount;
            var payload = $"personal-store|{buyerStorage.GetId():N}|{sellerStorage.GetId():N}|{item.GetId():N}|{amount}|{sellerAmount}";
            MoneyHandover[] moneyChanges =
            [
                // Both have the Zen of the sale in the game already.
                new(purchase.Buyer.PersistenceContext, buyerStorage, -amount, 0),
                new(purchase.Seller.PersistenceContext, sellerStorage, sellerAmount, 0),
            ];
            if (purchase.Price.Kind == ShopPriceKind.Item)
            {
                payload += $"|{string.Join(",", purchase.PaymentItems.Select(p => p.Item.GetId().ToString("N")))}";
                moneyChanges = [];
            }

            var request = new AssetOperationRequest(Guid.NewGuid(), accountId, "personal-store", AssetOperationCommitter.PayloadHash(payload), "game", null, []);
            if (await AssetOperationCommitter.CommitHandoverAsync(purchase.Buyer, purchase.Seller, atomic, request, moneyChanges).ConfigureAwait(false))
            {
                return SaleSaveOutcome.Saved;
            }

            if (purchase.Buyer.SavesDisabled || purchase.Seller.SavesDisabled)
            {
                DisconnectCoinSaleSides(purchase);
                return SaleSaveOutcome.FailedUncertainDisconnected;
            }

            return SaleSaveOutcome.FailedBeforeCommit;
        }

        bool saved;
        try
        {
            saved = await itemContext.SaveChangesAsync().ConfigureAwait(false);
        }
        catch (PersistenceConflictException ex)
        {
            purchase.Buyer.Logger.LogError(
                ex,
                "The personal-store sale ({Kind}, {Amount}) of {Item} from {Seller} to {Buyer} hit a persistence conflict; disconnecting both sides without saving (operation {OperationId}).",
                purchase.Price.Kind,
                purchase.Price.Amount,
                item,
                purchase.Seller.Name,
                purchase.Buyer.Name,
                purchase.OperationId);
            DisconnectCoinSaleSides(purchase);
            return SaleSaveOutcome.FailedUncertainDisconnected;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            purchase.Buyer.Logger.LogError(
                ex,
                "The personal-store sale ({Kind}, {Amount}) of {Item} from {Seller} to {Buyer} threw during SaveChangesAsync; treating commit as uncertain and disconnecting both sides without saving (operation {OperationId}).",
                purchase.Price.Kind,
                purchase.Price.Amount,
                item,
                purchase.Seller.Name,
                purchase.Buyer.Name,
                purchase.OperationId);
            DisconnectCoinSaleSides(purchase);
            return SaleSaveOutcome.FailedUncertainDisconnected;
        }

        if (!saved)
        {
            purchase.Buyer.Logger.LogCritical(
                "The personal-store sale ({Kind}, {Amount}) of {Item} from {Seller} to {Buyer} returned false from SaveChangesAsync; disconnecting both sides without saving (operation {OperationId}).",
                purchase.Price.Kind,
                purchase.Price.Amount,
                item,
                purchase.Seller.Name,
                purchase.Buyer.Name,
                purchase.OperationId);
            DisconnectCoinSaleSides(purchase);
            return SaleSaveOutcome.FailedUncertainDisconnected;
        }

        return SaleSaveOutcome.Saved;
    }

    private static void DisconnectCoinSaleSides(ShopPurchase purchase)
    {
        purchase.Buyer.DisconnectWithoutSave(purchase.Buyer.Account?.GetId() ?? Guid.Empty, purchase.OperationId);
        purchase.Seller.DisconnectWithoutSave(purchase.Seller.Account?.GetId() ?? Guid.Empty, purchase.OperationId);
        if (purchase.Seller.ShopStorage is not null)
        {
            purchase.Seller.ShopStorage.StoreOpen = false;
        }
    }

    private static ItemStorage? ActualStorageOf(ItemStorage? storage) => storage is ItemStorageAdapter adapter ? adapter.ActualStorage : storage;

    /// <summary>
    /// Places a bought item in the buyer's bag at <paramref name="initialSlot"/>, retrying another free slot
    /// if the bag changed after the payment. Returns <see langword="false"/> if no slot is available.
    /// </summary>
    internal static async ValueTask<bool> TryPlaceInBuyerBagAsync(Player buyer, Item item, byte initialSlot)
    {
        if (buyer.Inventory is not { } inventory)
        {
            return false;
        }

        item.ItemSlot = initialSlot;
        if (await inventory.AddItemAsync(item).ConfigureAwait(false))
        {
            return true;
        }

        if (inventory.CheckInvSpace(item) is { } retrySlot && retrySlot != initialSlot)
        {
            item.ItemSlot = (byte)retrySlot;
            if (await inventory.AddItemAsync(item).ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }

    private static async ValueTask UndoSaleAsync(ShopPurchase purchase, Item item, byte storeSlot)
    {
        var (buyer, seller, price) = (purchase.Buyer, purchase.Seller, purchase.Price);
        await buyer.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
        buyer.PersistenceContext.Detach(item);
        item.SetStorePrice(price);

        // The payment goes back first: as long as it's in the inventory of the seller, the context of the seller would
        // find it there when it takes the item back.
        await ItemShopCurrencyExchange.UndoAsync(purchase).ConfigureAwait(false);

        // The store is open, and an open store takes no item; it is closed for the moment the item goes back.
        var wasOpen = seller.ShopStorage!.StoreOpen;
        seller.ShopStorage.StoreOpen = false;
        try
        {
            if (!await seller.ShopStorage.AddItemAsync(storeSlot, item).ConfigureAwait(false))
            {
                buyer.Logger.LogCritical("The item {Item} of the sale which wasn't written couldn't go back into store slot {Slot} of {Seller}.", item, storeSlot, seller.Name);
            }
        }
        finally
        {
            seller.ShopStorage.StoreOpen = wasOpen;
        }

        seller.PersistenceContext.TakeOver(item, purchase.TradeContext);
        if (price.Kind == ShopPriceKind.Zen)
        {
            seller.TryRemoveMoney(purchase.SellerProceeds);
            buyer.TryAddMoney(price.Amount);
            await buyer.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
        }
    }

    private static (Player First, Player Second) OrderPlayersForPersistenceLock(Player a, Player b)
    {
        var idA = a.SelectedCharacter?.Id ?? Guid.Empty;
        var idB = b.SelectedCharacter?.Id ?? Guid.Empty;
        var cmp = idA.CompareTo(idB);
        if (cmp == 0)
        {
            cmp = RuntimeHelpers.GetHashCode(a).CompareTo(RuntimeHelpers.GetHashCode(b));
        }

        return cmp <= 0 ? (a, b) : (b, a);
    }

    private static async ValueTask<bool> TrySaveBeforeSaleInsideLockAsync(Player player, Player buyer)
    {
        try
        {
            return await player.SaveProgressAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            buyer.Logger.LogError(ex, "{Player} can't be saved; the personal store sale to {Buyer} is refused.", player.Name, buyer.Name);
        }

        return false;
    }

    private async ValueTask ShowPaymentFailedAsync(Player player, Player seller, ShopPrice price, ShopPaymentResult paymentResult)
    {
        var isZen = price.Kind == ShopPriceKind.Zen;
        switch (paymentResult)
        {
            case ShopPaymentResult.LackOfCurrency when isZen:
                await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(seller, ItemBuyResult.LackOfMoney, null)).ConfigureAwait(false);
                break;
            case ShopPaymentResult.LackOfCurrency:
                // The client shows a message about zen for the result, so we tell the actual price.
                await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(seller, ItemBuyResult.LackOfPriceCurrency, null)).ConfigureAwait(false);
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.PlayerShopNotEnoughCurrency), price.Amount, player.GetCurrencyName(price)).ConfigureAwait(false);
                break;
            case ShopPaymentResult.ExactAmountNotPayable:
                await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(seller, ItemBuyResult.LackOfPriceCurrency, null)).ConfigureAwait(false);
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.PlayerShopItemPriceNotPayableExactly), price.Amount, player.GetCurrencyName(price)).ConfigureAwait(false);
                break;
            case ShopPaymentResult.SellerOverflow:
            case ShopPaymentResult.SellerInventoryFull:
                await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(seller, ItemBuyResult.MoneyOverflowOrNotEnoughSpace, null)).ConfigureAwait(false);
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.SellerInventoryFull)).ConfigureAwait(false);
                break;
            case ShopPaymentResult.Pending:
                // Outcome is uncertain (buyer SavesDisabled): do not deliver, remove, or claim no coins were taken.
                await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(seller, ItemBuyResult.Undefined, null)).ConfigureAwait(false);
                break;
            default:
                await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(p => p.ShowResultAsync(seller, ItemBuyResult.Undefined, null)).ConfigureAwait(false);
                break;
        }
    }
}
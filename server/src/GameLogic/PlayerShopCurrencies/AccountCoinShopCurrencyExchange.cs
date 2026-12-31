// <copyright file="AccountCoinShopCurrencyExchange.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns.OfflineTrade;
using HNMO.Persistence;

/// <summary>
/// Pays prices in account coins (WCoin C, WCoin P, Goblin Points), by transferring them from the account
/// of the buyer to the one of the seller.
/// </summary>
/// <remarks>
/// The pending coin grants of the buyer are applied first, so the balance is up to date. The buyer debit and
/// the seller's pending ledger <see cref="CashShopCoinGrant"/> are saved atomically in the buyer's transaction,
/// and the online seller is signaled on its own asynchronous flow to apply the grant under its own lock (see
/// the lock order invariant of <c>PlayerPersistence</c>). The seller's account entity and persistence context
/// are never mutated from the buyer's flow.
/// </remarks>
public sealed class AccountCoinShopCurrencyExchange : IShopCurrencyExchange
{
    private const string GrantedBy = "Player store";

    /// <inheritdoc />
    public ShopPaymentResult CheckFunds(Player buyer, ShopPrice price)
    {
        if (price.CoinType is not { } coinType || price.Amount <= 0 || buyer.Account is not { } account)
        {
            return ShopPaymentResult.Failed;
        }

        return account.GetCashShopCoins(coinType) < price.Amount ? ShopPaymentResult.LackOfCurrency : ShopPaymentResult.Success;
    }

    /// <inheritdoc />
    public async ValueTask<ShopPaymentResult> TryPayAsync(ShopPurchase purchase)
    {
        if (purchase.Price.CoinType is not { } coinType
            || purchase.Price.Amount <= 0
            || purchase.OperationId == Guid.Empty
            || purchase.Buyer.Account is not { } buyerAccount
            || purchase.Seller.Account is not { } sellerAccount
            || ReferenceEquals(purchase.Buyer, purchase.Seller)
            || ReferenceEquals(buyerAccount, sellerAccount)
            || (buyerAccount.GetId() != Guid.Empty && buyerAccount.GetId() == sellerAccount.GetId()))
        {
            return ShopPaymentResult.Failed;
        }

        var receiptRef = $"playerstore-buy:{purchase.OperationId:N}";
        var sellerRef = $"playerstore:{purchase.OperationId:N}";
        var ownsAttempt = PlayerStorePendingSaleStore.TryBeginActiveAttempt(purchase.OperationId);
        ShopPaymentResult buyerResult;
        try
        {
            buyerResult = await purchase.Buyer.RunPersistenceExclusiveAsync(async () =>
            {
                if (await purchase.Buyer.PersistenceContext.GetCashShopCoinGrantByReferenceAsync(sellerRef).ConfigureAwait(false) is not null
                    || await purchase.Buyer.PersistenceContext.GetCashShopCoinGrantByReferenceAsync(receiptRef).ConfigureAwait(false) is not null)
                {
                    purchase.Buyer.Logger.LogWarning("Refused duplicate player store coin payment {Reference} from {buyer} to {seller}.", sellerRef, purchase.Buyer, purchase.Seller);
                    return ShopPaymentResult.Failed;
                }

                await purchase.Buyer.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);

                var buyerBalance = buyerAccount.GetCashShopCoins(coinType);
                if (buyerBalance < purchase.Price.Amount)
                {
                    return ShopPaymentResult.LackOfCurrency;
                }

                var sellerProceeds = OfflineTradePlugIn.GetSellerProceeds(purchase.Seller, purchase.Price.Amount);
                var sellerBalance = sellerAccount.GetCashShopCoins(coinType);
                if ((long)sellerBalance + sellerProceeds > int.MaxValue)
                {
                    return ShopPaymentResult.SellerOverflow;
                }

                // Write-ahead reservation locks the seller's store item/slot before debiting or saving so crashes and
                // uncertain commits can be reconciled against receiptRef / sellerRef.
                var pendingSale = new PendingPlayerStoreSale
                {
                    OperationId = purchase.OperationId,
                    ReceiptReference = receiptRef,
                    SellerGrantReference = sellerRef,
                    BuyerAccountId = buyerAccount.GetId(),
                    BuyerCharacterId = purchase.Buyer.SelectedCharacter?.GetId() ?? Guid.Empty,
                    BuyerLogin = buyerAccount.LoginName ?? string.Empty,
                    BuyerCharacterName = purchase.Buyer.SelectedCharacter?.Name ?? string.Empty,
                    SellerAccountId = sellerAccount.GetId(),
                    SellerCharacterId = purchase.Seller.SelectedCharacter?.GetId() ?? Guid.Empty,
                    SellerLogin = sellerAccount.LoginName ?? string.Empty,
                    SellerCharacterName = purchase.Seller.SelectedCharacter?.Name ?? string.Empty,
                    ItemId = purchase.Item?.GetId() ?? Guid.Empty,
                    ItemSerial = purchase.Item?.Serial,
                    ItemSlot = purchase.ItemSlot ?? purchase.Item?.ItemSlot ?? 0,
                    CoinType = coinType,
                    Price = purchase.Price.Amount,
                    SellerProceeds = sellerProceeds,
                    CreatedAtUtc = DateTime.UtcNow,
                    State = PendingPlayerStoreSaleState.Pending,
                };
                if (!PlayerStorePendingSaleStore.TryRecordPending(pendingSale, purchase.Buyer.Logger))
                {
                    purchase.Buyer.Logger.LogWarning("Refused player store coin payment {Reference}: item/slot already locked or store reservation state invalid.", sellerRef);
                    return ShopPaymentResult.Failed;
                }

                if (!buyerAccount.TrySubtractCashShopCoins(coinType, purchase.Price.Amount))
                {
                    PlayerStorePendingSaleStore.Remove(purchase.OperationId);
                    return ShopPaymentResult.LackOfCurrency;
                }

                var receipt = CashShopBalanceReceipt.Record(purchase.Buyer.PersistenceContext, buyerAccount, coinType, -purchase.Price.Amount, CashShopBalanceReason.PlayerStorePurchase, purchase.Seller.SelectedCharacter?.Name);
                if (receipt is not null)
                {
                    receipt.Reference = receiptRef;
                }

                purchase.SellerProceeds = sellerProceeds;

                var sellerGrant = sellerProceeds > 0
                    ? CashShopCoinExtensions.CreatePendingCoinGrant(
                        purchase.Buyer.PersistenceContext,
                        sellerAccount.GetId(),
                        coinType,
                        sellerProceeds,
                        CashShopBalanceReason.PlayerStoreSale,
                        GrantedBy,
                        "playerstore",
                        purchase.Buyer.SelectedCharacter?.Name,
                        sellerRef)
                    : null;
                bool saved;
                var uncertain = false;
                try
                {
                    saved = await purchase.Buyer.SaveProgressAsync().ConfigureAwait(false);
                }
                catch (PersistenceConflictException ex)
                {
                    purchase.Buyer.Logger.LogWarning(ex, "Persistence conflict saving the account of {buyer} after paying {price} {coinType} in the store of {seller}.", purchase.Buyer, purchase.Price.Amount, coinType, purchase.Seller);
                    saved = false;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    purchase.Buyer.Logger.LogError(
                        ex,
                        "Uncertain failure saving the account of {buyer} after paying {price} {coinType} in the store of {seller}; disconnecting buyer without saving and keeping pending sale {OpId}, receipt {ReceiptRef}, and seller grant {SellerRef} for reconciliation.",
                        purchase.Buyer,
                        purchase.Price.Amount,
                        coinType,
                        purchase.Seller,
                        purchase.OperationId,
                        receipt?.Reference,
                        sellerRef);
                    purchase.Buyer.DisconnectWithoutSave(buyerAccount.GetId(), purchase.OperationId);
                    uncertain = true;
                    saved = false;
                }

                if (!saved)
                {
                    if (uncertain || purchase.Buyer.SavesDisabled)
                    {
                        if (!uncertain)
                        {
                            // H2 fail-safe: uncertain coordinated commit (SaveWithCoordinatedCoinsAsync disables saves and returns false).
                            // Keep PendingPlayerStoreSale, receipt, and seller grant for DB-proof reconciliation.
                            purchase.Buyer.Logger.LogError(
                                "Couldn't confirm the save of {buyer} after paying {price} {coinType} in the store of {seller} (SavesDisabled); keeping pending sale {OpId}, receipt {ReceiptRef}, and seller grant {SellerRef} for reconciliation.",
                                purchase.Buyer,
                                purchase.Price.Amount,
                                coinType,
                                purchase.Seller,
                                purchase.OperationId,
                                receipt?.Reference,
                                sellerRef);
                        }

                        return ShopPaymentResult.Pending;
                    }

                    if (!CashShopCoinExtensions.TryRestoreOrQueueCashShopCoins(
                            purchase.Buyer.PersistenceContext,
                            buyerAccount,
                            coinType,
                            purchase.Price.Amount,
                            CashShopBalanceReason.PlayerStorePurchase,
                            GrantedBy,
                            "playerstore-refund",
                            purchase.Seller.SelectedCharacter?.Name,
                            purchase.Buyer.Logger,
                            $"playerstore-refund:{purchase.OperationId:N}"))
                    {
                        purchase.Buyer.Logger.LogError("Couldn't restore {price} {coinType} directly to {buyer} after a failed personal store save; queued as a pending grant.", purchase.Price.Amount, coinType, purchase.Buyer);
                    }

                    await CashShopBalanceReceipt.RemoveAsync(purchase.Buyer.PersistenceContext, receipt).ConfigureAwait(false);
                    await CashShopBalanceReceipt.RemoveAsync(purchase.Buyer.PersistenceContext, sellerGrant).ConfigureAwait(false);
                    PlayerStorePendingSaleStore.Remove(purchase.OperationId);
                    return ShopPaymentResult.Failed;
                }

                // When called directly without an item transfer (unit tests), clear the reservation immediately.
                // When called from BuyRequestAction, BuyRequestAction removes it only after SaveSaleAsync commits.
                if (purchase.Item is null)
                {
                    PlayerStorePendingSaleStore.Remove(purchase.OperationId);
                }

                return ShopPaymentResult.Success;
            }).ConfigureAwait(false);
        }
        finally
        {
            if (ownsAttempt)
            {
                PlayerStorePendingSaleStore.EndActiveAttempt(purchase.OperationId);
            }
        }

        if (buyerResult != ShopPaymentResult.Success)
        {
            return buyerResult;
        }

        var seller = purchase.Seller;
        _ = DetachedTask.Run(async () =>
        {
            try
            {
                await seller.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                seller.Logger.LogWarning(ex, "Couldn't apply the pending player store coin grant to {seller} right away; it remains pending.", seller);
            }
        });

        purchase.Buyer.Logger.LogInformation("{buyer} paid {price} {coinType} to {seller} for an item of the player store (pending ledger grant).", purchase.Buyer, purchase.Price.Amount, coinType, purchase.Seller);
        return ShopPaymentResult.Success;
    }

    /// <inheritdoc />
    public ValueTask NotifySellerAsync(ShopPurchase purchase)
    {
        return purchase.Seller.ShowLocalizedBlueMessageAsync(
            nameof(PlayerMessage.PlayerShopCoinsReceived),
            purchase.SellerProceeds,
            purchase.Seller.GetCurrencyName(purchase.Price));
    }

    /// <inheritdoc />
    public ValueTask NotifyBuyerAsync(ShopPurchase purchase)
    {
        return purchase.Buyer.ShowLocalizedBlueMessageAsync(
            nameof(PlayerMessage.PlayerShopCoinsPaid),
            purchase.Price.Amount,
            purchase.Buyer.GetCurrencyName(purchase.Price));
    }
}

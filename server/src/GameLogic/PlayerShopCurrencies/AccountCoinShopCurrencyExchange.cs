// <copyright file="AccountCoinShopCurrencyExchange.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

using HNMO.GameLogic.CashShop;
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
        if (price.CoinType is not { } coinType || buyer.Account is not { } account)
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
            || purchase.Buyer.Account is not { } buyerAccount
            || purchase.Seller.Account is not { } sellerAccount)
        {
            return ShopPaymentResult.Failed;
        }

        await purchase.Buyer.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);

        var buyerBalance = buyerAccount.GetCashShopCoins(coinType);
        if (buyerBalance < purchase.Price.Amount)
        {
            return ShopPaymentResult.LackOfCurrency;
        }

        var sellerBalance = sellerAccount.GetCashShopCoins(coinType);
        if ((long)sellerBalance + purchase.Price.Amount > int.MaxValue)
        {
            return ShopPaymentResult.SellerOverflow;
        }

        if (!buyerAccount.TrySubtractCashShopCoins(coinType, purchase.Price.Amount))
        {
            return ShopPaymentResult.LackOfCurrency;
        }

        var receipt = CashShopBalanceReceipt.Record(purchase.Buyer.PersistenceContext, buyerAccount, coinType, -purchase.Price.Amount, CashShopBalanceReason.PlayerStorePurchase, purchase.Seller.SelectedCharacter?.Name);
        var sellerGrant = CashShopCoinExtensions.CreatePendingCoinGrant(
            purchase.Buyer.PersistenceContext,
            sellerAccount.GetId(),
            coinType,
            purchase.Price.Amount,
            CashShopBalanceReason.PlayerStoreSale,
            GrantedBy,
            "playerstore",
            purchase.Buyer.SelectedCharacter?.Name);
        bool saved;
        try
        {
            saved = await purchase.Buyer.SaveProgressAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            purchase.Buyer.Logger.LogError(ex, "Couldn't save the account of {buyer} after paying {price} {coinType} in the store of {seller}.", purchase.Buyer, purchase.Price.Amount, coinType, purchase.Seller);
            saved = false;
        }

        if (!saved)
        {
            if (!CashShopCoinExtensions.TryRestoreOrQueueCashShopCoins(
                    purchase.Buyer.PersistenceContext,
                    buyerAccount,
                    coinType,
                    purchase.Price.Amount,
                    CashShopBalanceReason.PlayerStorePurchase,
                    GrantedBy,
                    "playerstore-refund",
                    purchase.Seller.SelectedCharacter?.Name))
            {
                purchase.Buyer.Logger.LogError("Couldn't restore {price} {coinType} directly to {buyer} after a failed personal store save; queued as a pending grant.", purchase.Price.Amount, coinType, purchase.Buyer);
            }

            await CashShopBalanceReceipt.RemoveAsync(purchase.Buyer.PersistenceContext, receipt).ConfigureAwait(false);
            await CashShopBalanceReceipt.RemoveAsync(purchase.Buyer.PersistenceContext, sellerGrant).ConfigureAwait(false);
            return ShopPaymentResult.Failed;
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
            purchase.Price.Amount,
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

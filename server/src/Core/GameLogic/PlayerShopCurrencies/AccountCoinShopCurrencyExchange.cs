// <copyright file="AccountCoinShopCurrencyExchange.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Pays with the coins of the accounts, and writes a receipt for each of both.</summary>
/// <remarks>
/// The seller gets the coins at once, and they are saved together with the item. If its account has no room for them, the receipt waits like
/// any other grant of coins. It's marked as applied in the same save as the coins, so nobody is paid twice, even if the server stops.
/// </remarks>
/// <param name="buyer">The buyer.</param>
/// <param name="seller">The seller.</param>
/// <param name="price">The price.</param>
internal sealed class AccountCoinShopCurrencyExchange(Player buyer, Player seller, ShopPrice price) : IShopCurrencyExchange
{
    private readonly CashShopCoinType _coinType = price.CoinType!.Value;
    private readonly List<(Player Player, int Amount, CashShopCoinGrant? Receipt)> _changes = [];
    private bool _isWaiting;

    /// <inheritdoc />
    public IReadOnlyCollection<Item> PaidItems => [];

    /// <inheritdoc />
    public ValueTask<ItemBuyResult?> GetRefusalAsync()
    {
        if (buyer.Account!.GetCoins(this._coinType) < price.Amount)
        {
            buyer.ShowMessage(() => ShopPrices.GetLack(price));
            return new(ItemBuyResult.LackOfPriceCurrency);
        }

        return new((ItemBuyResult?)null);
    }

    /// <inheritdoc />
    public ValueTask<bool> PayAsync()
        => new(this.TryChange(buyer, -price.Amount, CashShopBalanceReason.PlayerStorePurchase, seller) && (this.TryChange(seller, price.Amount, CashShopBalanceReason.PlayerStoreSale, buyer) || this.TryLetWait()));

    /// <inheritdoc />
    public async ValueTask TakeBackAsync()
    {
        foreach (var (player, amount, receipt) in this._changes)
        {
            player.Account!.TryChangeCoins(this._coinType, -amount, out _);
            await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, receipt).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void ShowPayment()
    {
        buyer.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.PlayerShopCoinsPaid, price.Amount, ShopPrices.GetCurrencyName(price)));
        seller.ShowMessage(() => this._isWaiting
            ? string.Format(
                CultureInfo.InvariantCulture,
                seller.GetText("{0} {1} of your sale wait until your account has room for them.", "{0} {1} tiền bán hàng đang chờ đến khi tài khoản của bạn còn chỗ."),
                price.Amount,
                ShopPrices.GetCurrencyName(price))
            : string.Format(CultureInfo.InvariantCulture, PlayerMessage.PlayerShopCoinsReceived, price.Amount, ShopPrices.GetCurrencyName(price)));
    }

    /// <summary>Keeps the sale until the account of the seller has room for the coins.</summary>
    private bool TryLetWait()
    {
        if (seller.Account is not { } account)
        {
            return false;
        }

        this._isWaiting = true;
        this._changes.Add((seller, 0, CashShopBalanceReceipt.Record(seller.PersistenceContext, account, (this._coinType, price.Amount), CashShopBalanceReason.PlayerStoreSale, buyer.Name, seller.GameContext.Clock.UtcNow, isApplied: false)));
        return true;
    }

    private bool TryChange(Player player, int amount, CashShopBalanceReason reason, Player other)
    {
        if (player.Account is not { } account || (amount < 0 && account.GetCoins(this._coinType) < -amount) || !account.TryChangeCoins(this._coinType, amount, out var change))
        {
            return false;
        }

        this._changes.Add((player, change, CashShopBalanceReceipt.Record(player.PersistenceContext, account, (this._coinType, change), reason, other.Name, player.GameContext.Clock.UtcNow)));
        return true;
    }
}

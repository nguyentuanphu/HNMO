// <copyright file="ZenShopCurrencyExchange.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Pays with the usual money.</summary>
/// <param name="buyer">The buyer.</param>
/// <param name="seller">The seller.</param>
/// <param name="amount">The price.</param>
internal sealed class ZenShopCurrencyExchange(Player buyer, Player seller, int amount) : IShopCurrencyExchange
{
    private bool _isPaid;
    private bool _isEarned;

    /// <inheritdoc />
    public IReadOnlyCollection<Item> PaidItems => [];

    /// <inheritdoc />
    public ValueTask<ItemBuyResult?> GetRefusalAsync()
    {
        if (buyer.Money < amount)
        {
            return new(ItemBuyResult.LackOfMoney);
        }

        return new((long)seller.Money + amount > seller.MaximumMoney ? ItemBuyResult.MoneyOverflowOrNotEnoughSpace : null);
    }

    /// <inheritdoc />
    public ValueTask<bool> PayAsync()
    {
        this._isPaid = buyer.TryRemoveMoney(amount);
        this._isEarned = this._isPaid && seller.TryAddMoney(amount);
        return new(this._isEarned);
    }

    /// <inheritdoc />
    public ValueTask TakeBackAsync()
    {
        buyer.TryRemoveMoney(this._isPaid ? -amount : 0);
        seller.TryRemoveMoney(this._isEarned ? amount : 0);
        return default;
    }

    /// <inheritdoc />
    /// <remarks>Money is shown whenever it changes.</remarks>
    public void ShowPayment()
    {
    }
}

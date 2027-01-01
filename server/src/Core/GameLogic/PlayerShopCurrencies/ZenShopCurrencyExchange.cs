// <copyright file="ZenShopCurrencyExchange.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Pays with the usual money, recording exact seller proceeds at payment time so refunds never depend on a later fee-rate change.</summary>
/// <param name="buyer">The buyer.</param>
/// <param name="seller">The seller.</param>
/// <param name="amount">The gross price paid by the buyer.</param>
/// <param name="sellerProceedsCalculator">Optional fee calculator returning net seller proceeds for <paramref name="amount"/>.</param>
internal sealed class ZenShopCurrencyExchange(Player buyer, Player seller, int amount, Func<int, int>? sellerProceedsCalculator = null) : IShopCurrencyExchange
{
    private bool _isPaid;
    private bool _isEarned;
    private int _recordedSellerProceeds;

    /// <inheritdoc />
    public IReadOnlyCollection<Item> PaidItems => [];

    /// <summary>Gets the exact seller proceeds recorded when payment ran.</summary>
    public int RecordedSellerProceeds => this._recordedSellerProceeds;

    /// <inheritdoc />
    public ValueTask<ItemBuyResult?> GetRefusalAsync()
    {
        if (buyer.Money < amount)
        {
            return new(ItemBuyResult.LackOfMoney);
        }

        var proceeds = this.ComputeSellerProceeds();
        return new((long)seller.Money + proceeds > seller.MaximumMoney ? ItemBuyResult.MoneyOverflowOrNotEnoughSpace : null);
    }

    /// <inheritdoc />
    public ValueTask<bool> PayAsync()
    {
        var proceeds = this.ComputeSellerProceeds();
        this._isPaid = buyer.TryRemoveMoney(amount);
        this._isEarned = this._isPaid && seller.TryAddMoney(proceeds);
        this._recordedSellerProceeds = this._isEarned ? proceeds : 0;
        return new(this._isEarned);
    }

    /// <inheritdoc />
    public ValueTask TakeBackAsync()
    {
        buyer.TryRemoveMoney(this._isPaid ? -amount : 0);
        seller.TryRemoveMoney(this._isEarned ? this._recordedSellerProceeds : 0);
        this._isPaid = false;
        this._isEarned = false;
        this._recordedSellerProceeds = 0;
        return default;
    }

    /// <inheritdoc />
    /// <remarks>Money is shown whenever it changes.</remarks>
    public void ShowPayment()
    {
    }

    private int ComputeSellerProceeds()
    {
        if (sellerProceedsCalculator is null)
        {
            return amount;
        }

        return Math.Clamp(sellerProceedsCalculator(amount), 0, amount);
    }
}

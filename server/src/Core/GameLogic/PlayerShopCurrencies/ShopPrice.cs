// <copyright file="ShopPrice.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>A price in a personal store.</summary>
/// <param name="Amount">The amount.</param>
/// <param name="Item">The kind of item with which it's paid, if any.</param>
/// <param name="CoinType">The kind of coin with which it's paid, if any.</param>
public readonly record struct ShopPrice(int Amount, ItemDefinition? Item = null, CashShopCoinType? CoinType = null)
{
    /// <summary>Gets a value indicating whether it's paid with the usual money.</summary>
    public bool IsMoney => this.Item is null && this.CoinType is null;

    /// <summary>Gets the price of an item.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The price; <c>null</c> if it has none.</returns>
    public static ShopPrice? Of(Item item)
        => item.StorePrice is { } amount ? new(amount, item.StorePriceItemDefinition, item.StorePriceCoinType) : null;

    /// <summary>Changes the price of an item.</summary>
    /// <param name="item">The item.</param>
    /// <param name="price">The price; <c>null</c> for none.</param>
    public static void Set(Item item, ShopPrice? price)
        => (item.StorePrice, item.StorePriceItemDefinition, item.StorePriceCoinType) = (price?.Amount, price?.Item, price?.CoinType);
}

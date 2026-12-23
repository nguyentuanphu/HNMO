// <copyright file="PlayerShopPriceEncoding.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.PlayerShop;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlayerShopCurrencies;

/// <summary>Converts prices of personal shops to the three numbers which the client knows, and back.</summary>
public static class PlayerShopPriceEncoding
{
    private const ushort FirstCoin = 0xFFF0;

    /// <summary>Gets the number of a kind of item with which something is paid.</summary>
    /// <param name="priceItem">The kind of item.</param>
    /// <returns>The number.</returns>
    public static ushort GetPriceItemType(ItemDefinition priceItem) => (ushort)((priceItem.Group << 12) | (priceItem.Number & 0x0FFF));

    /// <summary>Gets the number of a kind of coin with which something is paid.</summary>
    /// <param name="coinType">The kind of coin.</param>
    /// <returns>The number.</returns>
    public static ushort GetPriceItemType(CashShopCoinType coinType) => (ushort)(FirstCoin + (int)coinType);

    /// <summary>Converts a price for the client.</summary>
    /// <param name="price">The price.</param>
    /// <returns>The amount of money or coins, what is paid with, and the number of items.</returns>
    public static (uint MoneyPrice, ushort PriceItemType, ushort RequiredItemAmount) Encode(ShopPrice price)
    {
        if (price.CoinType is { } coin)
        {
            return ((uint)price.Amount, GetPriceItemType(coin), 0);
        }

        return price.Item is { } item ? (0u, GetPriceItemType(item), (ushort)price.Amount) : ((uint)price.Amount, (ushort)0, (ushort)0);
    }

    /// <summary>Converts a price from the client.</summary>
    /// <param name="moneyPrice">The amount of money or coins. If it's too big for a price, that becomes negative.</param>
    /// <param name="priceItemType">What is paid with.</param>
    /// <param name="requiredItemAmount">The number of items.</param>
    /// <param name="gameConfiguration">The configuration.</param>
    /// <returns>The price; <c>null</c> if there is no such item, or if it's none of it.</returns>
    public static ShopPrice? Decode(uint moneyPrice, ushort priceItemType, ushort requiredItemAmount, GameConfiguration gameConfiguration)
    {
        var amount = unchecked((int)moneyPrice);
        if (priceItemType == 0)
        {
            return new(amount);
        }

        if (priceItemType >= FirstCoin && Enum.IsDefined((CashShopCoinType)(priceItemType - FirstCoin)))
        {
            return new(amount, CoinType: (CashShopCoinType)(priceItemType - FirstCoin));
        }

        return requiredItemAmount > 0 && gameConfiguration.Items.FirstOrDefault(x => GetPriceItemType(x) == priceItemType) is { } item
            ? new(requiredItemAmount, item)
            : null;
    }
}

// <copyright file="LowStorePrice.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

using HNMO.DataModel.Configuration.Items;

/// <summary>
/// Finds prices in a player store which are probably typing errors, e.g. with missing zeros.
/// </summary>
public static class LowStorePrice
{
    /// <summary>A valuable item for this amount of zen or less is probably a mistake.</summary>
    public const int LowZen = 10_000;

    private const byte ValuableLevel = 7;

    private static readonly ItemPriceCalculator PriceCalculator = new();

    /// <summary>
    /// Determines whether the price is probably a mistake: a merchant would pay more zen for the item,
    /// or a valuable item costs next to nothing.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="price">The price.</param>
    /// <returns><c>true</c>, if the player should have a second look at the price.</returns>
    /// <remarks>A price in items, e.g. one jewel, is usual and never reported.</remarks>
    public static bool IsSuspicious(Item item, ShopPrice price)
    {
        if (price.Amount <= 0 || item.Definition is null)
        {
            return false;
        }

        return price.Kind switch
        {
            ShopPriceKind.Zen => (price.Amount <= LowZen && IsValuable(item)) || price.Amount < PriceCalculator.CalculateSellingPrice(item),
            ShopPriceKind.AccountCoin => price.Amount == 1 && IsValuable(item),
            _ => false,
        };
    }

    private static bool IsValuable(Item item)
        => item.Level >= ValuableLevel
           || item.SocketCount > 0
           || item.ItemSetGroups.Count > 0
           || item.ItemOptions.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent)
           || item.Definition?.ItemSlot?.ItemSlots.Contains(InventoryConstants.WingsSlot) == true;
}

// <copyright file="CashShopProductExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>Finds products, and makes items of them.</summary>
public static class CashShopProductExtensions
{
    /// <summary>Finds the product which waits in a storage.</summary>
    /// <param name="shop">The settings of the shop.</param>
    /// <param name="item">The entry of the storage.</param>
    /// <returns>The product; <c>null</c> if the shop doesn't have it any more.</returns>
    /// <remarks>Unconfirmed: if several packages have the same product, the first one counts.</remarks>
    public static CashShopProduct? FindProduct(this CashShopConfiguration shop, CashShopStorageItem item)
        => shop.Packages.SelectMany(x => x.Products).FirstOrDefault(x => x.ProductSequence == item.ProductSequence && x.PriceSequence == item.PriceSequence);

    /// <summary>Makes the items of a product.</summary>
    /// <param name="product">The product.</param>
    /// <returns>The items, which aren't in any storage yet.</returns>
    /// <remarks>
    /// The pieces of an item which can be stacked are put on as few stacks as possible. Otherwise each piece is an item of its own. They have no
    /// options and no skill.
    /// </remarks>
    public static IReadOnlyList<Item> CreateItems(this CashShopProduct product)
    {
        if (product.ItemDefinition is not { } definition)
        {
            return [];
        }

        var result = new List<Item>();
        var left = Math.Max(1, product.Quantity);
        while (left > 0)
        {
            var item = new TemporaryItem { Definition = definition, Level = product.ItemLevel, Durability = Math.Max((byte)1, definition.Durability) };
            if (definition.MaximumSockets > 0)
            {
                item.SocketCount = definition.MaximumSockets;
            }

            var pieces = 1;
            if (!item.IsWearable())
            {
                pieces = Math.Min(left, item.MaximumStackSize());
                item.Durability = pieces;
            }

            left -= pieces;
            result.Add(item);
        }

        return result;
    }
}

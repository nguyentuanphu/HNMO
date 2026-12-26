// <copyright file="CashShopProductExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using HNMO.DataModel.Configuration.Items;

/// <summary>
/// Extensions for the products of the cash shop.
/// </summary>
public static class CashShopProductExtensions
{
    /// <summary>
    /// Determines whether the product can be delivered into the inventory when a player uses it.
    /// </summary>
    /// <remarks>
    /// A product can't be delivered without an item definition. A time-limited product is delivered as an item with an
    /// end (see <see cref="Item.ExpiresAtUtc"/>), or as an effect which starts at once if its item is a boost.
    /// A time-limited stack of pieces isn't supported.
    /// On a game server, <see cref="CashShopProductDelivery.CanDeliver"/> decides, because an
    /// <see cref="PlugIns.ICashShopProductDeliveryPlugIn"/> may deliver the product instead. Without
    /// the plugins, e.g. when initializing the catalog, this is the best approximation.
    /// </remarks>
    /// <param name="product">The product.</param>
    /// <returns><c>true</c>, if the product can be delivered; otherwise, <c>false</c>.</returns>
    public static bool CanBeDelivered(this CashShopProduct product)
    {
        return product.ItemDefinition is { IsActive: true } definition
            && product.Duration >= TimeSpan.Zero
            && (product.Duration == TimeSpan.Zero || product.IsTimedBoost() || !definition.IsStackablePiece());
    }

    /// <summary>
    /// Determines whether the product can be delivered without support for time-limited products, as before that was
    /// added. The updates which add items to an existing database use it to decide which packages they put on sale, so
    /// that an existing server doesn't sell time-limited products until its host turns them on.
    /// </summary>
    /// <param name="product">The product.</param>
    /// <returns><c>true</c>, if the product isn't time-limited and can be delivered; otherwise, <c>false</c>.</returns>
    public static bool CanBeDeliveredPermanently(this CashShopProduct product)
    {
        return product.Duration == TimeSpan.Zero && product.CanBeDelivered();
    }

    /// <summary>
    /// Determines whether the product is a boost for a time, e.g. a seal for seven days. Its effect starts when the
    /// player uses the product, instead of an item in the inventory.
    /// </summary>
    /// <param name="product">The product.</param>
    /// <returns><c>true</c>, if the product is a boost for a time; otherwise, <c>false</c>.</returns>
    public static bool IsTimedBoost(this CashShopProduct product)
    {
        return product.Duration > TimeSpan.Zero && product.ItemDefinition?.ConsumeEffect is not null;
    }

    private static bool IsStackablePiece(this ItemDefinition definition)
    {
        return definition.ItemSlot is null && definition.Durability > 1;
    }
}

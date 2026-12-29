// <copyright file="CashShopBoughtProduct.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Collections.Concurrent;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;

/// <summary>Immutable snapshot of a purchased cash-shop product captured at buy time so later catalog edits or removals do not alter waiting purchases.</summary>
/// <param name="ProductSequence">The product sequence number.</param>
/// <param name="PriceSequence">The price option sequence number.</param>
/// <param name="ItemDefinition">The item definition captured at purchase time.</param>
/// <param name="ItemLevel">The item level captured at purchase time.</param>
/// <param name="Quantity">The quantity captured at purchase time.</param>
/// <param name="Duration">The duration captured at purchase time.</param>
public sealed record CashShopBoughtProduct(
    int ProductSequence,
    int PriceSequence,
    ItemDefinition? ItemDefinition,
    byte ItemLevel,
    int Quantity,
    TimeSpan Duration)
{
    private static readonly ConcurrentDictionary<Guid, CashShopBoughtProduct> Snapshots = new();

    /// <summary>Captures and stores an immutable snapshot for <paramref name="storageItemId"/>.</summary>
    /// <param name="storageItemId">The owning <see cref="HNMO.DataModel.Entities.CashShopStorageItem.Id"/>.</param>
    /// <param name="product">The catalog product at purchase time.</param>
    /// <returns>The stored snapshot.</returns>
    public static CashShopBoughtProduct Capture(Guid storageItemId, CashShopProduct product)
    {
        ArgumentNullException.ThrowIfNull(product);
        var snapshot = new CashShopBoughtProduct(
            product.ProductSequence,
            product.PriceSequence,
            product.ItemDefinition,
            product.ItemLevel,
            product.Quantity,
            product.Duration);
        Snapshots[storageItemId] = snapshot;
        return snapshot;
    }

    /// <summary>Attempts to retrieve the immutable snapshot for <paramref name="storageItemId"/>.</summary>
    /// <param name="storageItemId">The storage item identifier.</param>
    /// <param name="snapshot">The stored snapshot, if present.</param>
    /// <returns><c>true</c> if found; otherwise, <c>false</c>.</returns>
    public static bool TryGet(Guid storageItemId, out CashShopBoughtProduct? snapshot)
        => Snapshots.TryGetValue(storageItemId, out snapshot);

    /// <summary>Removes the snapshot associated with <paramref name="storageItemId"/>.</summary>
    /// <param name="storageItemId">The storage item identifier.</param>
    public static void Remove(Guid storageItemId) => Snapshots.TryRemove(storageItemId, out _);

    /// <summary>Materializes a detached <see cref="CashShopProduct"/> matching the snapshotted values.</summary>
    /// <returns>A new detached <see cref="CashShopProduct"/>.</returns>
    public CashShopProduct ToCashShopProduct() => new()
    {
        ProductSequence = this.ProductSequence,
        PriceSequence = this.PriceSequence,
        ItemDefinition = this.ItemDefinition,
        ItemLevel = this.ItemLevel,
        Quantity = this.Quantity,
        Duration = this.Duration,
    };
}

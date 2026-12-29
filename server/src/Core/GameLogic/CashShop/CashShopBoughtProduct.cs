// <copyright file="CashShopBoughtProduct.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using System.Collections.Concurrent;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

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

    /// <summary>Determines whether <paramref name="storageItem"/> has persisted snapshot columns populated.</summary>
    /// <param name="storageItem">The storage item row.</param>
    /// <returns><c>true</c> if all snapshot fields are populated; otherwise, <c>false</c>.</returns>
    public static bool HasSnapshot(CashShopStorageItem storageItem)
    {
        ArgumentNullException.ThrowIfNull(storageItem);
        return storageItem.ItemGroup is not null
            && storageItem.ItemNumber is not null
            && storageItem.ItemLevel is not null
            && storageItem.Quantity is not null
            && storageItem.Duration is not null;
    }

    /// <summary>Writes the purchased product snapshot fields directly onto <paramref name="storageItem"/> for durable database persistence.</summary>
    /// <param name="storageItem">The owning storage item entity.</param>
    /// <param name="product">The catalog product at purchase time.</param>
    /// <returns>The captured snapshot.</returns>
    public static CashShopBoughtProduct CaptureTo(CashShopStorageItem storageItem, CashShopProduct product)
    {
        ArgumentNullException.ThrowIfNull(storageItem);
        ArgumentNullException.ThrowIfNull(product);
        if (product.ItemDefinition is { } definition)
        {
            storageItem.ItemGroup = definition.Group;
            storageItem.ItemNumber = definition.Number;
            storageItem.ItemLevel = product.ItemLevel;
            storageItem.Quantity = product.Quantity;
            storageItem.Duration = product.Duration;
        }

        return new CashShopBoughtProduct(
            product.ProductSequence,
            product.PriceSequence,
            product.ItemDefinition,
            product.ItemLevel,
            product.Quantity,
            product.Duration);
    }

    /// <summary>Attempts to reconstruct an immutable product snapshot from persisted columns on <paramref name="storageItem"/>.</summary>
    /// <param name="storageItem">The storage item entity loaded from persistence.</param>
    /// <param name="configuration">The active game configuration used to resolve the item definition by group and number.</param>
    /// <param name="snapshot">The reconstructed snapshot, if complete and resolvable.</param>
    /// <returns><c>true</c> if reconstructed; otherwise, <c>false</c>.</returns>
    public static bool TryReadFrom(CashShopStorageItem storageItem, GameConfiguration? configuration, out CashShopBoughtProduct? snapshot)
    {
        ArgumentNullException.ThrowIfNull(storageItem);
        snapshot = null;
        if (!HasSnapshot(storageItem))
        {
            return false;
        }

        var group = storageItem.ItemGroup!.Value;
        var number = storageItem.ItemNumber!.Value;
        var definition = configuration?.Items.FirstOrDefault(x => x.Group == group && x.Number == number);
        if (definition is null)
        {
            return false;
        }

        snapshot = new CashShopBoughtProduct(
            storageItem.ProductSequence,
            storageItem.PriceSequence,
            definition,
            storageItem.ItemLevel!.Value,
            storageItem.Quantity!.Value,
            storageItem.Duration!.Value);
        return true;
    }

    /// <summary>Captures and stores an in-process snapshot for <paramref name="storageItemId"/>.</summary>
    /// <param name="storageItemId">The owning <see cref="CashShopStorageItem.Id"/>.</param>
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

    /// <summary>Attempts to retrieve an in-process snapshot for <paramref name="storageItemId"/>.</summary>
    /// <param name="storageItemId">The storage item identifier.</param>
    /// <param name="snapshot">The stored snapshot, if present.</param>
    /// <returns><c>true</c> if found; otherwise, <c>false</c>.</returns>
    public static bool TryGet(Guid storageItemId, out CashShopBoughtProduct? snapshot)
        => Snapshots.TryGetValue(storageItemId, out snapshot);

    /// <summary>Removes an in-process snapshot associated with <paramref name="storageItemId"/>.</summary>
    /// <param name="storageItemId">The storage item identifier.</param>
    public static void Remove(Guid storageItemId) => Snapshots.TryRemove(storageItemId, out _);

    /// <summary>Clears all in-process snapshots (for restart simulation in tests).</summary>
    public static void ClearCacheForTests() => Snapshots.Clear();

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

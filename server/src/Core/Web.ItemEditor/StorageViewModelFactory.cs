// <copyright file="StorageViewModelFactory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.ItemEditor;

using HNMO.DataModel.Entities;

/// <summary>Creates <see cref="StorageViewModel"/> instances for each <see cref="StorageType"/>.</summary>
public static class StorageViewModelFactory
{
    /// <summary>Creates a <see cref="StorageViewModel"/> for <paramref name="storage"/>.</summary>
    /// <param name="storage">The item storage.</param>
    /// <param name="storageType">The storage type.</param>
    /// <param name="extensionIndex">Optional extension index.</param>
    /// <param name="inventoryExtensions">Number of unlocked inventory extensions.</param>
    /// <returns>The storage view model.</returns>
    public static StorageViewModel CreateViewModel(ItemStorage storage, StorageType storageType, byte extensionIndex = 0, byte inventoryExtensions = 0)
    {
        ArgumentNullException.ThrowIfNull(storage);
        return storageType switch
        {
            StorageType.Merchant => new StorageViewModel(storage, storageType, 15, 8, 0),
            StorageType.Inventory => new StorageViewModel(storage, storageType, 8, 8, 12),
            StorageType.InventoryExtension => new StorageViewModel(storage, storageType, 4, 8, (byte)(76 + (extensionIndex * 32))),
            StorageType.PersonalStore => new StorageViewModel(storage, storageType, 4, 8, (byte)(76 + (inventoryExtensions * 32))),
            StorageType.Vault => new StorageViewModel(storage, storageType, 15, 8, 0),
            StorageType.VaultExtension => new StorageViewModel(storage, storageType, 15, 8, 120),
            _ => throw new ArgumentOutOfRangeException(nameof(storageType)),
        };
    }
}

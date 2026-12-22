// <copyright file="ShopStorage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.DataModel.Entities;

/// <summary>
/// The items which a character offers in its own store. They're a part of the stored inventory.
/// </summary>
/// <param name="itemStorage">The stored inventory.</param>
public sealed class ShopStorage(ItemStorage itemStorage) : Storage(StorageLayout.PersonalShop, itemStorage), IShopStorage
{
    private volatile bool _isOpen;

    /// <inheritdoc />
    public SemaphoreSlim StoreLock { get; } = new(1, 1);

    /// <inheritdoc />
    public bool StoreOpen
    {
        get => this._isOpen;
        set => this._isOpen = value;
    }
}

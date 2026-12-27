// <copyright file="ItemExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.ItemEditor;

using HNMO.DataModel.Entities;

/// <summary>View-model and keyboard grid-movement extensions for <see cref="Item"/>.</summary>
public static class ItemExtensions
{
    /// <summary>Wraps <paramref name="item"/> in an <see cref="ItemViewModel"/>.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The view model.</returns>
    public static ItemViewModel AsViewModel(this Item item) => new(item);

    /// <summary>Attempts to move <paramref name="item"/> one cell left.</summary>
    /// <param name="item">The item.</param>
    /// <param name="storage">The storage view model.</param>
    /// <returns><c>true</c> if moved.</returns>
    public static bool MoveLeft(this Item item, StorageViewModel storage) => TryOffset(item, storage, -1, 0);

    /// <summary>Attempts to move <paramref name="item"/> one cell right.</summary>
    /// <param name="item">The item.</param>
    /// <param name="storage">The storage view model.</param>
    /// <returns><c>true</c> if moved.</returns>
    public static bool MoveRight(this Item item, StorageViewModel storage) => TryOffset(item, storage, 1, 0);

    /// <summary>Attempts to move <paramref name="item"/> one cell up.</summary>
    /// <param name="item">The item.</param>
    /// <param name="storage">The storage view model.</param>
    /// <returns><c>true</c> if moved.</returns>
    public static bool MoveUp(this Item item, StorageViewModel storage) => TryOffset(item, storage, 0, -1);

    /// <summary>Attempts to move <paramref name="item"/> one cell down.</summary>
    /// <param name="item">The item.</param>
    /// <param name="storage">The storage view model.</param>
    /// <returns><c>true</c> if moved.</returns>
    public static bool MoveDown(this Item item, StorageViewModel storage) => TryOffset(item, storage, 0, 1);

    private static bool TryOffset(Item item, StorageViewModel storage, int dx, int dy)
    {
        if (item.ItemSlot < storage.StartSlot || item.ItemSlot >= storage.EndSlot)
        {
            return false;
        }

        var rel = item.ItemSlot - storage.StartSlot;
        var col = (rel % storage.Columns) + dx;
        var row = (rel / storage.Columns) + dy;
        if (col < 0 || row < 0 || col >= storage.Columns || row >= storage.Rows)
        {
            return false;
        }

        if (!InventoryPlacementService.CanMoveItem(storage, item, (byte)col, (byte)row, out var newSlot))
        {
            return false;
        }

        item.ItemSlot = newSlot;
        return true;
    }
}

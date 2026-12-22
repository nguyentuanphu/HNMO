// <copyright file="GridStorage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Holds items in slots. Items in the grid cover a rectangle of cells, items in a single slot only that slot.
/// It doesn't check who may use an item, and it isn't thread-safe.
/// </summary>
/// <typeparam name="TItem">The type of the items.</typeparam>
public sealed class GridStorage<TItem>
    where TItem : class, IGridItem
{
    private readonly TItem?[] _items;
    private readonly bool[] _occupied;

    /// <summary>
    /// Initializes a new instance of the <see cref="GridStorage{TItem}"/> class.
    /// </summary>
    /// <param name="layout">The layout.</param>
    /// <param name="extensions">Further storages which are used when an item doesn't fit here. Each keeps its own grid.</param>
    public GridStorage(StorageLayout layout, params GridStorage<TItem>[] extensions)
    {
        this.Layout = layout;
        this.Extensions = extensions;
        this._items = new TItem?[layout.SlotCount];
        this._occupied = new bool[layout.SlotCount];
    }

    /// <summary>Gets the layout.</summary>
    public StorageLayout Layout { get; }

    /// <summary>Gets the extensions, in search order.</summary>
    public IReadOnlyList<GridStorage<TItem>> Extensions { get; }

    /// <summary>Determines whether this storage itself, without its extensions, has a slot.</summary>
    /// <param name="slot">The slot number.</param>
    /// <returns><c>true</c> if it has.</returns>
    public bool ContainsSlot(int slot) => this.Layout.Contains(slot);

    /// <summary>Gets the item which was put in a slot, here or in an extension.</summary>
    /// <param name="slot">The slot number. Other cells which the item covers don't count.</param>
    /// <returns>The item, or <c>null</c>.</returns>
    public TItem? GetItem(int slot)
    {
        return this.FindOwner(slot) is { } owner ? owner._items[slot - owner.Layout.FirstSlot] : null;
    }

    /// <summary>Determines whether an item fits in a slot, here or in an extension.</summary>
    /// <param name="slot">The slot number of the item's top left cell.</param>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> if it fits.</returns>
    public bool Fits(int slot, TItem item) => this.FindOwner(slot)?.FitsHere(slot, item) ?? false;

    /// <summary>Puts an item in a slot, here or in an extension, if it fits.</summary>
    /// <param name="slot">The slot number of the item's top left cell.</param>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> if the item was stored.</returns>
    public bool TryPlace(int slot, TItem item)
    {
        if (this.FindOwner(slot) is not { } owner || !owner.FitsHere(slot, item))
        {
            return false;
        }

        owner._items[slot - owner.Layout.FirstSlot] = item;
        owner.Occupy(slot, item, true);
        return true;
    }

    /// <summary>Takes out the item which was put in a slot, here or in an extension.</summary>
    /// <param name="slot">The slot number.</param>
    /// <returns>The item, or <c>null</c> when the slot was empty.</returns>
    public TItem? Remove(int slot)
    {
        if (this.FindOwner(slot) is not { } owner || owner._items[slot - owner.Layout.FirstSlot] is not { } item)
        {
            return null;
        }

        owner._items[slot - owner.Layout.FirstSlot] = null;
        owner.Occupy(slot, item, false);
        return item;
    }

    /// <summary>
    /// Finds the first place in the grid, row by row and from left to right, and then in each extension.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <returns>The slot number, or <c>null</c> when it fits nowhere.</returns>
    public int? FindFreeSlot(TItem item)
    {
        for (var slot = this.Layout.FirstGridSlot; this.ContainsSlot(slot); slot++)
        {
            if (this.FitsHere(slot, item))
            {
                return slot;
            }
        }

        return this.Extensions.Select(extension => extension.FindFreeSlot(item)).FirstOrDefault(slot => slot is not null);
    }

    private GridStorage<TItem>? FindOwner(int slot)
    {
        return this.ContainsSlot(slot) ? this : this.Extensions.FirstOrDefault(extension => extension.ContainsSlot(slot));
    }

    private bool FitsHere(int slot, TItem item)
    {
        if (this._items[slot - this.Layout.FirstSlot] is not null)
        {
            // An item without width or height covers no cell, but it still takes its slot.
            return false;
        }

        if (slot >= this.Layout.FirstGridSlot)
        {
            var (row, column) = Math.DivRem(slot - this.Layout.FirstGridSlot, StorageLayout.Columns);
            if (column + item.Width > StorageLayout.Columns || row + item.Height > this.Layout.Rows)
            {
                return false;
            }
        }

        return this.GetCells(slot, item).All(cell => !this._occupied[cell]);
    }

    private void Occupy(int slot, TItem item, bool isOccupied)
    {
        foreach (var cell in this.GetCells(slot, item))
        {
            this._occupied[cell] = isOccupied;
        }
    }

    private IEnumerable<int> GetCells(int slot, TItem item)
    {
        var first = slot - this.Layout.FirstSlot;
        if (slot < this.Layout.FirstGridSlot)
        {
            yield return first;
            yield break;
        }

        for (var row = 0; row < item.Height; row++)
        {
            for (var column = 0; column < item.Width; column++)
            {
                yield return first + (row * StorageLayout.Columns) + column;
            }
        }
    }
}

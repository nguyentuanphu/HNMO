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

    /// <summary>Gets the slots of the cells which no item covers, row by row, and then those of each extension.</summary>
    public IEnumerable<int> FreeSlots =>
        Enumerable.Range(this.Layout.FirstGridSlot, this.Layout.SlotCount - this.Layout.SingleSlotCount)
            .Where(slot => !this._occupied[slot - this.Layout.FirstSlot])
            .Concat(this.Extensions.SelectMany(extension => extension.FreeSlots));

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

    /// <summary>Finds items by a condition, in the order of their slots, and then in each extension.</summary>
    /// <param name="condition">The condition.</param>
    /// <returns>The items.</returns>
    public IEnumerable<TItem> FindItems(Func<TItem, bool> condition)
    {
        return this._items.OfType<TItem>().Where(condition).Concat(this.Extensions.SelectMany(extension => extension.FindItems(condition)));
    }

    /// <summary>Removes all items, here and in each extension.</summary>
    public void Clear()
    {
        Array.Clear(this._items);
        Array.Clear(this._occupied);
        foreach (var extension in this.Extensions)
        {
            extension.Clear();
        }
    }

    /// <summary>
    /// Moves all items of another storage, without those of its extensions, to the first places which fit.
    /// When one of them doesn't fit, both storages stay as they were.
    /// </summary>
    /// <param name="source">The other storage.</param>
    /// <returns><c>true</c> if the items were moved.</returns>
    public bool TryTakeAll(GridStorage<TItem> source)
    {
        var originalSlots = Enumerable.Range(source.Layout.FirstSlot, source.Layout.SlotCount)
            .Where(slot => source._items[slot - source.Layout.FirstSlot] is not null)
            .ToArray();
        var items = originalSlots.Select(slot => source.Remove(slot)!).ToArray();
        var newSlots = new List<int>();
        foreach (var item in items)
        {
            if (this.FindFreeSlot(item) is not { } slot)
            {
                newSlots.ForEach(taken => this.Remove(taken));
                foreach (var (originalSlot, original) in originalSlots.Zip(items))
                {
                    source.TryPlace(originalSlot, original);
                }

                return false;
            }

            this.TryPlace(slot, item);
            newSlots.Add(slot);
        }

        return true;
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

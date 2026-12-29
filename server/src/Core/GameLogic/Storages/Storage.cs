// <copyright file="Storage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;

/// <summary>
/// A storage which keeps its places and the stored list of items the same. It can be used by several callers at once.
/// </summary>
/// <remarks>
/// The stored list is its lock, because several storages can be parts of the same one.
/// <see cref="OnChanged"/> is called without the lock.
/// </remarks>
public class Storage : IStorage
{
    private static readonly Lock TransferGate = new();

    private readonly GridStorage<StoredItem> _grid;

    /// <summary>Initializes a new instance of the <see cref="Storage"/> class.</summary>
    /// <param name="layout">The slots.</param>
    /// <param name="itemStorage">The stored list of items. Items in other slots are left alone.</param>
    /// <param name="extensions">Further storages of the same stored list, which are used when an item doesn't fit here.</param>
    public Storage(StorageLayout layout, ItemStorage itemStorage, params Storage[] extensions)
    {
        this.ItemStorage = itemStorage;
        this.Extensions = extensions;
        this._grid = new(layout, [.. extensions.Select(x => x._grid)]);
        lock (itemStorage)
        {
            this.UnplacedItems = [.. itemStorage.Items.Where(x => layout.Contains(x.ItemSlot) && !this.TryPlace(x.ItemSlot, x))];
        }
    }

    /// <inheritdoc />
    public ItemStorage ItemStorage { get; }

    /// <inheritdoc />
    public IReadOnlyList<IStorage> Extensions { get; }

    /// <summary>Gets the stored items which didn't fit in their slot when this storage was made. They stay stored.</summary>
    public IReadOnlyList<Item> UnplacedItems { get; }

    /// <inheritdoc />
    public IReadOnlyList<Item> Items
    {
        get
        {
            lock (this.ItemStorage)
            {
                return [.. this.OwnSlots.Select(this.GetItem).OfType<Item>()];
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<byte> FreeSlots
    {
        get
        {
            lock (this.ItemStorage)
            {
                return [.. this._grid.FreeSlots.Select(x => (byte)x)];
            }
        }
    }

    /// <summary>Gets or sets another storage with the same list of items, such as the shop of the bag.</summary>
    internal Storage? OtherPart { get; set; }

    private IEnumerable<Storage> Parts => this.OtherPart is { } other ? [this, other] : [this];

    private IEnumerable<byte> OwnSlots => Enumerable.Range(this._grid.Layout.FirstSlot, this._grid.Layout.SlotCount).Select(x => (byte)x);

    /// <inheritdoc />
    public bool ContainsSlot(byte slot) => this._grid.ContainsSlot(slot);

    /// <inheritdoc />
    public Item? GetItem(byte slot)
    {
        lock (this.ItemStorage)
        {
            return this._grid.GetItem(slot)?.Item;
        }
    }

    /// <inheritdoc />
    public byte? CheckInvSpace(Item item)
    {
        lock (this.ItemStorage)
        {
            return item.Definition is null ? null : (byte?)this._grid.FindFreeSlot(new(item));
        }
    }

    /// <inheritdoc />
    public IEnumerable<Item> FindItemsByDefinition(ItemDefinition definition)
    {
        lock (this.ItemStorage)
        {
            return [.. this._grid.FindItems(x => x.Item.Definition == definition).Select(x => x.Item)];
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> AddItemAsync(byte slot, Item item)
    {
        lock (this.ItemStorage)
        {
            if (!this.TryAdd(slot, item))
            {
                return new(false);
            }
        }

        this.OnChanged(slot, item, true);
        return new(true);
    }

    /// <inheritdoc />
    public ValueTask<bool> AddItemAsync(Item item)
    {
        lock (this.ItemStorage)
        {
            // A place in the grid is never a worn one, so there is nothing to tell.
            return new(this.CheckInvSpace(item) is { } slot && this.TryAdd(slot, item));
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> RemoveItemAsync(Item item)
        => new(this.TryRemoveItem(item));

    /// <inheritdoc />
    public ValueTask<bool> TryTakeAllAsync(IStorage anotherStorage)
    {
        var source = anotherStorage as Storage ?? throw new ArgumentException("Unknown kind of storage.", nameof(anotherStorage));
        List<(Item Item, byte Slot)> taken;
        if (source == this)
        {
            // Unconfirmed: the items could also move to the first free places. Nobody does this at the moment.
            return new(true);
        }

        // Nobody else holds the locks of two lists, so that two callers never wait for each other.
        lock (TransferGate)
        {
            lock (source.ItemStorage)
            {
                lock (this.ItemStorage)
                {
                    taken = [.. source.Items.Select(x => (x, x.ItemSlot))];
                    if (!this.TryTake(source, taken))
                    {
                        return new(false);
                    }
                }
            }
        }

        foreach (var (item, slot) in taken)
        {
            source.OnChanged(slot, item, false);
        }

        return new(true);
    }

    /// <inheritdoc />
    public void Clear()
    {
        List<(Item Item, byte Slot)> removed;
        lock (this.ItemStorage)
        {
            removed = this.TakeOut();
        }

        removed.ForEach(x => this.OnChanged(x.Slot, x.Item, false));
    }

    /// <inheritdoc />
    public bool TryAddMoney(int value)
    {
        lock (this.ItemStorage)
        {
            var money = this.ItemStorage.Money;
            var isPossible = MoneyRules.TryAdd(ref money, value);
            this.ItemStorage.Money = money;
            return isPossible;
        }
    }

    /// <inheritdoc />
    public bool TryRemoveMoney(int value)
    {
        lock (this.ItemStorage)
        {
            var money = this.ItemStorage.Money;
            var isPossible = MoneyRules.TryRemove(ref money, value);
            this.ItemStorage.Money = money;
            return isPossible;
        }
    }

    /// <summary>Moves money between two lists.</summary>
    /// <param name="source">The list from which it's taken.</param>
    /// <param name="target">The list which gets it.</param>
    /// <param name="amount">The amount.</param>
    /// <param name="maximum">What the target can have.</param>
    /// <returns><c>false</c> if it isn't possible; then nothing changes.</returns>
    internal static bool TryMoveMoney(ItemStorage source, ItemStorage target, int amount, int maximum)
    {
        lock (TransferGate)
        {
            lock (source)
            {
                lock (target)
                {
                    if (amount < 0 || source.Money < amount || (long)target.Money + amount > maximum)
                    {
                        return false;
                    }

                    (source.Money, target.Money) = (source.Money - amount, target.Money + amount);
                    return true;
                }
            }
        }
    }

    /// <summary>Synchronously adds <paramref name="item"/> at <paramref name="slot"/> and notifies listeners.</summary>
    /// <param name="slot">The destination slot.</param>
    /// <param name="item">The item to add.</param>
    /// <returns><c>true</c> if added.</returns>
    internal bool TryAddItem(byte slot, Item item)
    {
        lock (this.ItemStorage)
        {
            if (!this.TryAdd(slot, item))
            {
                return false;
            }
        }

        this.OnChanged(slot, item, true);
        return true;
    }

    /// <summary>Synchronously removes <paramref name="item"/> and notifies listeners.</summary>
    /// <param name="item">The item to remove.</param>
    /// <returns><c>true</c> if removed.</returns>
    internal bool TryRemoveItem(Item item)
    {
        byte slot;
        lock (this.ItemStorage)
        {
            slot = item.ItemSlot;
            if (!this.TryRemove(item))
            {
                return false;
            }
        }

        this.OnChanged(slot, item, false);
        return true;
    }

    /// <summary>Gets all items with their places, also those of the other part. The caller holds the lock.</summary>
    /// <returns>The places.</returns>
    internal List<StoredPlace> GetPlaces()
        => [.. this.Parts.SelectMany(part => part._grid.FindItems(_ => true).Select(x => new StoredPlace(part, x.Item, x.Item.ItemSlot, x.Item.Durability)))];

    /// <summary>Replaces all items, also those of the other part, and the money by what was there before.</summary>
    /// <param name="places">The items with their places.</param>
    /// <param name="money">The money.</param>
    /// <param name="isAdded">Whether the money is added to the current one.</param>
    /// <returns><c>true</c> if every item is back in its slot.</returns>
    /// <exception cref="AggregateException">A listener failed, but everything is back.</exception>
    /// <remarks>An item which isn't in the list goes away, because after a trade which fails it belongs to somebody else.</remarks>
    internal bool Restore(IReadOnlyList<StoredPlace> places, int money, bool isAdded = false)
    {
        List<(Storage Part, Item Item, byte Slot)> removed;
        var homeless = new List<StoredPlace>();
        lock (this.ItemStorage)
        {
            removed = [.. this.Parts.SelectMany(part => part.TakeOut().Select(x => (part, x.Item, x.Slot)))];
            this.ItemStorage.Money = isAdded ? new TradeOffer(this.ItemStorage.Money, money).TakeBack().Money : money;
            foreach (var place in places)
            {
                // It can still be in the list without being in one of the parts.
                this.ItemStorage.Items.Remove(place.Item);
                this.ItemStorage.Items.Add(place.Item);
                place.Item.Durability = place.Durability;
                place.Item.ItemSlot = place.Slot;

                // Like when it's loaded, it isn't asked whether the item could be put there now.
                if (!place.Part.TryPlace(place.Slot, place.Item))
                {
                    homeless.Add(place);
                }
            }

            foreach (var (part, item, _, _) in homeless)
            {
                // Without a place it stays stored, so that it isn't lost.
                if (part.CheckInvSpace(item) is { } slot && part.TryPlace(slot, item))
                {
                    item.ItemSlot = slot;
                }
            }
        }

        var errors = new List<Exception>();
        removed.ForEach(x => x.Part.TellOfRestore(x.Item, x.Slot, false, errors));

        // Only somebody who looks at worn items is told. These always find their slot.
        foreach (var place in places)
        {
            place.Part.TellOfRestore(place.Item, place.Slot, true, errors);
        }

        return errors.Count == 0 ? homeless.Count == 0 : throw new AggregateException(errors);
    }

    /// <summary>Restores only offered or touched items from <paramref name="places"/>, preserving non-offered items acquired or modified mid-trade.</summary>
    /// <param name="places">The original item snapshot before the trade.</param>
    /// <param name="offeredOrTouched">Items that were moved into or stacked with the trade offer.</param>
    /// <param name="offer">The offered Zen added back to current money.</param>
    /// <returns><c>true</c> if every restored item returned to its original slot.</returns>
    internal bool RestoreOfferedOnly(IReadOnlyList<StoredPlace> places, IReadOnlySet<Item> offeredOrTouched, int offer)
    {
        var homeless = new List<StoredPlace>();
        var restored = new List<StoredPlace>();
        lock (this.ItemStorage)
        {
            this.ItemStorage.Money = new TradeOffer(this.ItemStorage.Money, offer).TakeBack().Money;
            var currentItems = this.Parts.SelectMany(part => part._grid.FindItems(_ => true).Select(x => (Part: part, x.Item))).ToList();
            var toRestore = places.Where(place => offeredOrTouched.Contains(place.Item) || !currentItems.Exists(c => c.Item == place.Item)).ToList();

            foreach (var place in toRestore)
            {
                foreach (var (part, item) in currentItems.Where(c => c.Item == place.Item))
                {
                    part.TryRemove(item);
                }

                this.ItemStorage.Items.Remove(place.Item);
                this.ItemStorage.Items.Add(place.Item);
                place.Item.Durability = place.Durability;
                place.Item.ItemSlot = place.Slot;
                if (place.Part.TryPlace(place.Slot, place.Item))
                {
                    restored.Add(place);
                }
                else
                {
                    homeless.Add(place);
                }
            }

            foreach (var place in homeless)
            {
                if (place.Part.CheckInvSpace(place.Item) is { } slot && place.Part.TryPlace(slot, place.Item))
                {
                    place.Item.ItemSlot = slot;
                    restored.Add(place with { Slot = slot });
                }
                else
                {
                    place.Item.ItemSlot = StorageLayout.NoSlot;
                }
            }
        }

        var errors = new List<Exception>();
        foreach (var place in restored)
        {
            place.Part.TellOfRestore(place.Item, place.Slot, true, errors);
        }

        return errors.Count == 0 ? homeless.Count == 0 : throw new AggregateException(errors);
    }

    /// <summary>Moves an item to a place, as one step for everybody who looks at the storages.</summary>
    /// <param name="item">The item.</param>
    /// <param name="target">Where it goes. It can be this storage.</param>
    /// <param name="toSlot">The new slot.</param>
    /// <returns><c>false</c> if the item isn't here or doesn't fit there. Then it stays.</returns>
    internal bool TryMove(Item item, Storage target, byte toSlot)
    {
        byte fromSlot;
        lock (TransferGate)
        {
            lock (this.ItemStorage)
            {
                lock (target.ItemStorage)
                {
                    fromSlot = item.ItemSlot;
                    if (!this.TryRemove(item))
                    {
                        return false;
                    }

                    if (!target.TryAdd(toSlot, item))
                    {
                        this.TryPlace(fromSlot, item);
                        this.ItemStorage.Items.Add(item);
                        return false;
                    }
                }
            }
        }

        this.OnChanged(fromSlot, item, false);
        target.OnChanged(toSlot, item, true);
        return true;
    }

    /// <summary>Gets all items, also those of the extensions.</summary>
    /// <returns>The items.</returns>
    internal IReadOnlyList<Item> GetAllItems()
    {
        lock (this.ItemStorage)
        {
            return [.. this._grid.FindItems(_ => true).Select(x => x.Item)];
        }
    }

    /// <summary>Checks whether there's space for several items of the same kind.</summary>
    /// <param name="item">One of them.</param>
    /// <param name="count">The number of items.</param>
    /// <returns><c>true</c> if all of them fit.</returns>
    internal bool HasSpaceFor(Item item, int count) => this.HasSpaceFor(Enumerable.Repeat(item, count));

    /// <summary>Checks whether there's space for several items, one after the other.</summary>
    /// <param name="items">The items.</param>
    /// <returns><c>true</c> if all of them fit.</returns>
    internal bool HasSpaceFor(IEnumerable<Item> items)
    {
        lock (this.ItemStorage)
        {
            var places = new List<byte>();
            var isFitting = items.All(item =>
            {
                if (this.CheckInvSpace(item) is not { } slot || !this.TryPlace(slot, item))
                {
                    return false;
                }

                places.Add(slot);
                return true;
            });
            places.ForEach(x => this._grid.Remove(x));
            return isFitting;
        }
    }

    /// <summary>Finds the first stack on which all pieces of an item from outside fit.</summary>
    /// <param name="item">The item.</param>
    /// <param name="isPossible">Whether a stack is the right one.</param>
    /// <param name="stackLimitOverride">Optional stack limit override for the owning account.</param>
    /// <returns>The stack; <c>null</c> if there is none.</returns>
    internal Item? FindStack(Item item, Func<Item, bool> isPossible, int? stackLimitOverride = null)
        => this.FindStack(item, isPossible, _ => stackLimitOverride);

    /// <summary>Finds the first stack on which all pieces of an item from outside fit, resolving limits per candidate stack.</summary>
    /// <param name="item">The item.</param>
    /// <param name="isPossible">Whether a stack is the right one.</param>
    /// <param name="resolveStackLimit">Resolves the optional stack limit override for each candidate stack.</param>
    /// <returns>The stack; <c>null</c> if there is none.</returns>
    internal Item? FindStack(Item item, Func<Item, bool> isPossible, Func<Item, int?> resolveStackLimit)
        => this.GetAllItems().Where(x => item.CanCompletelyStackOn(x, resolveStackLimit(x)) && isPossible(x)).MinBy(x => x.ItemSlot);

    /// <summary>Puts all pieces of an item from outside on the first stack on which they fit.</summary>
    /// <param name="item">The item.</param>
    /// <param name="isPossible">Whether a stack is the right one.</param>
    /// <param name="stackLimitOverride">Optional stack limit override for the owning account.</param>
    /// <returns>The stack; <c>null</c> if there is none.</returns>
    internal Item? StackFromOutside(Item item, Func<Item, bool> isPossible, int? stackLimitOverride = null)
        => this.StackFromOutside(item, isPossible, _ => stackLimitOverride);

    /// <summary>Puts all pieces of an item from outside on the first stack on which they fit, resolving limits per candidate stack.</summary>
    /// <param name="item">The item.</param>
    /// <param name="isPossible">Whether a stack is the right one.</param>
    /// <param name="resolveStackLimit">Resolves the optional stack limit override for each candidate stack.</param>
    /// <returns>The stack; <c>null</c> if there is none.</returns>
    internal Item? StackFromOutside(Item item, Func<Item, bool> isPossible, Func<Item, int?> resolveStackLimit)
    {
        lock (this.ItemStorage)
        {
            var stack = this.FindStack(item, isPossible, resolveStackLimit);
            if (stack is not null)
            {
                stack.Durability += item.Durability;
            }

            return stack;
        }
    }

    /// <summary>Puts an item on another one of its kind, as one step for everybody who looks at the storages.</summary>
    /// <param name="item">The item.</param>
    /// <param name="target">Where the other one is. It can be this storage.</param>
    /// <param name="other">The other one.</param>
    /// <param name="hasOpenBackup">Whether the items could still be put back to where they were.</param>
    /// <param name="stackLimitOverride">Optional stack limit override for the owning account.</param>
    /// <returns>What has happened. If nothing is left of the item, it's not here any more.</returns>
    internal StackKind Stack(Item item, Storage target, Item other, bool hasOpenBackup, int? stackLimitOverride = null)
    {
        lock (TransferGate)
        {
            lock (this.ItemStorage)
            {
                lock (target.ItemStorage)
                {
                    if (this.GetItem(item.ItemSlot) != item || target.GetItem(other.ItemSlot) != other)
                    {
                        return StackKind.None;
                    }

                    var result = ItemStacking.Merge((int)item.Durability, (int)other.Durability, other.MaximumStackSize(stackLimitOverride), hasOpenBackup);
                    if (result.Kind == StackKind.None)
                    {
                        return StackKind.None;
                    }

                    (item.Durability, other.Durability) = (result.Source, result.Target);
                    if (result.Kind == StackKind.Full)
                    {
                        this.TryRemove(item);
                    }

                    return result.Kind;
                }
            }
        }
    }

    /// <summary>Determines whether an item may be put in a slot where it fits.</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> if it may.</returns>
    private protected virtual bool IsAllowed(byte slot, StoredItem item) => true;

    /// <summary>Called after an item was put in a slot or taken out.</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="item">The item.</param>
    /// <param name="isAdded">If set to <c>true</c>, it was put in.</param>
    private protected virtual void OnChanged(byte slot, Item item, bool isAdded)
    {
    }

    private void TellOfRestore(Item item, byte slot, bool isAdded, List<Exception> errors)
    {
        try
        {
            this.OnChanged(slot, item, isAdded);
        }
#pragma warning disable CA1031 // The other items have to be told too. The caller gets it at the end.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            errors.Add(exception);
        }
    }

    private List<(Item Item, byte Slot)> TakeOut()
    {
        List<(Item Item, byte Slot)> result = [.. this._grid.FindItems(_ => true).Select(x => (x.Item, x.Item.ItemSlot))];
        this._grid.Clear();
        result.ForEach(x => this.ItemStorage.Items.Remove(x.Item));
        return result;
    }

    private bool TryTake(Storage source, List<(Item Item, byte Slot)> items)
    {
        // Nothing leaves its place before everything fits. An item whose kind got bigger meanwhile couldn't go back.
        var places = new List<byte>();
        foreach (var (item, _) in items)
        {
            if (this.CheckInvSpace(item) is not { } slot)
            {
                places.ForEach(x => this._grid.Remove(x));
                return false;
            }

            this.TryPlace(slot, item);
            places.Add(slot);
        }

        foreach (var ((item, _), slot) in items.Zip(places))
        {
            source.TryRemove(item);
            item.ItemSlot = slot;
            this.ItemStorage.Items.Add(item);
        }

        return true;
    }

    private bool TryPlace(byte slot, Item item) => item.Definition is not null && this._grid.TryPlace(slot, new(item));

    private bool TryAdd(byte slot, Item item)
    {
        // An item which is already here would be stored twice.
        if (!this.IsAllowed(slot, new(item)) || this.ItemStorage.Items.Contains(item) || !this.TryPlace(slot, item))
        {
            return false;
        }

        item.ItemSlot = slot;
        this.ItemStorage.Items.Add(item);
        return true;
    }

    private bool TryRemove(Item item)
    {
        if (this._grid.GetItem(item.ItemSlot)?.Item != item)
        {
            return false;
        }

        this._grid.Remove(item.ItemSlot);
        this.ItemStorage.Items.Remove(item);
        return true;
    }
}

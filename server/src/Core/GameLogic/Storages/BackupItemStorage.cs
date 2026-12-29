// <copyright file="BackupItemStorage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;

/// <summary>
/// What a storage looked like, to bring that back if a trade or the work of an NPC is cancelled. The other parts of the same list of
/// items, such as the personal store, belong to it: items can move from one part to the other in between.
/// </summary>
public sealed class BackupItemStorage
{
    private readonly Storage _storage;
    private readonly List<StoredPlace> _places;
    private readonly List<(Item Item, double Durability)> _putAside = [];
    private readonly HashSet<Item> _offeredItems = [];
    private readonly int _money;

    /// <summary>Initializes a new instance of the <see cref="BackupItemStorage"/> class.</summary>
    /// <param name="storage">The storage.</param>
    public BackupItemStorage(IStorage storage)
    {
        this._storage = storage as Storage ?? throw new ArgumentException("Unknown kind of storage.", nameof(storage));
        lock (storage.ItemStorage)
        {
            this._places = this._storage.GetPlaces();
            this._money = storage.ItemStorage.Money;
        }
    }

    /// <summary>Initializes a new instance of the <see cref="BackupItemStorage"/> class.</summary>
    /// <param name="storage">The storage.</param>
    /// <param name="temporary">Where items can still lie from an earlier dialog.</param>
    internal BackupItemStorage(IStorage storage, IStorage temporary)
        : this(storage) => this._putAside.AddRange(temporary.Items.Select(x => (x, x.Durability)));

    /// <summary>Gets the items which were already put aside before.</summary>
    internal IEnumerable<Item> PutAsideBefore => this._putAside.Select(x => x.Item);

    /// <summary>Gets or sets a value indicating whether this backup belongs to a player-to-player trade (restores only offered items).</summary>
    internal bool IsTradeBackup { get; set; }

    /// <summary>Brings back the items and the money, while nobody else can change the storage.</summary>
    /// <returns><c>true</c> if every item is back in its slot.</returns>
    /// <exception cref="AggregateException">A listener failed, but everything is back.</exception>
    public ValueTask<bool> RestoreAsync() => this.RestoreAsync(null);

    /// <summary>Marks an item as offered or modified as part of a trade offer so it is restored on cancel/disconnect.</summary>
    /// <param name="item">The offered or touched item.</param>
    internal void MarkOffered(Item item) => this._offeredItems.Add(item);

    /// <summary>Brings back the items, while nobody else can change the storage.</summary>
    /// <param name="offer">Money which is added to the current one; <c>null</c> if the money from before comes back.</param>
    /// <returns><c>true</c> if every item is back in its slot.</returns>
    /// <exception cref="AggregateException">A listener failed, but everything is back.</exception>
    /// <remarks><see cref="PutAsideBefore"/> get their amount back too, but they are in no storage afterwards.</remarks>
    internal ValueTask<bool> RestoreAsync(int? offer)
    {
        foreach (var (item, durability) in this._putAside)
        {
            item.Durability = durability;
        }

        return new(this._storage.Restore(this._places, offer ?? this._money, offer is not null));
    }

    /// <summary>Restores only offered/touched items and offered Zen, preserving non-offered items acquired or modified mid-trade.</summary>
    /// <param name="temporaryItems">Items currently sitting in the temporary trade storage.</param>
    /// <param name="offer">Offered Zen added back to current money.</param>
    /// <returns><c>true</c> if every restored item returned to its original slot.</returns>
    internal ValueTask<bool> RestoreOfferedOnlyAsync(IReadOnlyCollection<Item> temporaryItems, int offer)
    {
        foreach (var (item, durability) in this._putAside)
        {
            item.Durability = durability;
        }

        var offered = new HashSet<Item>(this._offeredItems);
        offered.UnionWith(temporaryItems);
        return new(this._storage.RestoreOfferedOnly(this._places, offered, offer));
    }

    /// <summary>Gets the original inventory slot of <paramref name="item"/> recorded in this backup, if any.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The original slot number, or <c>null</c> if not recorded.</returns>
    internal byte? TryGetOriginalSlot(Item item)
    {
        var place = this._places.FirstOrDefault(x => x.Item == item);
        return place.Item is not null ? place.Slot : null;
    }

    /// <summary>Remembers the current durability of an item, because it was paid for.</summary>
    /// <param name="item">The item.</param>
    internal void Keep(Item item)
    {
        var index = this._places.FindIndex(x => x.Item == item);
        if (index >= 0)
        {
            this._places[index] = this._places[index] with { Durability = item.Durability };
        }
    }

    /// <summary>Removes an item that was permanently consumed so a later restore cannot bring it back.</summary>
    /// <param name="item">The consumed item.</param>
    internal void Remove(Item item)
    {
        this._places.RemoveAll(x => x.Item == item);
        this._offeredItems.Remove(item);
        this._putAside.RemoveAll(x => x.Item == item);
    }
}

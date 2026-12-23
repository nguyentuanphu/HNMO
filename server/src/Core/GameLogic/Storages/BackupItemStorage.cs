// <copyright file="BackupItemStorage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;

/// <summary>
/// Remembers the items and the money of a storage, to bring them back when a trade or a combination of items fails.
/// </summary>
/// <remarks>
/// It remembers where the items were and their durability, which is also the size of a stack.
/// Unconfirmed: that nothing else of an item has to be brought back.
/// </remarks>
public sealed class BackupItemStorage
{
    private readonly Storage _storage;
    private readonly List<(Item Item, byte Slot, double Durability)> _items;
    private readonly int _money;

    /// <summary>Initializes a new instance of the <see cref="BackupItemStorage"/> class.</summary>
    /// <param name="storage">The storage.</param>
    public BackupItemStorage(IStorage storage)
    {
        this._storage = storage as Storage ?? throw new ArgumentException("Unknown kind of storage.", nameof(storage));
        lock (storage.ItemStorage)
        {
            this._items = [.. storage.Extensions.Prepend(storage).SelectMany(x => x.Items).Select(x => (x, x.ItemSlot, x.Durability))];
            this._money = storage.ItemStorage.Money;
        }
    }

    /// <summary>Brings back the items and the money, while nobody else can change the storage.</summary>
    /// <returns><c>true</c> if every item is back in its slot.</returns>
    /// <exception cref="AggregateException">A listener failed, but everything is back.</exception>
    public ValueTask<bool> RestoreAsync() => this.RestoreAsync(null);

    /// <summary>Brings back the items, while nobody else can change the storage.</summary>
    /// <param name="offer">Money which is added to the current one; <c>null</c> if the money from before comes back.</param>
    /// <returns><c>true</c> if every item is back in its slot.</returns>
    /// <exception cref="AggregateException">A listener failed, but everything is back.</exception>
    internal ValueTask<bool> RestoreAsync(int? offer) => new(this._storage.Restore(this._items, offer ?? this._money, offer is not null));
}

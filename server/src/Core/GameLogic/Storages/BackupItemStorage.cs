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
    private readonly IStorage _storage;
    private readonly List<(Item Item, byte Slot, double Durability)> _items;
    private readonly int _money;

    /// <summary>Initializes a new instance of the <see cref="BackupItemStorage"/> class.</summary>
    /// <param name="storage">The storage.</param>
    public BackupItemStorage(IStorage storage)
    {
        this._storage = storage;
        lock (storage.ItemStorage)
        {
            this._items = [.. storage.Extensions.Prepend(storage).SelectMany(x => x.Items).Select(x => (x, x.ItemSlot, x.Durability))];
            this._money = storage.ItemStorage.Money;
        }
    }

    /// <summary>Brings back the items and the money.</summary>
    /// <returns><c>true</c> if every item is back in its slot.</returns>
    public async ValueTask<bool> RestoreAsync()
    {
        this._storage.Clear();
        this._storage.ItemStorage.Money = this._money;
        var isComplete = true;
        foreach (var (item, slot, durability) in this._items)
        {
            item.Durability = durability;
            if (await this._storage.AddItemAsync(slot, item).ConfigureAwait(false))
            {
                continue;
            }

            isComplete = false;
            if (!await this._storage.AddItemAsync(item).ConfigureAwait(false))
            {
                // It stays stored without a place, so that it isn't lost.
                item.ItemSlot = slot;
                lock (this._storage.ItemStorage)
                {
                    this._storage.ItemStorage.Items.Add(item);
                }
            }
        }

        return isComplete;
    }
}

// <copyright file="IStorage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>
/// A place where items and money are kept, such as the inventory or the vault.
/// </summary>
public interface IStorage
{
    /// <summary>Gets the stored list of items and the money. Several storages can be parts of the same list.</summary>
    ItemStorage ItemStorage { get; }

    /// <summary>Gets the items of this storage, without those of its extensions, in the order of their slots.</summary>
    IReadOnlyList<Item> Items { get; }

    /// <summary>Gets the slots of the free cells, row by row, and then those of each extension.</summary>
    IReadOnlyList<byte> FreeSlots { get; }

    /// <summary>Gets further storages which are used when an item doesn't fit here.</summary>
    IReadOnlyList<IStorage> Extensions { get; }

    /// <summary>Determines whether this storage itself, without its extensions, has a slot.</summary>
    /// <param name="slot">The slot.</param>
    /// <returns><c>true</c> if it has.</returns>
    bool ContainsSlot(byte slot);

    /// <summary>Gets the item which was put in a slot, here or in an extension.</summary>
    /// <param name="slot">The slot.</param>
    /// <returns>The item, or <c>null</c>.</returns>
    Item? GetItem(byte slot);

    /// <summary>Finds the first place for an item, here or in an extension.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The slot, or <c>null</c> when it fits nowhere.</returns>
    byte? CheckInvSpace(Item item);

    /// <summary>Finds all items of a kind, also in the extensions.</summary>
    /// <param name="definition">The kind of item.</param>
    /// <returns>The items.</returns>
    IEnumerable<Item> FindItemsByDefinition(ItemDefinition definition);

    /// <summary>Puts an item in a slot, here or in an extension.</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="item">The item.</param>
    /// <returns><c>false</c> if it doesn't fit; then nothing changes.</returns>
    ValueTask<bool> AddItemAsync(byte slot, Item item);

    /// <summary>Puts an item in the first place where it fits.</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>false</c> if it fits nowhere; then nothing changes.</returns>
    ValueTask<bool> AddItemAsync(Item item);

    /// <summary>Takes an item out, here or from an extension.</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> for the one caller who really took it.</returns>
    ValueTask<bool> RemoveItemAsync(Item item);

    /// <summary>Moves all items of another storage, without those of its extensions, to the first places which fit.</summary>
    /// <param name="anotherStorage">The other storage.</param>
    /// <returns><c>false</c> if one of them doesn't fit; then all items are where they were.</returns>
    ValueTask<bool> TryTakeAllAsync(IStorage anotherStorage);

    /// <summary>Removes all items, here and in the extensions.</summary>
    void Clear();

    /// <summary>Adds money.</summary>
    /// <param name="value">The amount.</param>
    /// <returns><c>false</c> if the result would be negative; then nothing changes.</returns>
    bool TryAddMoney(int value);

    /// <summary>Takes money.</summary>
    /// <param name="value">The amount.</param>
    /// <returns><c>false</c> if the result would be negative; then nothing changes.</returns>
    bool TryRemoveMoney(int value);
}

// <copyright file="BackupItemStorage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Remembers in which slots the items of the inventory were when a trade or a crafting dialog opened, so that
/// offered items can go back to their place. As long as it's set, one of both is open.
/// </summary>
/// <remarks>
/// It isn't a copy which replaces the inventory: only what is in the offer goes back. Everything else which
/// changed in the meantime (a reward, used up ammunition, a moved item) stays as it is.
/// </remarks>
public class BackupItemStorage
{
    private readonly Dictionary<Item, byte> _slots = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Initializes a new instance of the <see cref="BackupItemStorage"/> class.
    /// </summary>
    /// <param name="itemStorage">The item storage.</param>
    public BackupItemStorage(ItemStorage itemStorage)
    {
        foreach (var item in itemStorage.Items)
        {
            this._slots[item] = item.ItemSlot;
        }
    }

    /// <summary>
    /// Gets the items which were in the inventory.
    /// </summary>
    public IReadOnlyCollection<Item> Items => this._slots.Keys;

    /// <summary>
    /// Puts all offered items back into the inventory, each to its former slot if that's still free.
    /// </summary>
    /// <param name="inventory">The inventory.</param>
    /// <param name="offer">The storage with the offered items; it's empty afterwards.</param>
    /// <param name="backup">The former slots, if known.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="owner">The name of the owner, for the log.</param>
    internal static async ValueTask ReturnOfferAsync(IInventoryStorage inventory, IStorage offer, BackupItemStorage? backup, ILogger logger, string owner)
    {
        var items = offer.Items.ToList();
        if (items.Count == 0)
        {
            return;
        }

        var isEquipmentUnchanged = backup?.IsEquipmentUnchanged(inventory, items) ?? false;
        var withoutPlace = new List<Item>();
        foreach (var item in items)
        {
            await offer.RemoveItemAsync(item).ConfigureAwait(false);

            // A worn item is only put on again if nothing else was put on or taken off, so that the result is
            // always something the player could wear.
            if (backup is null
                || !backup._slots.TryGetValue(item, out var former)
                || (former < InventoryConstants.EquippableSlotsCount && !isEquipmentUnchanged)
                || !await TryAddAsync(item, former).ConfigureAwait(false))
            {
                withoutPlace.Add(item);
            }
        }

        // The biggest ones first, because the small ones would take their place.
        foreach (var item in withoutPlace.OrderByDescending(i => (i.Definition?.Width ?? 1) * (i.Definition?.Height ?? 1)))
        {
            await PlaceOrKeepAsync(
                inventory,
                item,
                backup is not null && backup._slots.TryGetValue(item, out var bagSlot) ? bagSlot : null,
                logger,
                owner).ConfigureAwait(false);
        }

        ValueTask<bool> TryAddAsync(Item item, byte? slot) => BackupItemStorage.TryAddAsync(inventory, item, slot, logger, owner);
    }

    /// <summary>
    /// Gives an item back to the bag it was taken from: into its former slot, else into any free one. Without a free slot
    /// it stays the player's item and is saved with the inventory; it gets a place at a next login.
    /// </summary>
    /// <param name="inventory">The inventory.</param>
    /// <param name="item">The item, which is in no storage at this moment.</param>
    /// <param name="formerSlot">The slot it was taken from.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="owner">The name of the owner, for the log.</param>
    /// <returns><c>true</c>, if the item has a place in the bag.</returns>
    internal static async ValueTask<bool> GiveBackAsync(IInventoryStorage inventory, Item item, byte formerSlot, ILogger logger, string owner) =>
        await TryAddAsync(inventory, item, formerSlot, logger, owner).ConfigureAwait(false)
        || await PlaceOrKeepAsync(inventory, item, formerSlot, logger, owner).ConfigureAwait(false);

    private static async ValueTask<bool> PlaceOrKeepAsync(IInventoryStorage inventory, Item item, byte? formerSlot, ILogger logger, string owner)
    {
        if (await TryAddAsync(inventory, item, null, logger, owner).ConfigureAwait(false))
        {
            return true;
        }

        // No place any more, e.g. because of a reward. It stays the player's item and is saved with the
        // inventory; it gets a place at the next login when there is one.
        item.ItemSlot = formerSlot is { } bagSlot && bagSlot >= InventoryConstants.EquippableSlotsCount
            ? bagSlot
            : (byte)InventoryConstants.EquippableSlotsCount;
        inventory.ItemStorage.Items.Add(item);
        logger.LogError("No free place for the returned item {Item} of {Owner}; it's kept and placed at a next login.", item, owner);
        return false;
    }

    private static async ValueTask<bool> TryAddAsync(IInventoryStorage inventory, Item item, byte? slot, ILogger logger, string owner)
    {
        try
        {
            return slot is { } wanted
                ? await inventory.AddItemAsync(wanted, item).ConfigureAwait(false)
                : await inventory.AddItemAsync(item).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error when giving the item {Item} back to {Owner}.", item, owner);
            return inventory.ItemStorage.Items.Contains(item);
        }
    }

    private bool IsEquipmentUnchanged(IInventoryStorage inventory, IReadOnlyCollection<Item> offeredItems)
    {
        var worn = inventory.EquippedItems.ToList();
        return worn.All(item => this._slots.TryGetValue(item, out var slot) && slot == item.ItemSlot)
               && this._slots.Where(state => state.Value < InventoryConstants.EquippableSlotsCount)
                   .All(state => worn.Contains(state.Key) || offeredItems.Contains(state.Key));
    }
}

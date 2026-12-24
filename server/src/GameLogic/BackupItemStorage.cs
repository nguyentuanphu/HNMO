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
        foreach (var item in items)
        {
            await offer.RemoveItemAsync(item).ConfigureAwait(false);
            var formerSlot = backup is not null && backup._slots.TryGetValue(item, out var slot) ? slot : (byte?)null;
            var isAdded = false;
            try
            {
                // A worn item is only put on again if nothing else was put on or taken off, so that the result is
                // always something the player could wear.
                isAdded = (formerSlot is { } former
                              && (former >= InventoryConstants.EquippableSlotsCount || isEquipmentUnchanged)
                              && await inventory.AddItemAsync(former, item).ConfigureAwait(false))
                          || await inventory.AddItemAsync(item).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error when giving the offered item {Item} back to {Owner}.", item, owner);
                isAdded = inventory.ItemStorage.Items.Contains(item);
            }

            if (!isAdded)
            {
                // No place any more, e.g. because of a reward. It stays the player's item and is saved with the
                // inventory; it gets a place at the next login when there is one.
                item.ItemSlot = formerSlot is { } bagSlot && bagSlot >= InventoryConstants.EquippableSlotsCount ? bagSlot : (byte)InventoryConstants.EquippableSlotsCount;
                inventory.ItemStorage.Items.Add(item);
                logger.LogError("No free place for the offered item {Item} of {Owner}; it's kept and placed at a next login.", item, owner);
            }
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

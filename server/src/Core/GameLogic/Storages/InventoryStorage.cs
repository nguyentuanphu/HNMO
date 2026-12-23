// <copyright file="InventoryStorage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;

/// <summary>
/// The inventory of a character: the worn items, the bag and its extensions.
/// </summary>
public sealed class InventoryStorage : Storage, IInventoryStorage
{
    /// <summary>Initializes a new instance of the <see cref="InventoryStorage"/> class.</summary>
    /// <param name="itemStorage">The stored inventory. It can hold other items too, such as those of the store.</param>
    /// <param name="extensionCount">The number of extensions of the bag.</param>
    public InventoryStorage(ItemStorage itemStorage, int extensionCount)
        : base(StorageLayout.Inventory, itemStorage, [.. GetExtensions(extensionCount).Select(x => new Storage(x, itemStorage))])
    {
    }

    /// <inheritdoc />
    public event EventHandler<EquippedItemsChangedEventArgs>? EquippedItemsChanged;

    /// <inheritdoc />
    public IReadOnlyList<Item> EquippedItems
    {
        get
        {
            lock (this.ItemStorage)
            {
                var slots = Enumerable.Range(0, StorageLayout.Inventory.SingleSlotCount).Append(EquipmentSlots.PentagramSlot);
                return [.. slots.Select(x => this.GetItem((byte)x)).OfType<Item>()];
            }
        }
    }

    /// <inheritdoc />
    public Item? EquippedAmmunitionItem
        => this.EquippedItems.FirstOrDefault(x => x.Definition?.IsAmmunition is true);

    /// <inheritdoc />
    private protected override bool IsAllowed(byte slot, StoredItem item)
    {
        var otherHand = slot switch
        {
            EquipmentSlots.LeftHandSlot => this.GetItem(EquipmentSlots.RightHandSlot),
            EquipmentSlots.RightHandSlot => this.GetItem(EquipmentSlots.LeftHandSlot),
            _ => null,
        };
        return !HandSlotRules.Conflicts(slot, item, otherHand is null ? null : new StoredItem(otherHand));
    }

    /// <inheritdoc />
    private protected override void OnChanged(byte slot, Item item, bool isAdded)
    {
        if (this.EquippedItemsChanged is not { } changed || (slot >= StorageLayout.Inventory.SingleSlotCount && slot != EquipmentSlots.PentagramSlot))
        {
            return;
        }

        // If a listener fails, the others are told too, or what the item adds would stay wrong.
        var args = new EquippedItemsChangedEventArgs(item, slot, isAdded);
        List<Exception>? errors = null;
        foreach (var listener in changed.GetInvocationList().Cast<EventHandler<EquippedItemsChangedEventArgs>>())
        {
            try
            {
                listener(this, args);
            }
#pragma warning disable CA1031 // The caller gets it at the end.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                (errors ??= []).Add(exception);
            }
        }

        if (errors is not null)
        {
            throw new AggregateException(errors);
        }
    }

    private static IEnumerable<StorageLayout> GetExtensions(int count)
    {
        // The place of the pentagram has no grid, so that a search for a free place never finds it.
        return Enumerable.Range(0, Math.Clamp(count, 0, StorageLayout.MaximumInventoryExtensions))
            .Select(StorageLayout.InventoryExtension)
            .Append(new StorageLayout(EquipmentSlots.PentagramSlot, 1, 1));
    }
}

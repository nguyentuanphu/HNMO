// <copyright file="InventoryConstants.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel;

/// <summary>
/// The slot numbers and sizes of the inventory and the other storages. They are the same in all realms.
/// </summary>
public static class InventoryConstants
{
    /// <summary>The first slot of worn items.</summary>
    public static readonly byte FirstEquippableItemSlotIndex = 0;

    /// <summary>The last slot of worn items.</summary>
    public static readonly byte LastEquippableItemSlotIndex = 11;

    /// <summary>The number of slots for worn items.</summary>
    public static readonly byte EquippableSlotsCount = 12;

    /// <summary>The slot of the left hand.</summary>
    public static readonly byte LeftHandSlot = 0;

    /// <summary>The slot of the right hand.</summary>
    public static readonly byte RightHandSlot = 1;

    /// <summary>The helm slot.</summary>
    public static readonly byte HelmSlot = 2;

    /// <summary>The armor slot.</summary>
    public static readonly byte ArmorSlot = 3;

    /// <summary>The pants slot.</summary>
    public static readonly byte PantsSlot = 4;

    /// <summary>The gloves slot.</summary>
    public static readonly byte GlovesSlot = 5;

    /// <summary>The boots slot.</summary>
    public static readonly byte BootsSlot = 6;

    /// <summary>The wings slot.</summary>
    public static readonly byte WingsSlot = 7;

    /// <summary>The pet slot.</summary>
    public static readonly byte PetSlot = 8;

    /// <summary>The pendant slot.</summary>
    public static readonly byte PendantSlot = 9;

    /// <summary>The slot of the first ring.</summary>
    public static readonly byte Ring1Slot = 10;

    /// <summary>The slot of the second ring.</summary>
    public static readonly byte Ring2Slot = 11;

    /// <summary>The number of columns of every storage.</summary>
    public static readonly int RowSize = 8;

    /// <summary>The number of rows of the inventory without extensions.</summary>
    public static readonly byte InventoryRows = 8;

    /// <summary>The highest number of inventory extensions.</summary>
    public static readonly byte MaximumNumberOfExtensions = 4;

    /// <summary>The number of rows of an inventory extension.</summary>
    public static readonly byte RowsOfOneExtension = 4;

    /// <summary>The number of rows of all inventory extensions together.</summary>
    public static readonly byte AllInventoryExtensionRows = 16;

    /// <summary>The first slot of the first inventory extension.</summary>
    public static readonly byte FirstExtensionItemSlotIndex = 76;

    /// <summary>The first slot of the personal store.</summary>
    public static readonly byte FirstStoreItemSlotIndex = 204;

    /// <summary>The number of rows of the personal store.</summary>
    public static readonly byte StoreRows = 4;

    /// <summary>The number of slots of the personal store.</summary>
    public static readonly byte StoreSize = 32;

    /// <summary>The number of rows of a temporary storage, such as the trade window.</summary>
    public static readonly byte TemporaryStorageRows = 4;

    /// <summary>The number of slots of a temporary storage.</summary>
    public static readonly byte TemporaryStorageSize = 32;

    /// <summary>The number of rows of the vault.</summary>
    public static readonly byte WarehouseRows = 15;

    /// <summary>The number of slots of the vault.</summary>
    public static readonly byte WarehouseSize = 120;

    /// <summary>The pentagram slot, which only Season 9 uses.</summary>
    public static readonly byte PentagramSlot = 236;

    /// <summary>Gets the number of slots for worn items and the bag with its extensions.</summary>
    /// <param name="numberOfExtensions">The number of extensions. Numbers outside of the possible range are limited to it.</param>
    /// <returns>The number of slots.</returns>
    public static byte GetInventorySize(int numberOfExtensions)
    {
        var extensions = Math.Clamp(numberOfExtensions, 0, MaximumNumberOfExtensions);
        return (byte)(FirstExtensionItemSlotIndex + (extensions * RowsOfOneExtension * RowSize));
    }
}

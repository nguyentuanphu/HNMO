// <copyright file="StorageLayout.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Describes which slots a storage covers and where its grid of 8 columns begins.
/// </summary>
/// <param name="FirstSlot">The number of the first slot.</param>
/// <param name="SlotCount">The number of slots.</param>
/// <param name="SingleSlotCount">The number of leading slots which hold one item of any size and are not part of the grid.</param>
public sealed record StorageLayout(int FirstSlot, int SlotCount, int SingleSlotCount = 0)
{
    /// <summary>The number of columns of every grid.</summary>
    public const int Columns = 8;

    /// <summary>The highest number of inventory extensions.</summary>
    public const int MaximumInventoryExtensions = 4;

    /// <summary>The number of a stored item which has no place. No layout has this slot.</summary>
    public const byte NoSlot = byte.MaxValue;

    private const int ExtensionSlotCount = 32;

    /// <summary>Gets the layout of the worn items and the main bag.</summary>
    public static StorageLayout Inventory { get; } = new(0, 76, 12);

    /// <summary>Gets the layout of the personal shop.</summary>
    public static StorageLayout PersonalShop { get; } = new(204, 32);

    /// <summary>Gets the layout of the vault.</summary>
    public static StorageLayout Vault { get; } = new(0, 120);

    /// <summary>Gets the layout of the extended vault, which is one single grid.</summary>
    public static StorageLayout ExtendedVault { get; } = new(0, 240);

    /// <summary>Gets the layout of the temporary storage for trades and the chaos machine.</summary>
    public static StorageLayout Temporary { get; } = new(0, 32);

    /// <summary>Gets the number of rows of the grid.</summary>
    public int Rows => (this.SlotCount - this.SingleSlotCount) / Columns;

    /// <summary>Gets the number of the first slot of the grid.</summary>
    public int FirstGridSlot => this.FirstSlot + this.SingleSlotCount;

    /// <summary>Gets the layout of an inventory extension.</summary>
    /// <param name="index">The index of the extension, from 0 to 3.</param>
    /// <returns>The layout.</returns>
    public static StorageLayout InventoryExtension(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, MaximumInventoryExtensions);
        return new(Inventory.FirstSlot + Inventory.SlotCount + (index * ExtensionSlotCount), ExtensionSlotCount);
    }

    /// <summary>Determines whether a slot belongs to this layout.</summary>
    /// <param name="slot">The slot number.</param>
    /// <returns><c>true</c> if it does.</returns>
    public bool Contains(int slot) => slot >= this.FirstSlot && slot < this.FirstSlot + this.SlotCount;
}

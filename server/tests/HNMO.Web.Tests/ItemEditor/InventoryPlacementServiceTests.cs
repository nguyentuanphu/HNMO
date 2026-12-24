// <copyright file="InventoryPlacementServiceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.ItemEditor;

using Moq;
using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.Web.ItemEditor;

/// <summary>
/// Tests for inventory placement and drag previews.
/// </summary>
[TestFixture]
public class InventoryPlacementServiceTests
{
    private readonly InventoryPlacementService _placementService = new(StorageType.Inventory, 0);

    /// <summary>
    /// A valid preview accounts for the full item rectangle and excludes the dragged item itself.
    /// </summary>
    [Test]
    public void CanMoveItemAllowsItsCurrentRectangle()
    {
        var item = CreateItem(12, 2, 2);

        var canMove = this._placementService.CanMoveItem(item, 12, [item], 12, 8);

        Assert.That(canMove, Is.True);
        Assert.That(item.ItemSlot, Is.EqualTo(12));
    }

    /// <summary>
    /// A preview is rejected when any cell of the item rectangle is occupied.
    /// </summary>
    [Test]
    public void CanMoveItemRejectsOccupiedCells()
    {
        var item = CreateItem(12, 2, 2);
        var blocker = CreateItem(23, 1, 1);

        var canMove = this._placementService.CanMoveItem(item, 22, [item, blocker], 12, 8);

        Assert.That(canMove, Is.False);
        Assert.That(item.ItemSlot, Is.EqualTo(12));
    }

    /// <summary>
    /// A preview is rejected when the item rectangle crosses a horizontal or vertical boundary.
    /// </summary>
    [TestCase((byte)19)]
    [TestCase((byte)68)]
    public void CanMoveItemRejectsOutOfBoundsRectangles(byte destinationSlot)
    {
        var item = CreateItem(12, 2, 2);

        var canMove = this._placementService.CanMoveItem(item, destinationSlot, [item], 12, 8);

        Assert.That(canMove, Is.False);
    }

    /// <summary>
    /// The preview accepts a rectangle which fits at the bottom edge of the inventory.
    /// </summary>
    [Test]
    public void CanMoveItemAllowsRectangleAtBottomBoundary()
    {
        var item = CreateItem(12, 2, 2);

        var canMove = this._placementService.CanMoveItem(item, 60, [item], 12, 8);

        Assert.That(canMove, Is.True);
    }

    /// <summary>
    /// Placement in an inventory extension uses coordinates relative to that extension.
    /// </summary>
    [Test]
    public void CanMoveItemUsesExtensionRelativeCoordinates()
    {
        var item = CreateItem(76, 2, 2);
        var blocker = CreateItem(85, 1, 1);

        var canMove = this._placementService.CanMoveItem(item, 84, [item, blocker], 76, 4);

        Assert.That(canMove, Is.False);
    }

    /// <summary>
    /// An item can be moved from the main inventory into an empty extension rectangle.
    /// </summary>
    [Test]
    public void CanMoveItemAllowsMovingIntoAnExtension()
    {
        var item = CreateItem(12, 2, 2);

        var canMove = this._placementService.CanMoveItem(item, 84, [item], 76, 4);

        Assert.That(canMove, Is.True);
    }

    /// <summary>
    /// A preview is rejected when its top-left slot is outside the displayed section.
    /// </summary>
    [TestCase((byte)11)]
    [TestCase((byte)76)]
    public void CanMoveItemRejectsSlotsOutsideSection(byte destinationSlot)
    {
        var item = CreateItem(12, 1, 1);

        var canMove = this._placementService.CanMoveItem(item, destinationSlot, [item], 12, 8);

        Assert.That(canMove, Is.False);
    }

    /// <summary>
    /// A negative column must not wrap to the previous row when calculating a drop position.
    /// </summary>
    [Test]
    public void GetDropPositionDoesNotWrapColumnAcrossRows()
    {
        var destination = InventoryPlacementService.GetDropPosition(20, 12, 1, 0);

        Assert.That(destination.Column, Is.EqualTo(-1));
        Assert.That(destination.Row, Is.EqualTo(1));
    }

    /// <summary>
    /// A placement with a negative column is rejected instead of wrapping into the previous row.
    /// </summary>
    [Test]
    public void CanMoveItemRejectsNegativeColumn()
    {
        var item = CreateItem(12, 2, 2);

        var canMove = this._placementService.CanMoveItem(item, -1, 1, [item], 12, 8);

        Assert.That(canMove, Is.False);
    }

    /// <summary>
    /// A successful move updates the item's slot after the preview check.
    /// </summary>
    [Test]
    public void TryMoveItemUpdatesSlotWhenPlacementIsValid()
    {
        var item = CreateItem(12, 2, 2);

        var moved = this._placementService.TryMoveItem(item, 22, [item], 12, 8);

        Assert.That(moved, Is.True);
        Assert.That(item.ItemSlot, Is.EqualTo(22));
    }

    /// <summary>
    /// An invalid move leaves the item's original slot unchanged.
    /// </summary>
    [Test]
    public void TryMoveItemPreservesSlotWhenPlacementIsInvalid()
    {
        var item = CreateItem(12, 2, 2);
        var blocker = CreateItem(23, 1, 1);

        var moved = this._placementService.TryMoveItem(item, 22, [item, blocker], 12, 8);

        Assert.That(moved, Is.False);
        Assert.That(item.ItemSlot, Is.EqualTo(12));
    }

    /// <summary>
    /// A move using explicit row and column coordinates stores the same location used by the preview.
    /// </summary>
    [Test]
    public void TryMoveItemUsesExplicitDropCoordinates()
    {
        var item = CreateItem(12, 2, 2);

        var moved = this._placementService.TryMoveItem(item, 2, 3, [item], 12, 8);

        Assert.That(moved, Is.True);
        Assert.That(item.ItemSlot, Is.EqualTo(38));
    }

    /// <summary>
    /// Equipment preview accepts only slots declared by the item's definition.
    /// </summary>
    [Test]
    public void CanEquipItemRequiresCompatibleSlot()
    {
        var slotType = new Mock<ItemSlotType>();
        slotType.SetupGet(type => type.ItemSlots).Returns(new List<int> { InventoryConstants.HelmSlot });
        var item = new Item
        {
            Definition = new ItemDefinition { ItemSlot = slotType.Object },
            ItemSlot = 12,
        };

        Assert.That(this._placementService.CanEquipItem(item, InventoryConstants.HelmSlot, [item]), Is.True);
        Assert.That(this._placementService.CanEquipItem(item, InventoryConstants.ArmorSlot, [item]), Is.False);
    }

    /// <summary>
    /// Equipment preview rejects slots occupied by another item.
    /// </summary>
    [Test]
    public void CanEquipItemRejectsOccupiedSlot()
    {
        var slotType = new Mock<ItemSlotType>();
        slotType.SetupGet(type => type.ItemSlots).Returns(new List<int> { InventoryConstants.HelmSlot });
        var item = new Item
        {
            Definition = new ItemDefinition { ItemSlot = slotType.Object },
            ItemSlot = 12,
        };
        var equippedItem = CreateItem(InventoryConstants.HelmSlot, 2, 2);

        Assert.That(this._placementService.CanEquipItem(item, InventoryConstants.HelmSlot, [item, equippedItem]), Is.False);
    }

    /// <summary>A step with the keys goes to the next place, when the whole item fits there.</summary>
    /// <param name="columnStep">The step per column.</param>
    /// <param name="rowStep">The step per row.</param>
    /// <param name="expectedSlot">The expected slot.</param>
    [TestCase(1, 0, 22)]
    [TestCase(-1, 0, 20)]
    [TestCase(0, 1, 29)]
    [TestCase(0, -1, 13)]
    public void StepMovesToTheNextPlace(int columnStep, int rowStep, int expectedSlot)
    {
        var item = CreateItem(21, 2, 2);

        Assert.That(InventoryPlacementService.TryStepItem(item, CreateInventory(0, item), columnStep, rowStep), Is.True);
        Assert.That(item.ItemSlot, Is.EqualTo(expectedSlot));
    }

    /// <summary>A step never puts an item on another one: it passes over it, or the item stays.</summary>
    [Test]
    public void StepPassesOverOtherItems()
    {
        var item = CreateItem(12, 1, 1);
        var neighbour = CreateItem(13, 2, 1);
        var section = CreateInventory(0, item, neighbour);

        Assert.That(InventoryPlacementService.TryStepItem(item, section, 1, 0), Is.True);
        Assert.That(item.ItemSlot, Is.EqualTo(15));

        var wide = CreateItem(20, 4, 1);
        var blocker = CreateItem(26, 1, 1);
        Assert.That(InventoryPlacementService.TryStepItem(wide, CreateInventory(0, wide, blocker), 1, 0), Is.True);
        Assert.That(wide.ItemSlot, Is.EqualTo(21));
        Assert.That(InventoryPlacementService.TryStepItem(wide, CreateInventory(0, wide, blocker), 1, 0), Is.True);
        Assert.That(wide.ItemSlot, Is.EqualTo(22));
        Assert.That(InventoryPlacementService.TryStepItem(wide, CreateInventory(0, wide, blocker), 1, 0), Is.False);
        Assert.That(wide.ItemSlot, Is.EqualTo(22));
    }

    /// <summary>At the edge of a storage without a neighbour, the item stays.</summary>
    /// <param name="storageType">The type of the storage.</param>
    /// <param name="slot">The slot of the item.</param>
    /// <param name="columnStep">The step per column.</param>
    /// <param name="rowStep">The step per row.</param>
    [TestCase(StorageType.Inventory, 12, 0, -1)]
    [TestCase(StorageType.Inventory, 12, -1, 0)]
    [TestCase(StorageType.Inventory, 19, 1, 0)]
    [TestCase(StorageType.Vault, 112, 0, 1)]
    public void StepStaysAtTheEdge(StorageType storageType, byte slot, int columnStep, int rowStep)
    {
        var item = CreateItem(slot, 1, 1);
        var section = storageType == StorageType.Vault
            ? new StorageViewModel(CreateStorage(item), storageType, 15, 0, 119)
            : CreateInventory(0, item);

        Assert.That(InventoryPlacementService.TryStepItem(item, section, columnStep, rowStep), Is.False);
        Assert.That(item.ItemSlot, Is.EqualTo(slot));
    }

    /// <summary>
    /// Between the inventory and the personal store, a step takes the nearest free place of the same column, and none
    /// when the column is full.
    /// </summary>
    [Test]
    public void StepBetweenStoragesNeverTakesAUsedPlace()
    {
        var item = CreateItem(68, 1, 1);
        var inStore = CreateItem(204, 1, 1);
        Assert.That(InventoryPlacementService.TryStepItem(item, CreateInventory(0, item, inStore), 0, 1), Is.True);
        Assert.That(item.ItemSlot, Is.EqualTo(212));

        var lastInventoryItem = CreateItem(68, 1, 1);
        inStore = CreateItem(204, 1, 1);
        var store = new StorageViewModel(CreateStorage(inStore, lastInventoryItem), StorageType.PersonalStore, 4, 204, 235, null, 16);
        Assert.That(InventoryPlacementService.TryStepItem(inStore, store, 0, -1), Is.True);
        Assert.That(inStore.ItemSlot, Is.EqualTo(60));

        var blocked = CreateItem(68, 1, 1);
        var fullStore = CreateItem(204, 1, 4);
        Assert.That(InventoryPlacementService.TryStepItem(blocked, CreateInventory(0, blocked, fullStore), 0, 1), Is.False);
        Assert.That(blocked.ItemSlot, Is.EqualTo(68));
    }

    /// <summary>With extensions, a step goes on in the next extension, and not into one the character doesn't have.</summary>
    [Test]
    public void StepGoesThroughTheExtensions()
    {
        var item = CreateItem(68, 1, 1);
        Assert.That(InventoryPlacementService.TryStepItem(item, CreateInventory(1, item), 0, 1), Is.True);
        Assert.That(item.ItemSlot, Is.EqualTo(76));

        var tall = CreateItem(84, 1, 3);
        var onlyExtension = new StorageViewModel(CreateStorage(tall), StorageType.InventoryExtension, 4, 76, 107, 12);
        Assert.That(InventoryPlacementService.TryStepItem(tall, onlyExtension, 0, 1), Is.True);
        Assert.That(tall.ItemSlot, Is.EqualTo(204));

        var first = CreateItem(76, 1, 1);
        var firstExtension = new StorageViewModel(CreateStorage(first), StorageType.InventoryExtension, 4, 76, 107, 12);
        Assert.That(InventoryPlacementService.TryStepItem(first, firstExtension, 0, -1), Is.True);
        Assert.That(first.ItemSlot, Is.EqualTo(68));
    }

    private static StorageViewModel CreateInventory(byte extensions, params Item[] items) =>
        new(CreateStorage(items), StorageType.Inventory, 8, 12, 75, extensions == 0 ? (byte)16 : (byte)0);

    private static ItemStorage CreateStorage(params Item[] items)
    {
        var storage = new Mock<ItemStorage>();
        storage.SetupGet(s => s.Items).Returns(items.ToList());
        return storage.Object;
    }

    private static Item CreateItem(byte slot, byte width, byte height)
    {
        return new Item
        {
            ItemSlot = slot,
            Definition = new ItemDefinition
            {
                Width = width,
                Height = height,
            },
        };
    }
}

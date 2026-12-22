// <copyright file="GridStorageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests placing, finding and taking items.
/// </summary>
[TestFixture]
internal class GridStorageTests
{
    /// <summary>GL-DROP-017.</summary>
    [Test]
    public void ItemCoversItsRectangleAndStaysInsideTheColumns()
    {
        var storage = new GridStorage<Box>(StorageLayout.Inventory);

        Assert.That(storage.Fits(35, new Box(2, 3)), Is.False);
        Assert.That(storage.TryPlace(28, new Box(2, 3)), Is.True);
        Assert.That(Enumerable.Range(12, 64).Where(slot => !storage.Fits(slot, new Box(1, 1))), Is.EqualTo(new[] { 28, 29, 36, 37, 44, 45 }));
    }

    [Test]
    public void ItemStaysInsideTheRows()
    {
        var storage = new GridStorage<Box>(StorageLayout.Temporary);

        Assert.That(storage.Fits(8, new Box(1, 3)), Is.True);
        Assert.That(storage.Fits(16, new Box(1, 3)), Is.False);
        Assert.That(storage.Fits(0, new Box(8, 4)), Is.True);
        Assert.That(storage.Fits(0, new Box(9, 1)), Is.False);
    }

    [Test]
    public void WornItemTakesOneSlotWhateverItsSize()
    {
        var storage = new GridStorage<Box>(StorageLayout.Inventory);
        var armor = new Box(4, 4);

        Assert.That(storage.TryPlace(EquipmentSlots.ArmorSlot, armor), Is.True);
        Assert.That(storage.TryPlace(EquipmentSlots.ArmorSlot, new Box(1, 1)), Is.False);
        Assert.That(storage.TryPlace(EquipmentSlots.PantsSlot, new Box(2, 2)), Is.True);
        Assert.That(storage.GetItem(EquipmentSlots.ArmorSlot), Is.SameAs(armor));
        Assert.That(storage.FindFreeSlot(new Box(1, 1)), Is.EqualTo(12));
    }

    [TestCase(0, 1)]
    [TestCase(1, 0)]
    [TestCase(0, 0)]
    public void SlotOfAnItemWithoutCellsIsTaken(int width, int height)
    {
        var storage = InventoryWithExtensions(1);
        foreach (var slot in new[] { 12, 97 })
        {
            var first = new Box(width, height);
            Assert.That(storage.TryPlace(slot, first), Is.True);
            foreach (var second in new[] { new Box(1, 1), new Box(0, 1), new Box(0, 0) })
            {
                Assert.That(storage.Fits(slot, second), Is.False);
                Assert.That(storage.TryPlace(slot, second), Is.False);
            }

            Assert.That(storage.GetItem(slot), Is.SameAs(first));
        }

        Assert.That(storage.FindFreeSlot(new Box(1, 1)), Is.EqualTo(13));
        Assert.That(storage.Remove(12), Is.Not.Null);
        Assert.That(storage.FindFreeSlot(new Box(1, 1)), Is.EqualTo(12));
    }

    [Test]
    public void OnlyTheFirstCellHoldsTheItem()
    {
        var storage = new GridStorage<Box>(StorageLayout.Vault);
        var item = new Box(2, 2);
        storage.TryPlace(9, item);

        Assert.That(storage.GetItem(9), Is.SameAs(item));
        Assert.That(storage.GetItem(10), Is.Null);
        Assert.That(storage.Remove(10), Is.Null);
        Assert.That(storage.Remove(9), Is.SameAs(item));
        Assert.That(storage.Remove(9), Is.Null);
        Assert.That(storage.Fits(9, new Box(2, 2)), Is.True);
    }

    [Test]
    public void SlotsOutsideOfTheStorageTakeNothing()
    {
        var storage = new GridStorage<Box>(StorageLayout.PersonalShop);
        foreach (var slot in new[] { -1, 0, 203, 236, 1000 })
        {
            Assert.That(storage.TryPlace(slot, new Box(1, 1)), Is.False);
            Assert.That(storage.GetItem(slot), Is.Null);
            Assert.That(storage.Remove(slot), Is.Null);
        }
    }

    [Test]
    public void ItemsNeverCrossIntoAnExtension()
    {
        var storage = InventoryWithExtensions(2);

        Assert.That(storage.Fits(68, new Box(1, 1)), Is.True, "Last row of the bag");
        Assert.That(storage.Fits(68, new Box(1, 2)), Is.False);
        Assert.That(storage.Fits(100, new Box(1, 2)), Is.False, "Last row of the first extension");
        Assert.That(storage.Fits(76, new Box(1, 4)), Is.True);
        Assert.That(storage.Fits(140, new Box(1, 1)), Is.False, "Third extension, which is missing");
    }

    [Test]
    public void ExtensionsAreSearchedInOrderAfterTheBag()
    {
        var storage = InventoryWithExtensions(4);
        var found = new List<int?>();
        for (var i = 0; i < 7; i++)
        {
            found.Add(storage.FindFreeSlot(new Box(8, 4)));
            _ = found[^1] is { } slot && storage.TryPlace(slot, new Box(8, 4));
        }

        Assert.That(found, Is.EqualTo(new int?[] { 12, 44, 76, 108, 140, 172, null }));
        Assert.That(storage.ContainsSlot(75), Is.True);
        Assert.That(storage.ContainsSlot(76), Is.False);
        Assert.That(storage.GetItem(172), Is.Not.Null);
        Assert.That(storage.Remove(76), Is.Not.Null);
        Assert.That(storage.FindFreeSlot(new Box(1, 1)), Is.EqualTo(76));
    }

    [Test]
    public void ExtendedVaultIsOneGrid()
    {
        Assert.That(new GridStorage<Box>(StorageLayout.ExtendedVault).Fits(112, new Box(2, 4)), Is.True);
        Assert.That(new GridStorage<Box>(StorageLayout.Vault).Fits(112, new Box(2, 4)), Is.False);
    }

    /// <summary>Compares random placing and taking with a plain map from cell to item.</summary>
    [Test]
    public void RandomUseNeverOverlapsAndFindsTheFirstFreePlace()
    {
        var input = new Random(9);
        for (var round = 0; round < 60; round++)
        {
            var storage = InventoryWithExtensions(input.Next(5));
            var cells = new Dictionary<int, int>();
            var grids = new[] { StorageLayout.Inventory }.Concat(storage.Extensions.Select(extension => extension.Layout)).ToArray();
            for (var step = 0; step < 120; step++)
            {
                if (input.Next(3) == 0)
                {
                    var taken = input.Next(12, 210);
                    var expectItem = cells.GetValueOrDefault(taken, -1) == taken;
                    Assert.That(storage.Remove(taken) is not null, Is.EqualTo(expectItem));
                    foreach (var cell in cells.Where(cell => expectItem && cell.Value == taken).ToArray())
                    {
                        cells.Remove(cell.Key);
                    }

                    continue;
                }

                var item = new Box(input.Next(1, 5), input.Next(1, 5));
                var free = Enumerable.Range(12, 200).Where(slot => Cells(grids, slot, item)?.All(cell => !cells.ContainsKey(cell)) ?? false).ToArray();
                var target = input.Next(2) == 0 ? storage.FindFreeSlot(item) ?? -1 : input.Next(12, 210);

                Assert.That(storage.FindFreeSlot(item), Is.EqualTo(free.Length > 0 ? free[0] : null));
                Assert.That(storage.TryPlace(target, item), Is.EqualTo(free.Contains(target)));
                foreach (var cell in free.Contains(target) ? Cells(grids, target, item)! : [])
                {
                    cells.Add(cell, target);
                }
            }
        }
    }

    private static List<int>? Cells(StorageLayout[] grids, int slot, Box item)
    {
        var grid = grids.FirstOrDefault(layout => slot >= layout.FirstSlot && slot < layout.FirstSlot + layout.SlotCount);
        if (grid is null)
        {
            return null;
        }

        var firstCell = grid.FirstSlot + grid.SingleSlotCount;
        var lastCell = grid.FirstSlot + grid.SlotCount - 1;
        var cells = Enumerable.Range(0, item.Width * item.Height).Select(i => slot + (i % item.Width) + (i / item.Width * 8)).ToList();
        var staysInRow = ((slot - firstCell) % 8) + item.Width <= 8;
        return staysInRow && cells.Max() <= lastCell ? cells : null;
    }

    private static GridStorage<Box> InventoryWithExtensions(int count)
    {
        var extensions = Enumerable.Range(0, count).Select(i => new GridStorage<Box>(StorageLayout.InventoryExtension(i)));
        return new GridStorage<Box>(StorageLayout.Inventory, extensions.ToArray());
    }

    private sealed record Box(int Width, int Height) : IGridItem;
}

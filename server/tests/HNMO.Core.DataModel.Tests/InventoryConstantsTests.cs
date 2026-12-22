// <copyright file="InventoryConstantsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using System.Reflection;

/// <summary>
/// Tests the slot numbers and the size of the inventory.
/// </summary>
[TestFixture]
internal class InventoryConstantsTests
{
    /// <summary>DM-001 to DM-005.</summary>
    /// <param name="extensions">The number of extensions.</param>
    /// <param name="size">The expected number of slots.</param>
    [TestCase(0, 76)]
    [TestCase(-3, 76)]
    [TestCase(1, 108)]
    [TestCase(2, 140)]
    [TestCase(3, 172)]
    [TestCase(4, 204)]
    [TestCase(10, 204)]
    [TestCase(int.MinValue, 76)]
    [TestCase(int.MaxValue, 204)]
    public void ExtensionsEnlargeTheInventory(int extensions, int size)
    {
        Assert.That(InventoryConstants.GetInventorySize(extensions), Is.EqualTo(size));
    }

    /// <summary>DM-006 with all numbers of the class.</summary>
    [Test]
    public void ConstantsHaveTheirNumbers()
    {
        var expected = new Dictionary<string, int>
        {
            ["FirstEquippableItemSlotIndex"] = 0,
            ["LastEquippableItemSlotIndex"] = 11,
            ["EquippableSlotsCount"] = 12,
            ["LeftHandSlot"] = 0,
            ["RightHandSlot"] = 1,
            ["HelmSlot"] = 2,
            ["ArmorSlot"] = 3,
            ["PantsSlot"] = 4,
            ["GlovesSlot"] = 5,
            ["BootsSlot"] = 6,
            ["WingsSlot"] = 7,
            ["PetSlot"] = 8,
            ["PendantSlot"] = 9,
            ["Ring1Slot"] = 10,
            ["Ring2Slot"] = 11,
            ["RowSize"] = 8,
            ["InventoryRows"] = 8,
            ["MaximumNumberOfExtensions"] = 4,
            ["RowsOfOneExtension"] = 4,
            ["AllInventoryExtensionRows"] = 16,
            ["FirstExtensionItemSlotIndex"] = 76,
            ["FirstStoreItemSlotIndex"] = 204,
            ["StoreRows"] = 4,
            ["StoreSize"] = 32,
            ["TemporaryStorageRows"] = 4,
            ["TemporaryStorageSize"] = 32,
            ["WarehouseRows"] = 15,
            ["WarehouseSize"] = 120,
            ["PentagramSlot"] = 236,
        };
        var fields = typeof(InventoryConstants).GetFields(BindingFlags.Public | BindingFlags.Static);

        Assert.That(fields.ToDictionary(x => x.Name, x => Convert.ToInt32(x.GetValue(null))), Is.EquivalentTo(expected));
        Assert.That(fields.All(x => x.IsInitOnly), Is.True, "They are read-only fields, not constants which other assemblies would copy.");
    }

    [Test]
    public void StoragesFollowEachOther()
    {
        Assert.That(InventoryConstants.GetInventorySize(0), Is.EqualTo(InventoryConstants.FirstExtensionItemSlotIndex));
        Assert.That(InventoryConstants.GetInventorySize(InventoryConstants.MaximumNumberOfExtensions), Is.EqualTo(InventoryConstants.FirstStoreItemSlotIndex));
        Assert.That(InventoryConstants.FirstStoreItemSlotIndex + InventoryConstants.StoreSize, Is.EqualTo(InventoryConstants.PentagramSlot));
    }
}

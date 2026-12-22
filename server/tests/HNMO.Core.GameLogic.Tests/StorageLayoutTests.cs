// <copyright file="StorageLayoutTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests the slot ranges of the storages.
/// </summary>
[TestFixture]
internal class StorageLayoutTests
{
    private static IEnumerable<TestCaseData> Layouts =>
    [
        new TestCaseData(StorageLayout.Inventory, 0, 12, 75, 8).SetName("Inventory"),
        new TestCaseData(StorageLayout.InventoryExtension(0), 76, 76, 107, 4).SetName("Extension 1"),
        new TestCaseData(StorageLayout.InventoryExtension(1), 108, 108, 139, 4).SetName("Extension 2"),
        new TestCaseData(StorageLayout.InventoryExtension(2), 140, 140, 171, 4).SetName("Extension 3"),
        new TestCaseData(StorageLayout.InventoryExtension(3), 172, 172, 203, 4).SetName("Extension 4"),
        new TestCaseData(StorageLayout.PersonalShop, 204, 204, 235, 4).SetName("Personal shop"),
        new TestCaseData(StorageLayout.Vault, 0, 0, 119, 15).SetName("Vault"),
        new TestCaseData(StorageLayout.ExtendedVault, 0, 0, 239, 30).SetName("Extended vault"),
        new TestCaseData(StorageLayout.Temporary, 0, 0, 31, 4).SetName("Temporary"),
    ];

    [Test]
    public void LayoutsCoverTheirSlots()
    {
        foreach (var testCase in Layouts)
        {
            var layout = (StorageLayout)testCase.Arguments[0]!;
            var numbers = new[] { layout.FirstSlot, layout.FirstGridSlot, layout.FirstSlot + layout.SlotCount - 1, layout.Rows };

            Assert.That(numbers, Is.EqualTo(testCase.Arguments.Skip(1)), testCase.TestName);
            Assert.That(Enumerable.Range(-5, 300).Where(layout.Contains), Is.EqualTo(Enumerable.Range(layout.FirstSlot, layout.SlotCount)), testCase.TestName);
        }
    }

    [TestCase(-1)]
    [TestCase(4)]
    public void ThereAreFourExtensions(int index)
    {
        Assert.That(() => StorageLayout.InventoryExtension(index), Throws.InstanceOf<ArgumentOutOfRangeException>());
    }

    [Test]
    public void EquipmentSlotNumbers()
    {
        var slots = new[]
        {
            EquipmentSlots.LeftHandSlot, EquipmentSlots.RightHandSlot, EquipmentSlots.HelmSlot, EquipmentSlots.ArmorSlot,
            EquipmentSlots.PantsSlot, EquipmentSlots.GlovesSlot, EquipmentSlots.BootsSlot, EquipmentSlots.WingsSlot,
            EquipmentSlots.PetSlot, EquipmentSlots.PendantSlot, EquipmentSlots.Ring1Slot, EquipmentSlots.Ring2Slot,
        };

        Assert.That(slots, Is.EqualTo(Enumerable.Range(0, 12)));
        Assert.That(EquipmentSlots.PentagramSlot, Is.EqualTo(236));
    }
}

// <copyright file="HandSlotRulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests which items can be held together.
/// </summary>
[TestFixture]
internal class HandSlotRulesTests
{
    private static readonly HandItem TwoHanded = new(2, false, false, false);
    private static readonly HandItem Sword = new(1, false, false, true);
    private static readonly HandItem Shield = new(2, true, false, false);
    private static readonly HandItem Arrows = new(1, false, true, false);

    /// <summary>GL-DROP-018.</summary>
    [Test]
    public void TwoHandedWeaponLeavesRoomForAmmunitionOnly()
    {
        Assert.That(HandSlotRules.Conflicts(EquipmentSlots.LeftHandSlot, TwoHanded, Arrows), Is.False);
        Assert.That(HandSlotRules.Conflicts(EquipmentSlots.LeftHandSlot, TwoHanded, Sword), Is.True);
        Assert.That(HandSlotRules.Conflicts(EquipmentSlots.RightHandSlot, Shield, TwoHanded), Is.True);
    }

    [Test]
    public void SecondWeaponNeedsAFreeHand()
    {
        Assert.That(HandSlotRules.Conflicts(EquipmentSlots.RightHandSlot, Sword, TwoHanded), Is.True);
        Assert.That(HandSlotRules.Conflicts(EquipmentSlots.RightHandSlot, TwoHanded, Sword), Is.True);
        Assert.That(HandSlotRules.Conflicts(EquipmentSlots.RightHandSlot, TwoHanded, Arrows), Is.False);
        Assert.That(HandSlotRules.Conflicts(EquipmentSlots.RightHandSlot, Arrows, TwoHanded), Is.False);
        Assert.That(HandSlotRules.Conflicts(EquipmentSlots.RightHandSlot, Shield, Sword), Is.False);
        Assert.That(HandSlotRules.Conflicts(EquipmentSlots.LeftHandSlot, Sword, Shield), Is.False);
    }

    [Test]
    public void EmptyHandAndOtherSlotsNeverConflict()
    {
        foreach (var item in new[] { TwoHanded, Sword, Shield, Arrows })
        {
            Assert.That(HandSlotRules.Conflicts(EquipmentSlots.LeftHandSlot, item, null), Is.False);
            Assert.That(HandSlotRules.Conflicts(EquipmentSlots.RightHandSlot, item, null), Is.False);
            Assert.That(HandSlotRules.Conflicts(EquipmentSlots.HelmSlot, item, TwoHanded), Is.False);
            Assert.That(HandSlotRules.Conflicts(20, item, Sword), Is.False);
        }
    }

    [Test]
    public void ItemWithoutWearableSlotsNeverConflicts()
    {
        foreach (var item in new[] { TwoHanded, Sword, Shield, Arrows })
        {
            foreach (var other in new[] { TwoHanded, Sword, Shield, Arrows })
            {
                foreach (var slot in new[] { EquipmentSlots.LeftHandSlot, EquipmentSlots.RightHandSlot })
                {
                    Assert.That(HandSlotRules.Conflicts(slot, item with { HasWearableSlots = false }, other), Is.False);
                    Assert.That(HandSlotRules.Conflicts(slot, item, other with { HasWearableSlots = false }), Is.False);
                }
            }
        }
    }

    private sealed record HandItem(int Width, bool IsShield, bool IsAmmunition, bool FitsEitherHand, bool HasWearableSlots = true) : IHandItem;
}

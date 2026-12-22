// <copyright file="ItemWearTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests how items wear off and how ammunition is used up.
/// </summary>
[TestFixture]
internal class ItemWearTests
{
    [TestCase(10f, 1f, DamageAttributes.Critical, 9f)]
    [TestCase(10f, 0f, DamageAttributes.Undefined, 10f)]
    [TestCase(10f, -1f, DamageAttributes.Undefined, 10f)]
    [TestCase(10f, 1f, DamageAttributes.Reflected, 10f)]
    public void AttacksUseAmmunition(float amount, float consumption, DamageAttributes attributes, float expected)
    {
        var attacker = new TestAttributes { { CombatAttribute.AmmunitionAmount, amount }, { CombatAttribute.AmmunitionConsumptionRate, consumption } };

        Assert.That(ItemWear.GetRemainingAmmunition(attacker, attributes), Is.EqualTo(expected));
    }

    [Test]
    public void OnlyTwoWeaponsAreRolled()
    {
        var random = new ScriptedRandomSource(0, 1);

        Assert.That(ItemWear.SelectWeaponSlot(false, random), Is.EqualTo(EquipmentSlots.LeftHandSlot));
        Assert.That(random.Draws, Is.Empty);
        Assert.That(ItemWear.SelectWeaponSlot(true, random), Is.EqualTo(EquipmentSlots.LeftHandSlot));
        Assert.That(ItemWear.SelectWeaponSlot(true, random), Is.EqualTo(EquipmentSlots.RightHandSlot));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..2", "int 0..2" }));
    }

    [Test]
    public void ArmorPartIsRolledFromHelmToBoots()
    {
        var random = new ScriptedRandomSource(2, 6);

        Assert.That(ItemWear.SelectArmorSlot(random), Is.EqualTo(EquipmentSlots.HelmSlot));
        Assert.That(ItemWear.SelectArmorSlot(random), Is.EqualTo(EquipmentSlots.BootsSlot));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 2..7", "int 2..7" }));
    }

    [Test]
    public void LossOfDurability()
    {
        Assert.That(ItemWear.GetWeaponLoss(690, 0.1f), Is.EqualTo(1).Within(1e-6));
        Assert.That(ItemWear.GetWeaponLoss(69, 0.5f), Is.EqualTo(0.5));
        Assert.That(ItemWear.GetWeaponLoss(100, 1), Is.EqualTo(100 / 69.0), "Unconfirmed: the text may also mean a division of whole numbers.");
        Assert.That(ItemWear.GetPetLoss(250), Is.EqualTo(2.5));
        Assert.That(ItemWear.GetArmorLoss(0.5f), Is.EqualTo(1.0 / 1128));
    }
}

// <copyright file="Batch36BrownPandaRingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;

/// <summary>Unit tests for Batch #36: Brown Panda Ring (13:77) power-ups.</summary>
[TestFixture]
internal sealed class Batch36BrownPandaRingTests
{
    /// <summary>Equipped Brown Panda Ring (13:77) grants all 6 expected power-ups in both ring slots.</summary>
    /// <param name="slot">The equipped ring slot.</param>
    [TestCase(EquipmentSlots.Ring1Slot)]
    [TestCase(EquipmentSlots.Ring2Slot)]
    public void BrownPandaRingGrantsAllSixPowerUps(int slot)
    {
        var ring = new PowerUpItem
        {
            Slot = (byte)slot,
            Group = 13,
            Number = 77,
            Durability = 10,
            IsJewelry = true,
        };

        var powerUps = ItemPowerUps.GetPowerUps(ring, new AttributeSystem([], [], []));
        var actual = powerUps.Select(p => (p.Target, p.Element.Value, p.Element.AggregateType)).ToList();

        Assert.Multiple(() =>
        {
            Assert.That((int)CharacterTransformationSkin.BrownPanda, Is.EqualTo(646));
            Assert.That(actual, Is.EquivalentTo(new (AttributeDefinition, float, AggregateType)[]
            {
                (Stats.TransformationSkin, 646f, AggregateType.AddRaw),
                (Stats.MoneyAmountRate, 1.5f, AggregateType.Multiplicate),
                (Stats.BaseDamageBonus, 30f, AggregateType.AddRaw),
                (Stats.CurseBaseDmg, 30f, AggregateType.AddRaw),
                (Stats.BonusExperienceRate, 0.30f, AggregateType.AddRaw),
                (Stats.IsBrownPandaRingEquipped, 1f, AggregateType.AddRaw),
            }));
        });
    }

    /// <summary>Brown Panda Ring skips broken items, unequipped slots, and attributes already defined in BasePowerUps, and leaves other rings unaffected.</summary>
    [Test]
    public void BrownPandaRingRespectsDurabilityDeduplicationAndOtherRings()
    {
        var attributes = new AttributeSystem([], [], []);
        var broken = new PowerUpItem { Slot = EquipmentSlots.Ring1Slot, Group = 13, Number = 77, Durability = 0, IsJewelry = true };
        var pandaRing = new PowerUpItem { Slot = EquipmentSlots.Ring1Slot, Group = 13, Number = 76, Durability = 10, IsJewelry = true };
        var seeded = new PowerUpItem
        {
            Slot = EquipmentSlots.Ring1Slot,
            Group = 13,
            Number = 77,
            Durability = 10,
            IsJewelry = true,
            BasePowerUps = [new BasePowerUp(Stats.TransformationSkin, 646f, AggregateType.AddRaw)],
        };

        Assert.Multiple(() =>
        {
            Assert.That(ItemPowerUps.GetPowerUps(broken, attributes), Is.Empty);
            Assert.That(ItemPowerUps.GetPowerUps(pandaRing, attributes), Is.Empty);
            Assert.That(ItemPowerUps.GetPowerUps(seeded, attributes).Count(p => p.Target == Stats.TransformationSkin), Is.EqualTo(1));
        });
    }
}

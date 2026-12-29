// <copyright file="ItemPowerUpsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using static HNMO.GameLogic.PowerUpOptionKind;

/// <summary>
/// Tests what worn items add to the attributes.
/// </summary>
[TestFixture]
internal class ItemPowerUpsTests
{
    private static readonly Dictionary<AttributeDefinition, string> Names = typeof(Stats).GetProperties()
        .Where(property => property.PropertyType == typeof(AttributeDefinition))
        .ToDictionary(property => (AttributeDefinition)property.GetValue(null)!, property => property.Name);

    private static readonly BasePowerUp[] Sword =
    [
        new(Stats.DoubleWieldWeaponCount, 1),
        new(Stats.EquippedWeaponCount, 1),
        new(Stats.MinimumPhysBaseDmgByWeapon, 120),
        new(Stats.MaximumPhysBaseDmgByWeapon, 150),
        new(Stats.AttackSpeed, 20),
    ];

    private static readonly BonusProfile Profile = new()
    {
        ArmorDefense = new(new Fixed(23), new Fixed(6)),
        ShieldDefenseRate = new(new Fixed(9), null),
        ShieldDefense = new(null, new Echo(), true),
        WeaponDamage = new(new Fixed(17), new Fixed(7)),
        StaffRise = new(new Fixed(23), new Fixed(3)),
        ScepterRise = new(new Fixed(25), new Fixed(5)),
        BookRise = new(new Fixed(27), new Fixed(9)),
    };

    /// <summary>GL-DROP-009, at full durability.</summary>
    [Test]
    public void AWeaponInTheRightHandHasItsOwnDamageAttributes()
    {
        Verify(new() { Slot = EquipmentSlots.RightHandSlot, BasePowerUps = Sword }, "DoubleWieldWeaponCount 1 AddRaw", "EquippedWeaponCount 1 AddRaw", "MinPhysBaseDmgByRightWeapon 120 AddRaw", "MaxPhysBaseDmgByRightWeapon 150 AddRaw", "AttackSpeed 20 AddRaw");
        Verify(new() { Slot = EquipmentSlots.LeftHandSlot, BasePowerUps = Sword }, "DoubleWieldWeaponCount 1 AddRaw", "EquippedWeaponCount 1 AddRaw", "MinimumPhysBaseDmgByWeapon 120 AddRaw", "MaximumPhysBaseDmgByWeapon 150 AddRaw", "AttackSpeed 20 AddRaw");
    }

    [Test]
    public void OnlyDoubleWieldAndStaffFlagsChangeTheRightHand()
    {
        BasePowerUp[] values = [new(Stats.MinimumPhysBaseDmgByWeapon, 5), new(Stats.StaffRise, 7)];
        var item = new PowerUpItem { Slot = EquipmentSlots.RightHandSlot, BasePowerUps = values };

        Verify(item, "MinimumPhysBaseDmgByWeapon 5 AddRaw", "StaffRise 7 AddRaw");
        Verify(item with { BasePowerUps = [.. values, new(Stats.IsOneHandedStaffEquipped, 1)] }, "MinPhysBaseDmgByRightWeapon 5 AddRaw", "IsOneHandedStaffEquipped 1 AddRaw");
        Verify(item with { BasePowerUps = [.. values, new(Stats.DoubleWieldWeaponCount, 1)] }, "MinPhysBaseDmgByRightWeapon 5 AddRaw", "DoubleWieldWeaponCount 1 AddRaw");
    }

    /// <summary>With 40 of 100 the factor is 0.8.</summary>
    [Test]
    public void OnlySomeBaseValuesDependOnTheDurability()
    {
        AttributeDefinition[] scaled = [Stats.DefenseBase, Stats.DefenseShield, Stats.DefenseRatePvm, Stats.MinimumPhysBaseDmgByWeapon, Stats.MaximumPhysBaseDmgByWeapon, Stats.StaffRise, Stats.ScepterRise, Stats.BookRise];
        foreach (var attribute in Names.Keys)
        {
            var item = new PowerUpItem { Durability = 40, BasePowerUps = [new(attribute, 10, AggregateType.Maximum) { LevelBonuses = [(1, 3), (2, 7)] }], Level = 2 };
            var element = ItemPowerUps.GetPowerUps(item, Attributes()).Single();

            Assert.That(element.Element.Value, Is.EqualTo(scaled.Contains(attribute) ? (10 * (1f - 0.2f)) + (7 * (1f - 0.2f)) : 17f), Names[attribute]);
            Assert.That(element.Element.AggregateType, Is.EqualTo(AggregateType.Maximum));
            Assert.That(element.Target, Is.EqualTo(attribute));
        }
    }

    [Test]
    public void ALevelWithoutEntryHasNoBonus()
    {
        var value = new BasePowerUp(Stats.DefenseBase, 10) { LevelBonuses = [(1, 3), (1, 5)] };

        Verify(new() { BasePowerUps = [value], Level = 1 }, "DefenseBase 13 AddRaw");
        Verify(new() { BasePowerUps = [value], Level = 2 }, "DefenseBase 10 AddRaw");
    }

    [TestCase(0, 100, 1)]
    [TestCase(11, 100, 1)]
    [TestCase(12, 100, 0)]
    [TestCase(236, 100, 0)]
    [TestCase(0, 0, 0)]
    [TestCase(0, -1, 0)]
    [TestCase(0, 0.01, 1)]
    public void OnlyWornAndUnbrokenItemsCount(byte slot, double durability, int expected)
    {
        var item = new PowerUpItem { Slot = slot, Durability = durability, BasePowerUps = [new(Stats.AttackSpeed, 1)] };
        Assert.That(ItemPowerUps.GetPowerUps(item, Attributes()), Has.Count.EqualTo(expected));
    }

    /// <summary>With 40 of 100 the factor is 0.8.</summary>
    /// <param name="kind">The kind of the option.</param>
    /// <param name="isJewelry">Whether the item is jewelry.</param>
    /// <param name="value">The value of a normal attribute.</param>
    /// <param name="recovery">The value of the health recovery.</param>
    [TestCase(Normal, false, 8, 10)]
    [TestCase(Normal, true, 10, 10)]
    [TestCase(AncientBonus, false, 8, 8)]
    [TestCase(AncientBonus, true, 8, 8)]
    [TestCase(Excellent, false, 10, 10)]
    [TestCase(Other, false, 10, 10)]
    public void OnlySomeOptionsDependOnTheDurability(PowerUpOptionKind kind, bool isJewelry, float value, float recovery)
    {
        PowerUpOption[] options = [new(kind, 0, new(Stats.DefenseBase, 10, AggregateType.AddFinal)), new(kind, 0, new(Stats.HealthRecoveryMultiplier, 10))];
        Verify(new() { Durability = 40, IsJewelry = isJewelry, Options = options }, $"DefenseBase {value} AddFinal", $"HealthRecoveryMultiplier {recovery} AddRaw");
    }

    [Test]
    public void TheLevelOfTheOptionOrOfTheItemSelectsTheEffect()
    {
        OptionEffectOfLevel<PowerUpEffect>[] levels = [new(2, 0, new(Stats.DefenseBase, 2)), new(3, 9, new(Stats.DefenseBase, 3))];
        var option = new PowerUpOption(Other, 2, new(Stats.DefenseBase, 1)) { Levels = levels };

        Verify(new() { Level = 3, Options = [option] }, "DefenseBase 2 AddRaw");
        Verify(new() { Level = 3, Options = [option with { FollowsItemLevel = true }] });
        Verify(new() { Level = 9, Options = [option with { Level = 3 }] }, "DefenseBase 3 AddRaw");
        Verify(new() { Level = 9, Options = [option with { FollowsItemLevel = true }] });
        Verify(new() { Level = 1, Options = [option with { FollowsItemLevel = true }] }, "DefenseBase 1 AddRaw");
        Verify(new() { Options = [new(Other, 2, null)] });
    }

    [Test]
    public void ANormalWizardryOptionIsLostInTheRightHand()
    {
        PowerUpEffect wizardry = new(Stats.WizardryBaseDmg, 4);
        var item = new PowerUpItem { Options = [new(Normal, 1, wizardry), new(Excellent, 1, wizardry), new(Normal, 1, new(Stats.PhysicalBaseDmg, 4))] };

        Verify(item, "WizardryBaseDmg 4 AddRaw", "WizardryBaseDmg 4 AddRaw", "PhysicalBaseDmg 4 AddRaw");
        Verify(item with { Slot = EquipmentSlots.RightHandSlot }, "WizardryBaseDmg 4 AddRaw", "PhysicalBaseDmg 4 AddRaw");
    }

    [Test]
    public void AnExcellentPendantAddsItsDamageAtTheEnd()
    {
        PowerUpEffect damage = new(Stats.PhysicalBaseDmg, 4);
        var item = new PowerUpItem { IsJewelry = true, Slot = EquipmentSlots.PendantSlot, Options = [new(Excellent, 0, damage), new(Normal, 0, damage), new(Excellent, 0, new(Stats.WizardryBaseDmg, 4))] };

        Verify(item, "PhysicalBaseDmg 4 AddFinal", "PhysicalBaseDmg 4 AddRaw", "WizardryBaseDmg 4 AddRaw");
        Verify(item with { Slot = EquipmentSlots.Ring1Slot }, "PhysicalBaseDmg 4 AddRaw", "PhysicalBaseDmg 4 AddRaw", "WizardryBaseDmg 4 AddRaw");
    }

    /// <summary>The correction isn't scaled by the durability, which gives a factor of 0.5 here, and follows the damage.</summary>
    /// <param name="slot">The hand.</param>
    /// <param name="minimum">The name of the attribute with the lowest damage.</param>
    /// <param name="maximum">The name of the attribute with the highest damage.</param>
    [TestCase(EquipmentSlots.LeftHandSlot, "MinimumPhysBaseDmgByWeapon", "MaximumPhysBaseDmgByWeapon")]
    [TestCase(EquipmentSlots.RightHandSlot, "MinPhysBaseDmgByRightWeapon", "MaxPhysBaseDmgByRightWeapon")]
    public void TheDamageIncreaseOfADoubleWieldWeaponIsCorrectedOnce(byte slot, string minimum, string maximum)
    {
        PowerUpOption increase = new(Excellent, 0, new(Stats.PhysicalBaseDmgIncrease, 1.02f, AggregateType.Multiplicate));
        var item = new PowerUpItem
        {
            Slot = slot,
            Durability = 10,
            DropLevel = 50,
            IsExcellent = true,
            BasePowerUps = [new(Stats.DoubleWieldWeaponCount, 1), new(Stats.MinimumPhysBaseDmgByWeapon, 10)],
            BonusProfile = Profile,
            Options = [increase, increase],
        };

        Verify(item, "DoubleWieldWeaponCount 1 AddRaw", $"{minimum} 5 AddRaw", "PhysicalBaseDmgIncrease 1.02 AddRaw", "PhysicalBaseDmgIncrease 1.02 AddRaw", $"{minimum} 8.5 AddRaw", $"{maximum} 8.5 AddRaw", "PhysicalBaseDmgIncrease -1 AddRaw");
        Verify(item with { BasePowerUps = [] }, "PhysicalBaseDmgIncrease 1.02 Multiplicate", "PhysicalBaseDmgIncrease 1.02 Multiplicate");
        Verify(item with { BasePowerUps = [new(Stats.DoubleWieldWeaponCount, 1)], Options = [] }, "DoubleWieldWeaponCount 1 AddRaw");
        Verify(item with { IsExcellent = false, BasePowerUps = [new(Stats.DoubleWieldWeaponCount, 1)], Options = [increase with { Kind = Other }] }, "DoubleWieldWeaponCount 1 AddRaw", "PhysicalBaseDmgIncrease 1.02 Multiplicate");
    }

    /// <summary>All excellent values come before the ancient ones, the minimum before the maximum.</summary>
    [Test]
    public void ExcellentAndAncientDamageOfAWeapon()
    {
        var item = new PowerUpItem { DropLevel = 50, IsAncient = true, BonusProfile = Profile, BasePowerUps = [new(Stats.MinimumPhysBaseDmgByWeapon, 25), new(Stats.MaximumPhysBaseDmgByWeapon, 40)] };
        string[] values = ["MinimumPhysBaseDmgByWeapon 25 AddRaw", "MaximumPhysBaseDmgByWeapon 40 AddRaw"];

        Verify(item, [.. values, "MinimumPhysBaseDmgByWeapon 17 AddRaw", "MaximumPhysBaseDmgByWeapon 17 AddRaw", "MinimumPhysBaseDmgByWeapon 7 AddRaw", "MaximumPhysBaseDmgByWeapon 7 AddRaw"]);
        Verify(item with { IsAncient = false, IsExcellent = true, FixedExcellentBonus = 31 }, [.. values, "MinimumPhysBaseDmgByWeapon 31 AddRaw", "MaximumPhysBaseDmgByWeapon 31 AddRaw"]);
        Verify(item with { IsAncient = false }, values);
    }

    /// <summary>
    /// With the real formulas: 25 x 25 / 50 + 5 = 17. The ancient drop level is 80: 5 + 80 / 40 = 7, or 50 + 70 = 120: 8.
    /// The item level doesn't count, and neither does a second value for the same attribute.
    /// </summary>
    /// <param name="ancientDropLevelBonus">The additional drop level of ancient items.</param>
    /// <param name="ancient">The expected ancient bonus.</param>
    [TestCase(30, 7)]
    [TestCase(70, 8)]
    public void TheDropLevelReachesTheFormulas(int ancientDropLevelBonus, int ancient)
    {
        var item = new PowerUpItem
        {
            Level = 10,
            DropLevel = 50,
            IsAncient = true,
            BonusProfile = new() { WeaponDamage = new(new Formula(25, 5, 0), new Formula(0, 5, 40)), AncientDropLevelBonus = ancientDropLevelBonus },
            BasePowerUps = [new(Stats.MinimumPhysBaseDmgByWeapon, 25), new(Stats.MinimumPhysBaseDmgByWeapon, 40)],
        };

        Verify(
            item,
            "MinimumPhysBaseDmgByWeapon 25 AddRaw",
            "MinimumPhysBaseDmgByWeapon 40 AddRaw",
            "MinimumPhysBaseDmgByWeapon 17 AddRaw",
            "MaximumPhysBaseDmgByWeapon 17 AddRaw",
            $"MinimumPhysBaseDmgByWeapon {ancient} AddRaw",
            $"MaximumPhysBaseDmgByWeapon {ancient} AddRaw");
    }

    /// <summary>Only a normal option without levels keeps its own effect above level 1.</summary>
    /// <param name="kind">The kind of the option.</param>
    /// <param name="expected">The expected values.</param>
    [TestCase(Normal, "AttackSpeed 7 AddRaw")]
    [TestCase(Excellent)]
    [TestCase(Other)]
    public void FixedOptions(PowerUpOptionKind kind, params string[] expected)
        => Verify(new() { Options = [new(kind, 2, new(Stats.AttackSpeed, 7))] }, expected);

    /// <summary>Unconfirmed: an option without an effect at its level gives neither the increase nor the correction.</summary>
    /// <param name="level">The level of the option.</param>
    /// <param name="expected">The number of values for the increase.</param>
    [TestCase(1, 0)]
    [TestCase(2, 2)]
    [TestCase(3, 0)]
    public void TheCorrectionNeedsAnActiveIncrease(int level, int expected)
    {
        PowerUpEffect increase = new(Stats.PhysicalBaseDmgIncrease, 1.02f, AggregateType.Multiplicate);
        var item = new PowerUpItem
        {
            IsExcellent = true,
            BasePowerUps = [new(Stats.DoubleWieldWeaponCount, 1)],
            Options = [new(Excellent, level, null) { Levels = [new(2, 0, increase)] }],
        };

        Assert.That(ItemPowerUps.GetPowerUps(item, Attributes()).Count(powerUp => powerUp.Target == Stats.PhysicalBaseDmgIncrease), Is.EqualTo(expected));
    }

    /// <summary>The fixed bonus is only for weapons.</summary>
    [Test]
    public void ArmorAndShieldBonuses()
    {
        var item = new PowerUpItem
        {
            Slot = EquipmentSlots.HelmSlot,
            Level = 1,
            Durability = 40,
            DropLevel = 72,
            IsAncient = true,
            BonusProfile = Profile,
            FixedExcellentBonus = 50,
            BasePowerUps = [new(Stats.DefenseBase, 30)],
        };
        Verify(item with { IsArmorPart = true }, "DefenseBase 24 AddRaw", "DefenseBase 18.4 AddRaw", "DefenseBase 4.8 AddRaw");
        Verify(item, "DefenseBase 24 AddRaw");

        // The ancient bonus of the shield is the value with the bonus of the level: 10 + 5.
        BasePowerUp[] shield = [new(Stats.DefenseShield, 10) { LevelBonuses = [(1, 5)] }, new(Stats.DefenseRatePvm, 20)];
        item = item with { Slot = EquipmentSlots.RightHandSlot, BasePowerUps = shield };
        Verify(item with { IsShield = true }, "DefenseShield 12 AddRaw", "DefenseRatePvm 16 AddRaw", "DefenseRatePvm 7.2 AddRaw", "DefenseShield 12 AddRaw");
        Verify(item, "DefenseShield 12 AddRaw", "DefenseRatePvm 16 AddRaw");
    }

    /// <summary>Only the staff has to be in the left hand. Each bonus is halved.</summary>
    [Test]
    public void RiseBonuses()
    {
        var item = new PowerUpItem
        {
            DropLevel = 50,
            IsAncient = true,
            BonusProfile = Profile,
            BasePowerUps = [new(Stats.BookRise, 1), new(Stats.ScepterRise, 2), new(Stats.StaffRise, 3)],
        };
        string[] values = ["BookRise 1 AddRaw", "ScepterRise 2 AddRaw", "StaffRise 3 AddRaw"];
        string[] others = ["ScepterRise 12 AddRaw", "ScepterRise 2 AddRaw", "BookRise 13 AddRaw", "BookRise 4 AddRaw"];

        Verify(item, [.. values, "StaffRise 11 AddRaw", "StaffRise 1 AddRaw", .. others]);
        Verify(item with { Slot = EquipmentSlots.RightHandSlot }, [.. values, .. others]);
        Verify(item with { IsAncient = false, IsExcellent = true, FixedExcellentBonus = 31 }, [.. values, "StaffRise 15 AddRaw", "ScepterRise 15 AddRaw", "BookRise 15 AddRaw"]);
    }

    [Test]
    public void AncientJewelryRaisesTheDamageOfItsElement()
    {
        var item = new PowerUpItem { Slot = EquipmentSlots.Ring2Slot, Durability = 25, IsJewelry = true, IsAncient = true, BasePowerUps = [new(Stats.IceResistance, 1), new(Stats.AttackSpeed, 1)] };
        string[] values = ["IceResistance 1 AddRaw", "AttackSpeed 1 AddRaw"];

        Verify(item, [.. values, "IceDamageBonus 3.5 AddRaw"]);
        Verify(item with { IsAncient = false, IsExcellent = true }, values);
        Verify(item with { IsJewelry = false }, values);
    }

    [TestCase(4, true, "HorseLevel 50 AddRaw")]
    [TestCase(5, true, "RavenLevel 50 AddRaw")]
    [TestCase(4, false, null)]
    public void TrainablePetsGiveTheirLevel(int number, bool isTrainable, string? expected)
    {
        Verify(new() { Slot = EquipmentSlots.PetSlot, Group = 13, Number = number, IsTrainablePet = isTrainable, Durability = 1, Level = 50 }, expected is null ? [] : [expected]);
    }

    /// <summary>Which attributes the attack bonus of a third wing raises.</summary>
    /// <param name="number">The number of the wing.</param>
    /// <param name="wizardry">Whether it raises wizardry damage.</param>
    /// <param name="curse">Whether it raises curse damage.</param>
    [TestCase(36, false, false)]
    [TestCase(37, true, false)]
    [TestCase(38, false, false)]
    [TestCase(39, true, false)]
    [TestCase(40, false, false)]
    [TestCase(43, true, true)]
    [TestCase(50, false, false)]
    public void ThirdWingsPassOnTheMasterBonuses(int number, bool wizardry, bool curse)
    {
        var attributes = Attributes((Stats.MasterWingDefenseBonus, 10), (Stats.MasterWingAttackBonus, 20), (Stats.MasterWingAbsorbBonus, 0.25f));
        List<string> expected = ["DefenseFinal 10 AddFinal", "MinimumPhysBaseDmg 20 AddRaw", "MaximumPhysBaseDmg 20 AddRaw"];
        expected.AddRange(wizardry ? ["MinimumWizBaseDmg 20 AddRaw", "MaximumWizBaseDmg 20 AddRaw"] : []);
        expected.AddRange(curse ? ["MinimumCurseBaseDmg 20 AddRaw", "MaximumCurseBaseDmg 20 AddRaw"] : []);
        expected.Add("DamageReceiveDecrement 0.75 Multiplicate");

        var wing = new PowerUpItem { Slot = EquipmentSlots.WingsSlot, Durability = 1, Group = 12, Number = number };
        Assert.That(Describe(ItemPowerUps.GetPowerUps(wing, attributes)), Is.EqualTo(expected));
        Assert.That(ItemPowerUps.GetPowerUps(wing with { Group = 13 }, attributes), Is.Empty);
        Assert.That(ItemPowerUps.GetPowerUps(wing with { Number = 41 }, attributes), Is.Empty);
    }

    [Test]
    public void WingBonusesNeedAPositiveValueAndThenFollowIt()
    {
        var attributes = Attributes((Stats.MasterWingDefenseBonus, 0), (Stats.MasterWingAttackBonus, -1), (Stats.MasterWingAbsorbBonus, 0.25f));
        var wing = new PowerUpItem { Slot = EquipmentSlots.WingsSlot, Group = 12, Number = 36 };
        var absorb = ItemPowerUps.GetPowerUps(wing, attributes).Single().Element;
        var changes = 0;
        absorb.ValueChanged += (_, _) => changes++;

        attributes[Stats.MasterWingAbsorbBonus] = 1.5f;
        Assert.That((absorb.Value, changes), Is.EqualTo((0f, 1)));
        attributes[Stats.MasterWingAbsorbBonus] = 0;
        Assert.That((absorb.Value, changes), Is.EqualTo((1f, 2)));

        ((IDisposable)absorb).Dispose();
        attributes[Stats.MasterWingAbsorbBonus] = 0.5f;
        Assert.That(changes, Is.EqualTo(2));
    }

    /// <summary>The related value keeps its size when the durability lowers the constant.</summary>
    [Test]
    public void RelatedValuesFollowTheAttributesWithoutTheDurability()
    {
        var attributes = Attributes((Stats.TotalStrength, 100), (Stats.TotalAgility, 3));
        var effect = new PowerUpEffect(Stats.DefenseBase, 10, AggregateType.AddFinal)
        {
            RelatedValues = [new(Stats.TotalStrength, 0.5f), new(Stats.DefenseBase, Stats.TotalAgility, Stats.TotalStrength)],
        };
        var item = new PowerUpItem { Durability = 40, Options = [new(Normal, 1, effect)] };
        var result = ItemPowerUps.GetPowerUps(item, attributes);

        Assert.That(Describe(result), Is.EqualTo(new[] { "DefenseBase 8 AddFinal", "DefenseBase 50 AddFinal", "DefenseBase 300 AddFinal" }));
        attributes[Stats.TotalStrength] = 200;
        Assert.That(Describe(result), Is.EqualTo(new[] { "DefenseBase 8 AddFinal", "DefenseBase 100 AddFinal", "DefenseBase 600 AddFinal" }));

        item = item with { Options = [new(Normal, 1, effect with { Constant = 0, AggregateType = AggregateType.Multiplicate })] };
        Assert.That(Describe(ItemPowerUps.GetPowerUps(item, attributes)), Is.EqualTo(new[] { "DefenseBase 100 Multiplicate", "DefenseBase 600 Multiplicate" }));
    }

    [Test]
    public void TheOrderIsFixed()
    {
        var item = new PowerUpItem
        {
            Group = 12,
            Number = 36,
            DropLevel = 50,
            Level = 5,
            IsTrainablePet = true,
            IsArmorPart = true,
            IsShield = true,
            IsJewelry = true,
            IsAncient = true,
            IsExcellent = true,
            BonusProfile = Profile,
            BasePowerUps = [new(Stats.FireResistance, 1), new(Stats.BookRise, 1), new(Stats.ScepterRise, 1), new(Stats.StaffRise, 1), new(Stats.DoubleWieldWeaponCount, 1), new(Stats.MinimumPhysBaseDmgByWeapon, 1), new(Stats.DefenseShield, 1), new(Stats.DefenseRatePvm, 1), new(Stats.DefenseBase, 1)],
            Options = [new(Excellent, 0, new(Stats.PhysicalBaseDmgIncrease, 1)), new(Other, 0, new(Stats.AttackSpeed, 1))],
        };
        var names = ItemPowerUps.GetPowerUps(item, Attributes((Stats.MasterWingDefenseBonus, 1))).Select(powerUp => Names[powerUp.Target]);

        Assert.That(names.Skip(9), Is.EqualTo(new[]
        {
            "PhysicalBaseDmgIncrease", "AttackSpeed",
            "DefenseBase", "DefenseBase", "DefenseRatePvm", "DefenseShield",
            "MinimumPhysBaseDmgByWeapon", "MaximumPhysBaseDmgByWeapon", "MinimumPhysBaseDmgByWeapon", "MaximumPhysBaseDmgByWeapon",
            "PhysicalBaseDmgIncrease", "StaffRise", "StaffRise", "ScepterRise", "ScepterRise", "BookRise", "BookRise", "FireDamageBonus",
            "RavenLevel", "DefenseFinal",
        }));
    }

    /// <summary>The bonus for complete armor sets comes last and only once.</summary>
    [Test]
    public void SetsAndCombinations()
    {
        var attributes = Attributes((Stats.ArmorSetDefenseBonus, 7), (Stats.TotalStrength, 100));
        PowerUpEffect[] options = [new(Stats.DefenseBase, 1.05f, AggregateType.Multiplicate), new(Stats.AttackSpeed, 0) { RelatedValues = [new(Stats.TotalStrength, 0.1f)] }];
        PowerUpEffect[] combinations = [new(Stats.DoubleDamageChance, 0.03f)];
        string[] expected = ["DefenseBase 1.05 Multiplicate", "AttackSpeed 10 AddRaw", "DoubleDamageChance 0.03 AddRaw"];

        Assert.That(Describe(ItemPowerUps.GetSetPowerUps(new(options, true), combinations, attributes)), Is.EqualTo(expected.Append("DefenseFinal 7 AddFinal")));
        Assert.That(Describe(ItemPowerUps.GetSetPowerUps(new(options, false), combinations, attributes)), Is.EqualTo(expected));
    }

    /// <summary>Cape of Lord (13:30) applies 10% + 1% per level damage absorption unless already configured.</summary>
    [Test]
    public void CapeOfLordAbsorptionMatchesLevelAndDoesNotDuplicateConfig()
    {
        var cape0 = new PowerUpItem { Slot = EquipmentSlots.WingsSlot, Group = 13, Number = 30, Level = 0 };
        var cape9 = cape0 with { Level = 9 };
        var capeWithConfig = cape9 with { BasePowerUps = [new(Stats.DamageReceiveDecrement, 0.75f, AggregateType.Multiplicate)] };

        Assert.Multiple(() =>
        {
            Assert.That(Describe(ItemPowerUps.GetPowerUps(cape0, Attributes())), Is.EqualTo(new[] { "DamageReceiveDecrement 0.9 Multiplicate" }));
            Assert.That(Describe(ItemPowerUps.GetPowerUps(cape9, Attributes())), Is.EqualTo(new[] { "DamageReceiveDecrement 0.81 Multiplicate" }));
            Assert.That(Describe(ItemPowerUps.GetPowerUps(capeWithConfig, Attributes())), Is.EqualTo(new[] { "DamageReceiveDecrement 0.75 Multiplicate" }));
        });
    }

    private static void Verify(PowerUpItem item, params string[] expected)
        => Assert.That(Describe(ItemPowerUps.GetPowerUps(item, Attributes())), Is.EqualTo(expected));

    private static IEnumerable<string> Describe(IEnumerable<ItemPowerUp> powerUps)
        => powerUps.Select(powerUp => FormattableString.Invariant($"{Names[powerUp.Target]} {powerUp.Element.Value:0.####} {powerUp.Element.AggregateType}")).ToList();

    private static AttributeSystem Attributes(params (AttributeDefinition Attribute, float Value)[] values)
        => new(values.Select(value => new StatAttribute(value.Attribute, value.Value)), [], []);

    private sealed record Fixed(int Value) : IBonusTerm
    {
        public int Compute(int value, int dropLevel) => this.Value;
    }

    private sealed record Formula(int Times, int Add, int Divisor) : IBonusTerm
    {
        public int Compute(int value, int dropLevel) => (value * this.Times / dropLevel) + this.Add + (this.Divisor == 0 ? 0 : dropLevel / this.Divisor);
    }

    private sealed record Echo : IBonusTerm
    {
        public int Compute(int value, int dropLevel) => value;
    }
}

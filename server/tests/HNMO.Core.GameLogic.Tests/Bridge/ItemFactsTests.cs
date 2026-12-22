// <copyright file="ItemFactsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Bridge;

using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;
using static ModelBuilder;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests what the rules see of a stored item.</summary>
[TestFixture]
internal class ItemFactsTests
{
    /// <summary>An item without a kind has no facts.</summary>
    [Test]
    public void ItemNeedsAKind() => Assert.That(() => Facts(new Model.Item()), Throws.ArgumentException);

    /// <summary>The kinds of items are told apart by their slots, group and values.</summary>
    /// <param name="group">The group.</param>
    /// <param name="slots">The slots.</param>
    /// <param name="expected">The expected kinds.</param>
    [TestCase(0, new[] { 0, 1 }, "either")]
    [TestCase(0, new[] { 0 }, "")]
    [TestCase(0, new[] { 0, 7 }, "")]
    [TestCase(6, new[] { 1 }, "shield")]
    [TestCase(7, new[] { 2 }, "armor")]
    [TestCase(11, new[] { 6 }, "armor")]
    [TestCase(12, new[] { 7 }, "")]
    [TestCase(13, new[] { 8 }, "")]
    [TestCase(13, new[] { 9 }, "jewelry")]
    [TestCase(13, new[] { 10, 11 }, "jewelry")]
    [TestCase(13, new[] { 11 }, "jewelry")]
    [TestCase(14, new int[0], "")]
    public void KindsAreFound(byte group, int[] slots, string expected)
    {
        var definition = Definition(slots);
        definition.Group = group;
        var facts = Facts(Item(definition));
        var kinds = new[] { (facts.FitsEitherHand, "either"), (facts.IsShield, "shield"), (facts.IsArmorPart, "armor"), (facts.IsJewelry, "jewelry") };
        Assert.That(string.Join(',', kinds.Where(x => x.Item1).Select(x => x.Item2)), Is.EqualTo(expected));
        Assert.That((facts.HasWearableSlots, facts.IsWearable), Is.EqualTo((slots.Length > 0, slots.Length > 0)));
    }

    /// <summary>A ring which transforms the character is found by its value.</summary>
    [Test]
    public void TransformationRingIsFound()
    {
        var definition = Definition(EquipmentSlots.Ring1Slot, EquipmentSlots.Ring2Slot);
        Assert.That(Facts(Item(definition)).IsTransformationRing, Is.False);
        definition.BasePowerUpAttributes.Add(BaseValue(Stats.TransformationSkin, 7));
        Assert.That(Facts(Item(definition)).IsTransformationRing, Is.True);
    }

    /// <summary>The plain values come from the item or its kind.</summary>
    [Test]
    public void ValuesAreHandedOn()
    {
        var definition = Definition(EquipmentSlots.LeftHandSlot);
        (definition.Group, definition.Number, definition.Value, definition.ExcellentBonus, definition.IsAmmunition) = (5, 9, 1234, 17, true);
        var item = Item(definition, 11);
        (item.ItemSlot, item.Durability) = (1, 12.5);
        var facts = Facts(item);
        Assert.That((facts.Group, facts.Number, facts.Value, facts.FixedExcellentBonus, facts.IsAmmunition), Is.EqualTo((5, 9, 1234, 17, true)));
        Assert.That((facts.Level, facts.Slot, facts.Durability, facts.BaseDurability, facts.DropLevel, facts.Width, facts.Height), Is.EqualTo((11, (byte)1, 12.5, 40, 30, 2, 3)));
        Assert.That((facts.IsTrainablePet, facts.IsWing), Is.EqualTo((false, false)));

        definition.PetExperienceFormula = "level";
        (item.Level, item.Durability) = (3, 7);
        Assert.That((facts.IsTrainablePet, facts.Level, facts.Durability), Is.EqualTo((true, 3, 7.0)), "The facts show the current values.");
    }

    /// <summary>Wings are found as the data model finds them.</summary>
    [Test]
    public void WingsAreFound()
    {
        var definition = Definition(EquipmentSlots.WingsSlot);
        (definition.Group, definition.Durability) = (12, 200);
        Assert.That(Facts(Item(definition)).IsWing, Is.True);
    }

    /// <summary>An item can change into another kind.</summary>
    [Test]
    public void KindOfTheItemCanChange()
    {
        var item = Item(Definition(3));
        var facts = Facts(item);
        var other = Definition();
        (other.Group, other.Number, other.DropLevel) = (14, 28, 7);
        item.Definition = other;
        Assert.That((facts.Definition, facts.Group, facts.DropLevel, facts.IsArmorPart), Is.EqualTo(((ItemDefinition)other, 14, 7, false)));
        item.Definition = null;
        Assert.That(() => facts.Group, Throws.InvalidOperationException);
    }

    /// <summary>The options decide about the price.</summary>
    [Test]
    public void OptionsAreCounted()
    {
        var facts = Facts(Item(
            Definition(0),
            9,
            (Option(ItemOptionTypes.Luck), 1),
            (Option(ItemOptionTypes.Option, Stats.PhysicalBaseDmg, 4), 3),
            (Option(ItemOptionTypes.Excellent), 0),
            (Option(ItemOptionTypes.Excellent), 0),
            (Option(ItemOptionTypes.Wing), 0),
            (Option(ItemOptionTypes.GuardianOption), 0)));
        Assert.That((facts.HasLuck, facts.OptionLevel, facts.OptionCount, facts.HealthRecoveryOptionLevel), Is.EqualTo((true, 3, 1, 0)));
        Assert.That((facts.ExcellentOptionCount, facts.IsExcellent, facts.WingOptionCount, facts.HasGuardianOption), Is.EqualTo((2, true, 1, true)));

        var plain = Facts(Item(Definition(0)));
        Assert.That((plain.HasLuck, plain.OptionLevel, plain.OptionCount, plain.HealthRecoveryOptionLevel), Is.EqualTo((false, 0, 0, 0)));
        Assert.That((plain.ExcellentOptionCount, plain.IsExcellent, plain.WingOptionCount, plain.HasGuardianOption, plain.IsAncient), Is.EqualTo((0, false, 0, false, false)));
    }

    /// <summary>The option for the recovery of health is found by its attribute, which can stand at the level only.</summary>
    /// <param name="hasOwnEffect">If set to <c>true</c>, the option has the effect itself.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void HealthRecoveryOptionIsFound(bool hasOwnEffect)
    {
        var option = Option(ItemOptionTypes.Option, Stats.HealthRecoveryMultiplier, 0.01f, (1, 0.01f), (2, 0.02f));
        option.PowerUpDefinition = hasOwnEffect ? option.PowerUpDefinition : null;
        Assert.That(Facts(Item(Definition(10, 11), 0, (option, 2))).HealthRecoveryOptionLevel, Is.EqualTo(2));
    }

    /// <summary>The option for the recovery of health is also found by the attribute of a later level.</summary>
    [Test]
    public void HealthRecoveryOptionOfALaterLevel()
    {
        var option = Option(ItemOptionTypes.Option, Stats.HealthRecoveryMultiplier, 0.01f, (1, null), (2, 0.02f));
        option.PowerUpDefinition = null;
        Assert.That(Facts(Item(Definition(10, 11), 0, (option, 1))).HealthRecoveryOptionLevel, Is.EqualTo(1));
    }

    /// <summary>The option for the recovery of health doesn't need levels.</summary>
    [Test]
    public void HealthRecoveryOptionWithoutLevels()
        => Assert.That(Facts(Item(Definition(10, 11), 0, (Option(ItemOptionTypes.Option, Stats.HealthRecoveryMultiplier, 0.01f), 1))).HealthRecoveryOptionLevel, Is.EqualTo(1));

    /// <summary>One skill doesn't raise the price.</summary>
    /// <param name="hasSkill">If set to <c>true</c>, the item has its skill.</param>
    /// <param name="number">The number of the skill.</param>
    /// <param name="expected">The expected result.</param>
    [TestCase(true, 20, true)]
    [TestCase(true, 66, false)]
    [TestCase(false, 20, false)]
    public void SkillCountsForThePrice(bool hasSkill, short number, bool expected)
    {
        var definition = Definition(0);
        definition.Skill = new Model.Skill { Number = number };
        var item = Item(definition);
        item.HasSkill = hasSkill;
        Assert.That(Facts(item).HasSkill, Is.EqualTo(expected));
    }

    /// <summary>Only a set with an ancient option makes an item ancient.</summary>
    [Test]
    public void AncientItemIsFound()
    {
        var definition = Definition(3);
        var set = Set([definition], Option(ItemOptionTypes.Option));
        var item = Item(definition);
        Assert.That(Facts(item).IsAncient, Is.False);
        item.ItemSetGroups.Add(set.Items.Single());
        Assert.That(Facts(item).IsAncient, Is.False);
        item.ItemSetGroups.Add(Set([definition], Option(ItemOptionTypes.AncientOption)).Items.Single());
        Assert.That(Facts(item).IsAncient, Is.True);
    }

    /// <summary>The requirements keep their order. Both names of a required value mean the same.</summary>
    [Test]
    public void RequirementsAreHandedOn()
    {
        var definition = Definition(3);
        AttributeDefinition[] attributes =
        [
            Stats.Level, Stats.TotalStrength, Stats.TotalStrengthRequirementValue, Stats.TotalAgility, Stats.TotalAgilityRequirementValue,
            Stats.TotalVitality, Stats.TotalVitalityRequirementValue, Stats.TotalEnergy, Stats.TotalEnergyRequirementValue,
            Stats.TotalLeadership, Stats.TotalLeadershipRequirementValue, Stats.CanFly,
        ];
        Array.ForEach(attributes, x => definition.Requirements.Add(Requirement(x, 80)));
        definition.Requirements.Add(Requirement(Stats.Level, 90, 5));
        Assert.That(Facts(Item(definition)).Requirements, Is.EqualTo(new ItemRequirement[]
        {
            new(ItemRequirementKind.Level, 80), new(ItemRequirementKind.Strength, 80), new(ItemRequirementKind.Strength, 80),
            new(ItemRequirementKind.Agility, 80), new(ItemRequirementKind.Agility, 80), new(ItemRequirementKind.Vitality, 80),
            new(ItemRequirementKind.Vitality, 80), new(ItemRequirementKind.Energy, 80), new(ItemRequirementKind.Energy, 80),
            new(ItemRequirementKind.Leadership, 80), new(ItemRequirementKind.Leadership, 80), new(ItemRequirementKind.Other, 80),
            new(ItemRequirementKind.Level, 90, 5),
        }));
    }

    /// <summary>Options which lower a requirement are found, with the value for their level and their own one.</summary>
    [Test]
    public void ReductionsAreHandedOn()
    {
        var byItemLevel = Option(ItemOptionTypes.HarmonyOption, Stats.RequiredEnergyReduction, 1, (9, 33));
        byItemLevel.LevelType = LevelType.ItemLevel;
        var facts = Facts(Item(
            Definition(3),
            9,
            (Option(ItemOptionTypes.Luck, Stats.CriticalDamageChance, 1), 1),
            (Option(ItemOptionTypes.HarmonyOption, Stats.RequiredStrengthReduction, 5, (1, 10), (2, 15)), 2),
            (Option(ItemOptionTypes.HarmonyOption, Stats.RequiredAgilityReduction, 5, (1, 10)), 2),
            (byItemLevel, 2),
            (Option(ItemOptionTypes.HarmonyOption, Stats.RequiredVitalityReduction, 6), 0),
            (Option(ItemOptionTypes.HarmonyOption, Stats.RequiredLeadershipReduction, 7), 0)));
        Assert.That(facts.RequirementReductions, Is.EqualTo(new RequirementReduction[]
        {
            new(ItemRequirementKind.Strength, 15, 5), new(ItemRequirementKind.Agility, null, 5), new(ItemRequirementKind.Energy, 33, 1),
            new(ItemRequirementKind.Vitality, null, 6), new(ItemRequirementKind.Leadership, null, 7),
        }));
    }

    /// <summary>The settings for prices keep the first price of a level.</summary>
    [Test]
    public void PriceSettingsAreHandedOn()
    {
        var definition = Definition(0);
        Assert.That(Facts(Item(definition)).PriceDefinition, Is.Null);
        definition.PriceDefinition = new Model.ItemPriceDefinition
        {
            BasePriceFormula = "DropLevel",
            QuantityScaling = ItemPriceQuantityScaling.ByFillRatio,
            Modifiers = ItemPriceModifiers.Luck,
            SellingPriceRounding = ItemPriceRounding.Tens,
        };
        foreach (var (level, price) in new[] { (0, 100L), (7, 5_000_000_000L), (7, 1L) })
        {
            definition.PriceDefinition.PricePerLevel.Add(new Model.ItemLevelPrice { Id = Guid.NewGuid(), Level = level, Price = price });
        }

        var rule = Facts(Item(definition)).PriceDefinition!;
        Assert.That((rule.BasePriceFormula, rule.Quantity, rule.Modifiers, rule.SellingPriceRounding), Is.EqualTo(("DropLevel", ItemPriceQuantityScaling.ByFillRatio, ItemPriceModifiers.Luck, ItemPriceRounding.Tens)));
        Assert.That(rule.PricePerLevel, Is.EquivalentTo(new Dictionary<int, long> { [0] = 100, [7] = 5_000_000_000 }));
    }

    /// <summary>An item which the rule for stacks knows counts as a stack.</summary>
    [Test]
    [NonParallelizable]
    public void StackIsFound()
    {
        var before = ItemExtensions.StackLimit;
        var item = Item(Definition());
        try
        {
            ItemExtensions.StackLimit = null;
            Assert.That(Facts(item).IsStackable, Is.False);
            ItemExtensions.StackLimit = x => x == item ? 50 : null;
            Assert.That(Facts(item).IsStackable, Is.True);
            Assert.That(Facts(Item(Definition())).IsStackable, Is.False);
        }
        finally
        {
            ItemExtensions.StackLimit = before;
        }
    }

    /// <summary>GL-DROP-013 with a stored item.</summary>
    [Test]
    public void PriceOfAStoredItem()
    {
        var definition = Definition(3);
        definition.DropLevel = 50;
        var item = Item(definition, 9, (Option(ItemOptionTypes.Luck), 1), (Option(ItemOptionTypes.Option, Stats.DefenseBase, 4), 4), (Option(ItemOptionTypes.Excellent), 0));
        Assert.That(new ItemPriceCalculator().CalculateFinalBuyingPrice(Facts(item)), Is.EqualTo(11_908_400));
        Assert.That(new ItemPriceCalculator().CalculateSellingPrice(Facts(item)), Is.EqualTo(3_969_400));
    }

    private static ItemFacts Facts(Model.Item item) => new(item, new ResolvedItemStatProfile(new Model.GameConfiguration()));
}

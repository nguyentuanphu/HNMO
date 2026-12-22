// <copyright file="ItemRequirementsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using static HNMO.GameLogic.ItemRequirementKind;

/// <summary>
/// Tests what items require from a character.
/// </summary>
[TestFixture]
internal class ItemRequirementsTests
{
    private static readonly ItemRequirementKind[] Stats = [Strength, Agility, Vitality, Energy, Leadership];

    private static readonly ItemRequirementProfile Default = ItemRequirementProfile.Default;

    /// <summary>GL-DROP-011: drop level 72 + 25 + 9 x 3 = 124, 20 + 100 x 124 x 3 % = 392, + 4 x 5 = 412, - 15 = 397.</summary>
    [Test]
    public void RequiredStrength()
    {
        var item = new RequiringItem { DropLevel = 72, Level = 9, IsExcellent = true };
        var armor = Default with { StrengthPerOptionLevel = 5 };

        Assert.That(GetValue(item, Strength, 100, armor), Is.EqualTo(392));
        Assert.That(GetValue(item with { OptionLevel = 4 }, Strength, 100, armor), Is.EqualTo(412));
        Assert.That(GetValue(item with { OptionLevel = 4, RequirementReductions = [new(Strength, 15)] }, Strength, 100, armor), Is.EqualTo(397));
    }

    /// <summary>GL-DROP-012, and which part each setting adds.</summary>
    /// <param name="value">The stored value.</param>
    /// <param name="isExcellent">Whether the item is excellent.</param>
    /// <param name="excellentRaises">Whether excellent items require more.</param>
    /// <param name="isPet">Whether the item is a trainable pet.</param>
    /// <param name="expected">The required level.</param>
    [TestCase(60, true, true, false, 124)]
    [TestCase(60, false, true, false, 104)]
    [TestCase(60, true, false, false, 104)]
    [TestCase(60, true, true, true, 80)]
    [TestCase(0, true, true, false, 0)]
    [TestCase(int.MaxValue, true, true, false, int.MaxValue)]
    public void RequiredLevel(int value, bool isExcellent, bool excellentRaises, bool isPet, int expected)
    {
        var item = new RequiringItem { Level = 11, IsExcellent = isExcellent, IsTrainablePet = isPet, OptionLevel = 4, RequirementReductions = [new(Level, 7)] };
        var profile = Default with { LevelPerItemLevel = 4, ExcellentRaisesLevel = excellentRaises, ExcellentLevelAdd = 20 };

        Assert.That(GetValue(item, Level, value, profile), Is.EqualTo(expected));
    }

    [Test]
    public void TheDefaultProfileKeepsTheRequiredLevel()
    {
        Assert.That(GetValue(new RequiringItem { Level = 11, IsExcellent = true, IsAncient = true }, Level, 60), Is.EqualTo(60));
    }

    [Test]
    public void DefaultFormulas()
    {
        var item = new RequiringItem { DropLevel = 50, Level = 5, OptionLevel = 2 };

        // The drop level is 50 + 5 x 3 = 65. Only the strength counts the option, and the energy has 4 %.
        Assert.That(Stats.Select(kind => GetValue(item, kind, 33)), Is.EqualTo(new[] { 84 + 8, 84, 84, 105, 84 }));
    }

    [TestCase(false, false, 170)]
    [TestCase(false, true, 245)]
    [TestCase(true, false, 260)]
    [TestCase(true, true, 260)]
    public void AncientComesBeforeExcellent(bool isAncient, bool isExcellent, int expected)
    {
        var item = new RequiringItem { DropLevel = 50, IsAncient = isAncient, IsExcellent = isExcellent };

        Assert.That(GetValue(item, Agility, 100), Is.EqualTo(expected));
    }

    [Test]
    public void EachStatHasItsOwnFormula()
    {
        var item = new RequiringItem { DropLevel = 100, Level = 1 };
        var profile = new ItemRequirementProfile
        {
            Strength = new(1, 0, 10),
            Agility = new(2, 0, 10),
            Vitality = new(3, 0, 10),
            Energy = new(4, 0, 10),
            Leadership = null,
        };

        Assert.That(Stats.Select(kind => GetValue(item, kind, 7, profile)), Is.EqualTo(new[] { 71, 72, 73, 74, 7 }));
    }

    /// <summary>Without a formula the strength still counts the option, and reductions still count.</summary>
    [Test]
    public void WithoutFormulaTheStoredValueIsTheStart()
    {
        var item = new RequiringItem { DropLevel = 100, Level = 9, OptionLevel = 3, RequirementReductions = [new(Strength, 5), new(Energy, 6)] };
        var profile = Default with { Strength = null, Energy = null };

        Assert.That((GetValue(item, Strength, 40, profile), GetValue(item, Energy, 40, profile)), Is.EqualTo((40 + 12 - 5, 34)));
    }

    [Test]
    public void NothingRequiredStaysNothing()
    {
        var item = new RequiringItem { DropLevel = 100, Level = 9, OptionLevel = 3 };

        Assert.That(Stats.Select(kind => GetValue(item, kind, 0)), Is.All.Zero);
    }

    [Test]
    public void AReductionAlsoCountsWithoutARequirement()
    {
        foreach (var kind in Stats)
        {
            var item = new RequiringItem { OptionLevel = 3, RequirementReductions = [new(kind, 5)] };
            Assert.That(GetValue(item, kind, 0), Is.EqualTo(-5));
        }
    }

    [Test]
    public void OnlyTheFirstMatchingReductionCounts()
    {
        RequirementReduction[] reductions = [new(Agility, 100), new(Strength, null, 9.9f), new(Strength, 50), new(Energy, 7.9f, 3), new(Vitality, null)];
        var item = new RequiringItem { RequirementReductions = reductions };

        Assert.That(Stats.Select(kind => GetValue(item, kind, 0)), Is.EqualTo(new[] { -9, -100, 0, -7, 0 }));
    }

    [TestCase(8, 0)]
    [TestCase(9, 1)]
    [TestCase(10, 1)]
    public void ARequirementCanStartAtAnItemLevel(int level, int expected)
    {
        var item = new RequiringItem { Level = level };
        var profile = new ItemRequirementProfile { Strength = null, Agility = null, Vitality = null, Energy = null, Leadership = null };
        ItemRequirementKind[] kinds = [.. Stats, Level, Other];

        Assert.That(kinds.Select(kind => ItemRequirements.GetValue(item, new(kind, 1, 9), profile)), Is.All.EqualTo(expected));
    }

    [Test]
    public void ItemsWhichCannotBeWornKeepTheStoredValue()
    {
        var item = new RequiringItem
        {
            DropLevel = 100,
            Level = 9,
            OptionLevel = 3,
            IsWearable = false,
            IsExcellent = true,
            RequirementReductions = [.. Stats.Select(kind => new RequirementReduction(kind, 5))],
        };
        var profile = Default with { LevelPerItemLevel = 4, ExcellentLevelAdd = 20 };

        Assert.That(Stats.Append(Level).Append(Other).Select(kind => GetValue(item, kind, 40, profile)), Is.All.EqualTo(40));
    }

    [Test]
    public void OtherRequirementsKeepTheStoredValue()
    {
        var item = new RequiringItem { DropLevel = 100, Level = 9, IsExcellent = true, OptionLevel = 3, RequirementReductions = [new(Other, 5)] };

        Assert.That(GetValue(item, Other, 40, Default with { LevelPerItemLevel = 4 }), Is.EqualTo(40));
    }

    [TestCase(true, 80, 0, 20 + 240)]
    [TestCase(false, 80, 0, 20 + 141)]
    [TestCase(true, 80, 1, 20 + 141)]
    [TestCase(true, 0, 0, 20 + 141)]
    [TestCase(true, null, 0, 20 + 141)]
    public void TheRequiredLevelCanReplaceTheDropLevel(bool isUsed, int? level, int minimumItemLevel, int expected)
    {
        var item = new RequiringItem
        {
            DropLevel = 20,
            Level = 9,
            Requirements = level is { } value ? [new(Strength, 100), new(Level, value, minimumItemLevel)] : [new(Strength, 100)],
        };

        Assert.That(GetValue(item, Strength, 100, Default with { Strength = Default.Strength! with { UsesLevelRequirement = isUsed } }), Is.EqualTo(expected));
    }

    [Test]
    public void DivisionsAreCutTowardsZero()
    {
        var item = new RequiringItem { DropLevel = 1 };

        Assert.That(GetValue(item, Agility, 199, Default with { Agility = new(0, 0, 1) }), Is.EqualTo(1));
        Assert.That(GetValue(item, Agility, 199, Default with { Agility = new(0, 0, -1) }), Is.EqualTo(-1));
    }

    [Test]
    public void LargeValuesStopAtTheIntegerRange()
    {
        var item = new RequiringItem { DropLevel = int.MaxValue, Level = 15, OptionLevel = 4 };

        Assert.That(GetValue(item, Strength, int.MaxValue), Is.EqualTo(int.MaxValue));
        Assert.That(GetValue(item, Strength, int.MaxValue, Default with { Strength = new(0, int.MaxValue, -100) }), Is.EqualTo(int.MinValue));
        Assert.That(GetValue(item, Strength, int.MaxValue - 1, Default with { Strength = null }), Is.EqualTo(int.MaxValue));
    }

    /// <summary>A value of 0 or less from the formula doesn't count the option.</summary>
    [Test]
    public void TheOptionNeedsAPositiveStrength()
    {
        var item = new RequiringItem { DropLevel = 1, OptionLevel = 4 };

        Assert.That(GetValue(item, Strength, 1, Default with { Strength = new(0, 0, 1) }), Is.Zero);
        Assert.That(GetValue(item, Strength, 1, Default with { Strength = new(-3, 0, 1) }), Is.EqualTo(-3));
        Assert.That(GetValue(item, Strength, 1, Default with { Strength = new(1, 0, 1) }), Is.EqualTo(17));
    }

    [Test]
    public void RandomRequirementsMatchExactFractions()
    {
        var input = new Random(51);
        for (var round = 0; round < 20_000; round++)
        {
            var kind = Stats[input.Next(Stats.Length)];
            var (stored, reduction) = (input.Next(1, 700), input.Next(0, 30));
            var formula = new RequirementFormula(input.Next(0, 40), input.Next(0, 6), input.Next(0, 9));
            var item = new RequiringItem
            {
                DropLevel = input.Next(0, 160),
                Level = input.Next(0, 16),
                OptionLevel = input.Next(0, 5),
                IsAncient = input.Next(3) == 0,
                IsExcellent = input.Next(2) == 0,
                RequirementReductions = [new(kind, reduction)],
            };
            var profile = Default with { Strength = formula, Agility = formula, Vitality = formula, Energy = formula, Leadership = formula };

            var dropLevel = item.DropLevel + (item.Level * formula.LevelWeight) + (item.IsAncient ? 30 : item.IsExcellent ? 25 : 0);
            var expected = formula.Add + decimal.Truncate(stored * dropLevel * formula.Percent / 100m);
            expected += kind == Strength && expected > 0 ? 4 * item.OptionLevel : 0;

            Assert.That(GetValue(item, kind, stored, profile), Is.EqualTo((int)expected - reduction));
        }
    }

    private static int GetValue(RequiringItem item, ItemRequirementKind kind, int stored, ItemRequirementProfile? profile = null)
        => ItemRequirements.GetValue(item, new ItemRequirement(kind, stored), profile ?? Default);
}

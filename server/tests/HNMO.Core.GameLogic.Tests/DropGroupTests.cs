// <copyright file="DropGroupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;

/// <summary>
/// Tests which drop groups are selected, the money and the multipliers.
/// </summary>
[TestFixture]
internal class DropGroupTests
{
    private const double Never = 0.999;

    /// <summary>GL-DROP-001: a box selects at most one group, the rarest first, with one draw.</summary>
    /// <param name="lot">The answer of the draw.</param>
    /// <param name="expected">The number of the selected item, -1 for the money, or nothing.</param>
    [TestCase(0.0005, 1)]
    [TestCase(0.001, 1)]
    [TestCase(0.0025, 2)]
    [TestCase(0.25, 3)]
    [TestCase(0.6, -1)]
    [TestCase(0.9, null)]
    public void ABoxSelectsOneGroupByChance(double lot, int? expected)
    {
        var random = new ScriptedRandomSource(lot, 0);
        var groups = new[]
        {
            new BoxDropItemGroup { Chance = 0.5, ItemType = SpecialItemType.Money, MoneyAmount = 77 },
            GroupOf(3, 0.3, SpecialItemType.RandomItem),
            GroupOf(1, 0.001, SpecialItemType.Jewel),
            GroupOf(2, 0.002, SpecialItemType.Excellent),
        };

        var result = Generator(random).GenerateItemDrop(groups);

        Assert.That(result.Items.Select(item => item.Definition.Number), Is.EqualTo(expected > 0 ? new[] { expected.Value } : []));
        Assert.That(result.Money, Is.EqualTo(expected == -1 ? 77u : 0u));
        Assert.That(random.Draws, Is.EqualTo(expected > 0 ? new[] { "double", "int 0..1" } : ["double"]));
    }

    /// <summary>GL-DROP-028: the chances of a box aren't scaled, and its money is a fixed amount.</summary>
    /// <param name="lot">The answer of the draw.</param>
    /// <param name="isMoney">Whether the money group is selected.</param>
    [TestCase(0.35, true)]
    [TestCase(0.55, true)]
    [TestCase(0.65, false)]
    public void TheChancesOfABoxAreNotScaled(double lot, bool isMoney)
    {
        var random = new ScriptedRandomSource(lot, 0);
        var groups = new[]
        {
            new BoxDropItemGroup { Chance = 0.6, ItemType = SpecialItemType.Money, MoneyAmount = 500_000, DropEffect = ItemDropEffect.Swirl },
            GroupOf(1, 0.6, SpecialItemType.RandomItem),
        };

        var result = Generator(random).GenerateItemDrop(groups);

        Assert.That(result.Items, Has.Count.EqualTo(isMoney ? 0 : 1));
        Assert.That(result.Money, Is.EqualTo(isMoney ? 500_000 : 0));
        Assert.That(result.DropEffect, Is.EqualTo(isMoney ? ItemDropEffect.Swirl : null));
    }

    [Test]
    public void ABoxMoneyGroupGivesMoneyEvenWithItems()
    {
        var group = new BoxDropItemGroup { Chance = 1, ItemType = SpecialItemType.Money, MoneyAmount = 5, PossibleItems = [Item(1)] };

        var result = Generator(new ScriptedRandomSource(0.5)).GenerateItemDrop([group]);

        Assert.That((result.Items.Count, result.Money), Is.EqualTo((0, 5u)));
    }

    [Test]
    public void AnOrdinaryMoneyGroupOfABoxGivesNothing()
    {
        var random = new ScriptedRandomSource(0.5);

        var result = Generator(random).GenerateItemDrop([GroupOf(1, 1, SpecialItemType.Money)]);

        Assert.That((result.Items.Count, result.Money, result.DropEffect), Is.EqualTo((0, 0u, (ItemDropEffect?)null)));
        Assert.That(random.Draws, Has.Count.EqualTo(1));
    }

    [TestCase(SpecialItemType.RandomItem)]
    [TestCase(SpecialItemType.SocketItem)]
    [TestCase(SpecialItemType.Excellent)]
    public void OnlyAncientGroupsOfABoxNeedNoItems(SpecialItemType type)
    {
        DropItemDefinition[] items = [new(), new() { MaximumSockets = 1 }];

        Assert.That(Generator(new ScriptedRandomSource(0.5), items).GenerateItemDrop([new() { Chance = 1, ItemType = type }]).Items, Is.Empty);
    }

    [Test]
    public void ABoxGivesItsEffectWithAnItem()
    {
        var group = new BoxDropItemGroup { Chance = 1, PossibleItems = [Item(1)], DropEffect = ItemDropEffect.Fireworks };

        var result = Generator(new ScriptedRandomSource(0.5, 0, 0)).GenerateItemDrop([group]);

        Assert.That((result.Items.Count, result.DropEffect), Is.EqualTo((1, ItemDropEffect.Fireworks)));
    }

    [Test]
    public void GroupsOfABoxWithTheSameChanceKeepTheirOrder()
    {
        var groups = Enumerable.Range(1, 40).Select(number => GroupOf(number, 1d / 64)).ToArray();

        var result = Generator(new ScriptedRandomSource(19.5 / 64, 0)).GenerateItemDrop(groups);

        Assert.That(result.Items.Single().Definition.Number, Is.EqualTo(20));
    }

    [TestCase(0.3, 1)]
    [TestCase(0.55, 2)]
    [TestCase(0.999, 2)]
    public void TheChancesOfAMonsterAreScaledWhenTheyExceedOne(double lot, int expected)
    {
        var random = new ScriptedRandomSource(lot, 0);

        var result = Generator(random).GenerateItemDrops(Kill(GroupOf(1, 0.75), GroupOf(2, 0.75)));

        Assert.That(result.Items.Single().Definition.Number, Is.EqualTo(expected));
    }

    [Test]
    public void TheGroupsOfAMonsterKeepTheirOrder()
    {
        var result = Generator(new ScriptedRandomSource(0.05, 0)).GenerateItemDrops(Kill(GroupOf(1, 0.5), GroupOf(2, 0.1)));

        Assert.That(result.Items.Single().Definition.Number, Is.EqualTo(1));
    }

    /// <summary>Selects among many random groups and compares with ranges on a number line.</summary>
    [Test]
    public void EachGroupHasItsRangeOfTheDraw()
    {
        var input = new Random(20);
        for (var round = 0; round < 20_000; round++)
        {
            // Fractions of a power of two keep the comparison exact.
            var groups = Enumerable.Range(1, input.Next(1, 8)).Select(number => GroupOf(number, input.Next(0, 400) / 1024d)).ToArray();
            var lot = input.Next(1, 1024) / 1024d;
            var isBox = input.Next(2) == 0;
            var random = new ScriptedRandomSource(lot, 0);

            var result = isBox ? Generator(random).GenerateItemDrop(groups) : Generator(random).GenerateItemDrops(Kill(groups));

            var ordered = isBox ? groups.OrderBy(group => group.Chance).ToArray() : groups;
            var position = isBox ? lot : lot * Math.Max(1, groups.Sum(group => group.Chance));
            var ends = ordered.Select((_, i) => ordered.Take(i + 1).Sum(group => group.Chance)).ToArray();
            var index = Array.FindIndex(ends, end => position <= end);
            Assert.That(result.Items.SingleOrDefault()?.Definition, Is.SameAs(index < 0 ? null : ordered[index].PossibleItems[0]));
        }
    }

    [Test]
    public void EachDropOfAMonsterSelectsAgain()
    {
        var random = new ScriptedRandomSource(0.1, 0, Never, 0.4, 0);

        var result = Generator(random).GenerateItemDrops(Kill(3, GroupOf(1, 0.25), GroupOf(2, 0.25)));

        Assert.That(Numbers(result), Is.EqualTo(new[] { 1, 2 }));
        Assert.That(random.Draws, Is.EqualTo(new[] { "double", "int 0..1", "double", "double", "int 0..1" }));
    }

    [Test]
    public void GuaranteedGroupsComeFirstAndUseUpDrops()
    {
        var random = new ScriptedRandomSource(0, 0, 0.1, 0);

        var result = Generator(random).GenerateItemDrops(Kill(3, GroupOf(1, 0.5), GroupOf(2, 1), GroupOf(3, 1.5)));

        Assert.That(Numbers(result), Is.EqualTo(new[] { 2, 3, 1 }));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..1", "int 0..1", "double", "int 0..1" }));
    }

    [TestCase(0, 0)]
    [TestCase(1, 1)]
    [TestCase(2, 2)]
    public void AMonsterHasNoMoreDropsThanItsLimit(int limit, int expected)
    {
        var random = new ScriptedRandomSource(0, 0);

        var result = Generator(random).GenerateItemDrops(Kill(limit, GroupOf(1, 1), GroupOf(2, 1), GroupOf(3, 1), GroupOf(4, 0.5)));

        Assert.That(result.Items, Has.Count.EqualTo(expected));
        Assert.That(random.Draws, Has.Count.EqualTo(expected));
    }

    [Test]
    public void AnEmptyGuaranteedGroupUsesUpADrop()
    {
        var random = new ScriptedRandomSource();

        var result = Generator(random).GenerateItemDrops(Kill(new DropGroupRule { Chance = 1 }, GroupOf(1, 0.5)));

        Assert.That((result.Items.Count, result.Money, random.Draws.Count), Is.EqualTo((0, 0u, 0)));
    }

    [TestCase(SpecialItemType.None)]
    [TestCase(SpecialItemType.Jewel)]
    public void GroupsWithoutTypeNeedTheirOwnItems(SpecialItemType type)
    {
        var random = new ScriptedRandomSource();

        var result = Generator(random, Item(1)).GenerateItemDrops(Kill(new DropGroupRule { Chance = 1, ItemType = type }));

        Assert.That((result.Items.Count, result.Money, random.Draws.Count), Is.EqualTo((0, 0u, 0)));
    }

    [TestCase(false, new[] { 1, 2, 3, 4 })]
    [TestCase(true, new[] { 1 })]
    public void GroupsAreCollectedInOrder(bool isDestructible, int[] expected)
    {
        var monster = new DropMonster { Level = 50, IsDestructible = isDestructible, MaximumItemDrops = 4, DropItemGroups = [GroupOf(1, 1)] };
        var kill = new MonsterKill { Monster = monster, QuestGroups = [GroupOf(4, 1)], MapGroups = [GroupOf(3, 1)], CharacterGroups = [GroupOf(2, 1)] };

        // The other drops cost no draw, because there is no group to select.
        var random = isDestructible ? new ScriptedRandomSource(0) : new ScriptedRandomSource(0, 0, 0, 0);

        Assert.That(Numbers(Generator(random).GenerateItemDrops(kill)), Is.EqualTo(expected));
    }

    [TestCase(null, null, true)]
    [TestCase(50, 50, true)]
    [TestCase(51, null, false)]
    [TestCase(null, 49, false)]
    public void OnlyGroupsOfOthersAreFilteredByTheMonsterLevel(int? minimum, int? maximum, bool isRelevant)
    {
        var group = new DropGroupRule { Chance = 1, PossibleItems = [Item(1)], MinimumMonsterLevel = minimum, MaximumMonsterLevel = maximum };
        var other = new DropMonster { Level = 50 };

        Assert.That(IsDropped(new MonsterKill { Monster = other, CharacterGroups = [group] }), Is.EqualTo(isRelevant));
        Assert.That(IsDropped(new MonsterKill { Monster = other, MapGroups = [group] }), Is.EqualTo(isRelevant));
        Assert.That(IsDropped(new MonsterKill { Monster = other, QuestGroups = [group] }), Is.EqualTo(isRelevant));
        Assert.That(IsDropped(Kill(group)), Is.True);
    }

    [Test]
    public void AGroupCanBelongToOneMonster()
    {
        var monster = new DropMonster { Level = 50 };
        var group = new DropGroupRule { Chance = 1, PossibleItems = [Item(1)], Monster = monster };

        Assert.That(IsDropped(new MonsterKill { Monster = monster, QuestGroups = [group] }), Is.True);
        Assert.That(IsDropped(new MonsterKill { Monster = new DropMonster { Level = 50 }, QuestGroups = [group] }), Is.False);
    }

    /// <summary>The happy hour makes a common excellent group more likely, but never a guaranteed one.</summary>
    /// <param name="hasOwnItems">Whether the group has its own items.</param>
    /// <param name="hasMonster">Whether the group belongs to one monster.</param>
    /// <param name="type">The type of the group.</param>
    /// <param name="expected">Whether the bonus counts.</param>
    [TestCase(false, false, SpecialItemType.Excellent, true)]
    [TestCase(true, false, SpecialItemType.Excellent, false)]
    [TestCase(false, true, SpecialItemType.Excellent, false)]
    [TestCase(false, false, SpecialItemType.RandomItem, false)]
    public void TheHappyHourOnlyRaisesCommonExcellentGroups(bool hasOwnItems, bool hasMonster, SpecialItemType type, bool expected)
    {
        var item = new DropItemDefinition { Number = 1, DropLevel = type == SpecialItemType.Excellent ? 25 : 50 };
        var monster = new DropMonster { Level = 50 };
        var group = new DropGroupRule { Chance = 0.1, ItemType = type, PossibleItems = hasOwnItems ? [item] : [], Monster = hasMonster ? monster : null };
        var random = new ScriptedRandomSource(0.5, 0);

        var result = Generator(random, item).GenerateItemDrops(
            new MonsterKill { Monster = monster, MapGroups = [group], Rates = new DropRates { ExcellentBonus = 0.95 } });

        Assert.That(result.Items, Has.Count.EqualTo(expected ? 1 : 0));
        Assert.That(random.Draws[0], Is.EqualTo("double"));
    }

    /// <summary>The bonus of the happy hour also counts for the sum which scales the draw.</summary>
    [Test]
    public void TheHappyHourCanLiftTheSumOfTheChancesAboveOne()
    {
        var excellent = new DropGroupRule { Chance = 0.25, ItemType = SpecialItemType.Excellent };
        var kill = new MonsterKill
        {
            Monster = new DropMonster { Level = 50 },
            MapGroups = [excellent, GroupOf(2, 0.5)],
            Rates = new DropRates { ExcellentBonus = 0.75 },
        };

        var result = Generator(new ScriptedRandomSource(0.8, 0), new DropItemDefinition { Number = 1, DropLevel = 25 }).GenerateItemDrops(kill);

        Assert.That(Numbers(result), Is.EqualTo(new[] { 2 }));
    }

    /// <summary>GL-DROP-002, without the rate which is applied on pickup: 548 * 1.5 is 822.</summary>
    [Test]
    public void MoneyComesFromTheExperience()
    {
        var result = Generator(new ScriptedRandomSource()).GenerateItemDrops(MoneyKill(450, new DropRates { MapZen = 1.2 }));

        Assert.That(result.Money, Is.EqualTo(548));
    }

    /// <summary>GL-DROP-003, without the rate which is applied on pickup: 120,000 * 1.5 is 180,000.</summary>
    [Test]
    public void AMapCanHaveAMoneyTable()
    {
        var random = new ScriptedRandomSource(1500, 0.5);

        var result = Generator(random).GenerateItemDrops(MoneyKill(450, DropRates.Default, new ZenTableEntry(1000, 2000, 10_000), 80));

        Assert.That(result.Money, Is.EqualTo(120_000));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 1000..2001", "double" }));
    }

    [TestCase(80, 0, 0, 1500)]
    [TestCase(80, 2500, 0.2499, 120_000)]
    [TestCase(80, 2500, 0.25, 1500)]
    [TestCase(80, 2500, 0.26, 1500)]
    [TestCase(0, 2500, 0.1, 1500)]
    public void TheMoneyTableSometimesCountsTheMonsterLevel(int level, int chance, double roll, int expected)
    {
        var random = new ScriptedRandomSource(1500, roll);

        var result = Generator(random).GenerateItemDrops(MoneyKill(0, DropRates.Default, new ZenTableEntry(1000, 2000, chance), level));

        Assert.That(result.Money, Is.EqualTo(expected));
        Assert.That(random.Draws, Has.Count.EqualTo(chance == 0 ? 1 : 2));
    }

    [TestCase(1, 1, 1, 1, 17)]
    [TestCase(2, 3, 5, 7, 17 * 210)]
    [TestCase(0.5, 1, 1, 1, 8)]
    [TestCase(1.5, 1, 1, 1, 26)]
    [TestCase(1.00009, 1, 1, 1, 17)]
    [TestCase(0, 1, 1, 1, 1)]
    public void MoneyMultipliersAreMultiplied(double map, double bonus, double rate, double server, int expected)
    {
        var rates = new DropRates { MapZen = map, BonusZen = bonus, RateZen = rate, ServerZen = server };

        Assert.That(Generator(new ScriptedRandomSource()).GenerateItemDrops(MoneyKill(10.9, rates)).Money, Is.EqualTo(expected));
    }

    [Test]
    public void TheMoneyOfSeveralGroupsIsAdded()
    {
        var group = new DropGroupRule { Chance = 1, ItemType = SpecialItemType.Money };
        var monster = new DropMonster { MaximumItemDrops = 3, DropItemGroups = [group, group] };

        var result = Generator(new ScriptedRandomSource()).GenerateItemDrops(new MonsterKill { Monster = monster, GainedExperience = 3 });

        Assert.That(result.Money, Is.EqualTo(20));
    }

    [Test]
    public void NoMoneyStaysNoMoney()
    {
        var kill = MoneyKill(-7, new DropRates { MapZen = 5 });

        Assert.That(Generator(new ScriptedRandomSource()).GenerateItemDrops(kill).Money, Is.Zero);
    }

    [Test]
    public void AMoneyGroupWithItemsGivesAnItem()
    {
        var result = Generator(new ScriptedRandomSource(0)).GenerateItemDrops(Kill(GroupOf(1, 1, SpecialItemType.Money)));

        Assert.That((Numbers(result).Single(), result.Money), Is.EqualTo((1, 0u)));
    }

    /// <summary>A multiplier above 1 repeats non-guaranteed drops: once for each whole number and by chance for the rest.</summary>
    /// <param name="multiplier">The multiplier.</param>
    /// <param name="roll">The answer of the draw for the rest, if there is a rest.</param>
    /// <param name="expected">The number of items.</param>
    [TestCase(1.00005, null, 1)]
    [TestCase(3, null, 3)]
    [TestCase(2.25, 0.2499, 3)]
    [TestCase(2.25, 0.25, 2)]
    [TestCase(2.25, 0.26, 2)]
    [TestCase(1.5, 0.4999, 2)]
    [TestCase(1.5, 0.5, 1)]
    public void AHigherItemRateRepeatsTheDrops(double multiplier, double? roll, int expected)
    {
        double[] rest = roll is { } value ? [value] : [];
        var extraDraws = Enumerable.Repeat(new[] { 0.0, 0.0 }, expected - 1).SelectMany(x => x);
        var random = new ScriptedRandomSource([0, 0, .. rest, .. extraDraws]);

        var result = Generator(random).GenerateItemDrops(
            new MonsterKill { Monster = new DropMonster { DropItemGroups = [GroupOf(1, 0.5)] }, Rates = new DropRates { ServerItems = multiplier } });

        Assert.That(result.Items, Has.Count.EqualTo(expected));
        Assert.That(
            random.Draws,
            Is.EqualTo(new[] { "double", "int 0..1" }.Concat(rest.Select(_ => "double")).Concat(Enumerable.Repeat(new[] { "double", "int 0..1" }, expected - 1).SelectMany(x => x))));
    }

    [Test]
    public void RepeatedDropsGiveNoMoreMoney()
    {
        var random = new ScriptedRandomSource(100);

        var result = Generator(random).GenerateItemDrops(MoneyKill(0, new DropRates { MapItems = 2 }, new ZenTableEntry(1, 1000)));

        Assert.That(result.Money, Is.EqualTo(100));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 1..1001" }));
    }

    /// <summary>The table replaces the sum of all money groups. Unconfirmed: it is rolled after the drops, before the item rate.</summary>
    [Test]
    public void TheMoneyTableIsRolledOnceForAKill()
    {
        var money = new DropGroupRule { Chance = 1, ItemType = SpecialItemType.Money };
        var random = new ScriptedRandomSource(0, 0, 1500, 0.4999, 0, 0, 0, 0, 0, 0);
        var kill = new MonsterKill
        {
            Monster = new DropMonster { MaximumItemDrops = 3, DropItemGroups = [money, money, GroupOf(1, 0.5)] },
            Rates = new DropRates { MapItems = 1.5 },
            ZenTable = new ZenTableEntry(1000, 2000),
        };

        var result = Generator(random).GenerateItemDrops(kill);

        Assert.That(result.Money, Is.EqualTo(1500));
        Assert.That(random.Draws, Is.EqualTo(new[] { "double", "int 0..1", "int 1000..2001", "double", "double", "int 0..1", "double", "int 0..1", "double", "int 0..1" }));
    }

    [Test]
    public void WithoutMoneyTheTableIsNotRolled()
    {
        var random = new ScriptedRandomSource();
        var kill = new MonsterKill { Monster = new DropMonster { Level = 50 }, ZenTable = new ZenTableEntry(1000, 2000) };

        Assert.That(Generator(random).GenerateItemDrops(kill).Money, Is.Zero);
        Assert.That(random.Draws, Is.Empty);
    }

    /// <summary>An excellent box counts as a monster of level 0, so only a small difference of levels lets it find an item.</summary>
    /// <param name="delta">The difference between the levels of the monster and of an excellent item.</param>
    /// <param name="expected">The number of items.</param>
    [TestCase(25, 0)]
    [TestCase(1, 0)]
    [TestCase(0, 1)]
    [TestCase(-5, 1)]
    public void AnExcellentBoxWithoutOwnItemsHasTheLevelZero(int delta, int expected)
    {
        var configuration = new DropConfiguration { ExcellentItemDropLevelDelta = delta, Items = [new DropItemDefinition { Number = 1, DropLevel = 0 }] };
        var generator = new DefaultDropGenerator(configuration, new ScriptedRandomSource(0, 0));

        var result = generator.GenerateItemDrop([new DropGroupRule { Chance = 1, ItemType = SpecialItemType.Excellent }]);

        Assert.That(result.Items, Has.Count.EqualTo(expected));
    }

    [Test]
    public void ALowerItemRateDropsSomeItemsOnly()
    {
        var random = new ScriptedRandomSource(0.1, 0, 0.4, 0, 0.6, 0, 0.25, 0.24, 0.9);
        var monster = new DropMonster { MaximumItemDrops = 3, DropItemGroups = [GroupOf(1, 0.25), GroupOf(2, 0.25), GroupOf(3, 0.25)] };

        var result = Generator(random).GenerateItemDrops(
            new MonsterKill { Monster = monster, Rates = new DropRates { MapItems = 0.5, ServerItems = 0.5 } });

        Assert.That(Numbers(result), Is.EqualTo(new[] { 2 }));
        Assert.That(random.Draws.Skip(6), Is.EqualTo(new[] { "double", "double", "double" }));
    }

    [Test]
    public void AnItemRateOfZeroDropsNoNonGuaranteedItems()
    {
        var random = new ScriptedRandomSource(0.1, 0, 0);

        var result = Generator(random).GenerateItemDrops(
            new MonsterKill { Monster = new DropMonster { DropItemGroups = [GroupOf(1, 0.5)] }, Rates = new DropRates { MapItems = 0 } });

        Assert.That((result.Items.Count, random.Draws.Count), Is.EqualTo((0, 2)));
    }

    [TestCase(3, 2, 6)]
    [TestCase(2, 3, 6)]
    public void OnlyTheHigherItemRateOfTwoEventsCounts(double bonus, double happyHour, int expected)
    {
        var rates = new DropRates { MapItems = 2, BonusItems = bonus, HappyHourItems = happyHour };

        var result = Generator(new ScriptedRandomSource(new double[expected * 2])).GenerateItemDrops(
            new MonsterKill { Monster = new DropMonster { DropItemGroups = [GroupOf(1, 0.5)] }, Rates = rates });

        Assert.That(result.Items, Has.Count.EqualTo(expected));
    }

    [Test]
    public void TheStaticSourceIsUsedWhenNoneIsGiven()
    {
        var generator = new DefaultDropGenerator(new DropConfiguration());

        Assert.That(generator.GenerateItemDrop([GroupOf(1, 1)]).Items, Has.Count.EqualTo(1));
        Assert.That(generator.GenerateItemDrop([]).Items, Is.Empty);
    }

    private static DefaultDropGenerator Generator(IRandomizer random, params DropItemDefinition[] items)
        => new(new DropConfiguration { Items = items }, random);

    private static DropItemDefinition Item(int number) => new() { Number = number };

    private static DropGroupRule GroupOf(int number, double chance, SpecialItemType type = SpecialItemType.None)
        => new() { Chance = chance, ItemType = type, PossibleItems = [Item(number)] };

    private static MonsterKill Kill(params DropGroupRule[] groups) => Kill(1, groups);

    private static MonsterKill Kill(int limit, params DropGroupRule[] groups)
        => new() { Monster = new DropMonster { Level = 50, MaximumItemDrops = limit, DropItemGroups = groups } };

    private static MonsterKill MoneyKill(double experience, DropRates rates, ZenTableEntry? table = null, int level = 50)
    {
        var group = new DropGroupRule { Chance = 1, ItemType = SpecialItemType.Money };
        return new() { Monster = new DropMonster { Level = level }, GainedExperience = experience, MapGroups = [group], Rates = rates, ZenTable = table };
    }

    private static bool IsDropped(MonsterKill kill) => Generator(new ScriptedRandomSource(0, 0)).GenerateItemDrops(kill).Items.Count == 1;

    private static int[] Numbers(DropResult result) => result.Items.Select(item => item.Definition.Number).ToArray();
}

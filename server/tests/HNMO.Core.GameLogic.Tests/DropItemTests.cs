// <copyright file="DropItemTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Tests which items drop and what they are like.
/// </summary>
[TestFixture]
internal class DropItemTests
{
    private static readonly DropOption Luck = new(ItemOptionKind.Luck);
    private static readonly DropOption Option = new(ItemOptionKind.Option, 2, 3, 4);
    private static readonly DropOption[] Excellent = [.. Enumerable.Range(0, 3).Select(_ => new DropOption(ItemOptionKind.Excellent))];
    private static readonly DropOptionPool LuckPool = new([Luck], 0.25f);
    private static readonly DropOptionPool OptionPool = new([Option], 0.25f);
    private static readonly DropOptionPool ExcellentPool = new(Excellent, 0.2f, 3);
    private static readonly ItemSetMembership Ancient = new(true, new DropOption(ItemOptionKind.AncientBonus, 5, 10));

    private static readonly DropItemDefinition Kris = new()
    {
        DropLevel = 6,
        MaximumItemLevel = 15,
        Durability = 20,
        CanHaveSkill = true,
        OptionPools = [LuckPool, OptionPool, ExcellentPool],
        Sets = [Ancient],
    };

    private static readonly DropItemDefinition Flameberge = new()
    {
        DropLevel = 90,
        MaximumItemLevel = 15,
        Durability = 80,
        MaximumSockets = 5,
        CanHaveSkill = true,
        OptionPools = [LuckPool, OptionPool],
    };

    /// <summary>
    /// GL-DROP-023. The vector leaves out the draws of the two option levels, as if they came from another
    /// source; here they come from the same one, right after the draw of the option.
    /// </summary>
    [Test]
    public void OrdinaryItemsHaveAFixedOrderOfDraws()
    {
        var random = new ScriptedRandomSource(0, 0.1, 0, 0, 0.2, 0, 1, 10);

        var item = Generate(random, SpecialItemType.RandomItem, 15, Kris)!;

        Assert.That((item.Level, item.Durability, item.HasSkill, item.SocketCount), Is.EqualTo((3, 23, true, 0)));
        Assert.That(item.Options, Is.EqualTo(new GeneratedOption[] { new(Luck, 0), new(Option, 3) }));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..1", "double", "int 0..1", "int 0..1", "double", "int 0..1", "int 0..3", "int 0..100" }));
    }

    /// <summary>GL-DROP-024: the ordinary draws come first, then the excellent options.</summary>
    [Test]
    public void ExcellentItemsHaveAFixedOrderOfDraws()
    {
        var random = new ScriptedRandomSource(0, 0.3, 0.3, 90, 1, 0.15, 0, 0.5);

        var item = Generate(random, SpecialItemType.Excellent, 35, Kris)!;

        Assert.That((item.Level, item.Durability, item.HasSkill, item.IsExcellent), Is.EqualTo((0, 35, true, true)));
        Assert.That(item.Options.Select(link => Array.FindIndex(Excellent, option => ReferenceEquals(option, link.Option))), Is.EqualTo(new[] { 1, 0 }));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..1", "double", "double", "int 0..100", "int 0..3", "double", "int 0..2", "double" }));
    }

    /// <summary>GL-DROP-025. The vector leaves out the draw of the bonus level, like the ones of GL-DROP-023.</summary>
    /// <param name="roll">The answer of the draw of the bonus level.</param>
    /// <param name="bonus">The expected level.</param>
    [TestCase(0, 5)]
    [TestCase(1, 10)]
    public void AncientItemsHaveAFixedOrderOfDraws(int roll, int bonus)
    {
        var random = new ScriptedRandomSource(0, 0.3, 0.3, 0, 0, roll);

        var item = Generate(random, SpecialItemType.Ancient, 15, Kris)!;

        Assert.That((item.Level, item.Durability, item.HasSkill, item.IsAncient), Is.EqualTo((0, 40, true, true)));
        Assert.That(item.AncientSet, Is.SameAs(Ancient));
        Assert.That(item.Options, Is.EqualTo(new GeneratedOption[] { new(Ancient.BonusOption!, bonus) }));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..1", "double", "double", "int 0..100", "int 0..1", "int 0..2" }));
    }

    /// <summary>GL-DROP-026.</summary>
    [Test]
    public void SocketItemsHaveAFixedOrderOfDraws()
    {
        var random = new ScriptedRandomSource(0, 0.3, 0.3, 3, 60);

        var item = Generate(random, SpecialItemType.SocketItem, 96, Flameberge)!;

        Assert.That((item.Level, item.Durability, item.HasSkill, item.SocketCount, item.Options.Count), Is.EqualTo((2, 82, false, 3, 0)));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..1", "double", "double", "int 1..6", "int 0..100" }));
    }

    /// <summary>GL-DROP-006: levels come in the order of the option table, and level 1 at the end.</summary>
    [Test]
    public void OptionLevelsFollowTheOptionTable()
    {
        var random = new ScriptedRandomSource(0, 0.2, 0, 0, 0.1, 0, 1, 50);

        var item = Generate(random, SpecialItemType.RandomItem, 6, Kris)!;

        Assert.That(item.Options, Is.EqualTo(new GeneratedOption[] { new(Luck, 0), new(Option, 3) }));
        Assert.That(item.HasSkill, Is.True);
    }

    [TestCase(new[] { 2, 3, 4 }, 3, new[] { 2, 3, 1 })]
    [TestCase(new[] { 1, 2, 3, 4 }, 3, new[] { 1, 2, 3 })]
    [TestCase(new[] { 3, 1, 2 }, 3, new[] { 3, 1, 2 })]
    [TestCase(new[] { 2, 2, 3 }, 3, new[] { 2, 3, 1 })]
    [TestCase(new[] { 1, 2, 3, 4 }, 4, new[] { 1, 2, 3, 4 })]
    [TestCase(new[] { 1, 2, 3, 4 }, 1, new[] { 1 })]
    [TestCase(new[] { 1, 2, 3, 4 }, 0, new[] { 1, 2, 3 })]
    [TestCase(new[] { 1, 2, 3, 4, 5 }, 5, new[] { 1, 2, 3 })]
    [TestCase(new[] { 7 }, 3, new[] { 1 })]
    [TestCase(new int[0], 3, new[] { 0 })]
    public void EachPossibleOptionLevelCanBeDrawn(int[] table, int limit, int[] expected)
    {
        var definition = new DropItemDefinition { OptionPools = [new([new DropOption(ItemOptionKind.Option, table)], 1)] };
        for (var roll = 0; roll < expected.Length; roll++)
        {
            var random = new ScriptedRandomSource(0, 0.5, 0, roll);
            var configuration = new DropConfiguration { Items = [definition], MaximumItemOptionLevelDrop = limit };

            var item = Generate(random, configuration, new DropItemGroup { Chance = 1, ItemType = SpecialItemType.RandomItem }, 0)!;

            Assert.That(item.Options.Single().Level, Is.EqualTo(expected[roll]));
            Assert.That(random.Draws[^1], Is.EqualTo($"int 0..{expected.Length}"));
        }
    }

    [TestCase(50, true)]
    [TestCase(51, false)]
    public void TheSkillRollIncludesFifty(int roll, bool expected)
    {
        var random = new ScriptedRandomSource(0, roll);

        Assert.That(Generate(random, SpecialItemType.RandomItem, 0, new DropItemDefinition { CanHaveSkill = true })!.HasSkill, Is.EqualTo(expected));
    }

    [Test]
    public void APoolCanGiveSeveralDifferentOptions()
    {
        var options = Enumerable.Range(0, 3).Select(_ => new DropOption(ItemOptionKind.Wing)).ToArray();
        var definition = new DropItemDefinition { OptionPools = [new(options, 0.5f, 4), new([Luck], 1, 1, false)] };
        var random = new ScriptedRandomSource(0, 0.4, 2, 0, 0.6, 0.4, 0, 0, 0.5, 0, 0);

        var item = Generate(random, SpecialItemType.RandomItem, 0, definition)!;

        Assert.That(item.Options.Select(link => Array.FindIndex(options, option => ReferenceEquals(option, link.Option))), Is.EqualTo(new[] { 2, 0, 1 }));
        Assert.That(
            random.Draws,
            Is.EqualTo(new[] { "int 0..1", "double", "int 0..3", "int 0..1", "double", "double", "int 0..2", "int 0..1", "double", "int 0..1", "int 0..1" }));
    }

    /// <summary>GL-DROP-004, with the lower end of the range as the vector has it.</summary>
    [Test]
    public void OrdinaryItemsFitTheMonsterLevel()
    {
        Assert.That(FindEligibleDropLevels(SpecialItemType.RandomItem, 62, 48, 49, 50, 55, 62, 63, 65), Is.EqualTo(new[] { 50, 55, 62 }));

        var item = Generate(new ScriptedRandomSource(0), SpecialItemType.RandomItem, 62, new DropItemDefinition { DropLevel = 50, MaximumItemLevel = 15 });
        Assert.That(item!.Level, Is.EqualTo(4));
    }

    /// <summary>GL-DROP-005, with the lower end of the range as the vector has it.</summary>
    [Test]
    public void ExcellentItemsFitALowerMonsterLevel()
    {
        Assert.That(FindEligibleDropLevels(SpecialItemType.Excellent, 85, [.. Enumerable.Range(0, 100)]), Is.EqualTo(Enumerable.Range(48, 13)));
        Assert.That(Generate(new ScriptedRandomSource(0), SpecialItemType.Excellent, 85, new DropItemDefinition { DropLevel = 48, MaximumItemLevel = 15 })!.Level, Is.Zero);
    }

    [TestCase(8, 2)]
    [TestCase(12, 3)]
    [TestCase(18, 3)]
    public void TheItemLevelHasALimit(int monsterLevel, int expected)
    {
        var item = Generate(new ScriptedRandomSource(0), SpecialItemType.RandomItem, monsterLevel, new DropItemDefinition { DropLevel = monsterLevel == 18 ? 6 : 0, MaximumItemLevel = 3 });

        Assert.That(item!.Level, Is.EqualTo(expected));
    }

    [TestCase(SpecialItemType.RandomItem, 0)]
    [TestCase(SpecialItemType.Excellent, 25)]
    [TestCase(SpecialItemType.SocketItem, 0)]
    public void GeneralListsLeaveOutOtherItems(SpecialItemType type, int delta)
    {
        var sockets = type == SpecialItemType.SocketItem ? 1 : 0;
        DropItemDefinition[] others =
        [
            new() { DropLevel = 10, MaximumSockets = sockets, IsActive = false },
            new() { DropLevel = 10, MaximumSockets = sockets, DropsFromMonsters = false },
            new() { DropLevel = 10, MaximumSockets = sockets, MaximumDropLevel = 11 },
            new() { DropLevel = 10, MaximumSockets = 1 - sockets },
        ];
        var expected = new DropItemDefinition { DropLevel = 10, MaximumSockets = sockets, MaximumDropLevel = 12 };

        Assert.That(Generate(new ScriptedRandomSource(0, 1), type, 12 + delta, [.. others, expected])!.Definition, Is.SameAs(expected));

        var random = new ScriptedRandomSource();
        Assert.That(Generate(random, type, 12 + delta, others), Is.Null);
        Assert.That(random.Draws, Is.Empty);
    }

    [Test]
    public void AncientItemsNeedAnAncientSet()
    {
        var set = new ItemSetMembership(false);
        var other = new ItemSetMembership(true);
        var expected = new DropItemDefinition { DropLevel = 200, Sets = [set, Ancient, other] };
        var random = new ScriptedRandomSource(0, 1);

        var item = Generate(random, SpecialItemType.Ancient, 1, new() { Sets = [set] }, new(), new() { Sets = [Ancient], IsActive = false }, new() { Sets = [Ancient], DropsFromMonsters = false }, expected)!;

        Assert.That(item.Definition, Is.SameAs(expected));
        Assert.That(item.AncientSet, Is.SameAs(other));
        Assert.That(item.Options, Is.Empty);
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..1", "int 0..2" }));
    }

    /// <summary>GL-DROP-027: the level of a group is limited and doesn't raise the durability.</summary>
    /// <param name="minimum">The lowest level of the group.</param>
    /// <param name="maximum">The highest level of the group.</param>
    /// <param name="roll">The answer of the level draw.</param>
    /// <param name="expected">The expected level.</param>
    [TestCase(13, 13, 13, 11)]
    [TestCase(2, 9, 9, 9)]
    [TestCase(2, 9, 2, 2)]
    public void ABoxGroupDrawsALevel(int minimum, int maximum, int roll, int expected)
    {
        var definition = new DropItemDefinition { Durability = 40, MaximumItemLevel = 11 };
        var group = new BoxDropItemGroup { Chance = 1, ItemType = SpecialItemType.RandomItem, PossibleItems = [definition], MinimumLevel = minimum, MaximumLevel = maximum };
        var random = new ScriptedRandomSource(0, roll);
        var boxRandom = new ScriptedRandomSource(0, 0, roll);

        var item = Generate(random, new DropConfiguration(), group, 100)!;
        var boxItem = new DefaultDropGenerator(new DropConfiguration(), boxRandom).GenerateItemDrop([group]).Items.Single();

        Assert.That((item.Level, item.Durability), Is.EqualTo((expected, 40)));
        Assert.That((boxItem.Level, boxItem.Durability), Is.EqualTo((expected, 40)));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..1", $"int {minimum}..{maximum + 1}" }));
        Assert.That(boxRandom.Draws, Is.EqualTo(random.Draws.Prepend("double")));
    }

    [Test]
    public void TheLevelOfABoxGroupIsDrawnLast()
    {
        var group = new BoxDropItemGroup { Chance = 1, ItemType = SpecialItemType.Excellent, PossibleItems = [Kris], MinimumLevel = 5, MaximumLevel = 7, MaximumExcellentOptions = 1 };
        var random = new ScriptedRandomSource(0, 0.3, 0.3, 90, 1, 6);

        var item = Generate(random, new DropConfiguration(), group, 6)!;

        Assert.That((item.Level, item.Durability), Is.EqualTo((6, 35)));
        Assert.That(random.Draws[^1], Is.EqualTo("int 5..8"));
    }

    [TestCase(null, 0)]
    [TestCase(7, 7)]
    [TestCase(12, 11)]
    public void AGroupCanSetTheLevelOfItsOwnItems(int? level, int expected)
    {
        var definition = new DropItemDefinition { Durability = 40, MaximumItemLevel = 11 };
        var random = new ScriptedRandomSource(0);

        var item = Generate(random, new DropConfiguration(), new DropItemGroup { Chance = 1, PossibleItems = [definition], ItemLevel = level }, 100)!;

        Assert.That((item.Level, item.Durability, random.Draws.Count), Is.EqualTo((expected, 40, 1)));
    }

    [Test]
    public void AGroupDoesNotSetTheLevelOfGeneralItems()
    {
        var definition = new DropItemDefinition { DropLevel = 50, Durability = 40, MaximumItemLevel = 11 };
        var group = new DropItemGroup { Chance = 1, ItemType = SpecialItemType.RandomItem, ItemLevel = 9 };

        var item = Generate(new ScriptedRandomSource(0), new DropConfiguration { Items = [definition] }, group, 53)!;

        Assert.That((item.Level, item.Durability), Is.EqualTo((1, 41)));
    }

    /// <summary>The level range of an item counts for the lists of maps, characters and quests, but not for the monster's own.</summary>
    [Test]
    public void AMonsterAlwaysDropsItsOwnItems()
    {
        DropItemDefinition[] items = [new() { DropLevel = 51 }, new() { MaximumDropLevel = 49 }, new() { IsActive = false }, new() { DropLevel = 1, MaximumDropLevel = 50 }];
        var group = new DropItemGroup { Chance = 1, ItemType = SpecialItemType.Excellent, PossibleItems = items };
        var own = new ScriptedRandomSource(0);
        var others = new ScriptedRandomSource(0);

        Generate(own, new DropConfiguration(), group, 50);
        var item = new DefaultDropGenerator(new DropConfiguration(), others)
            .GenerateItemDrops(new MonsterKill { Monster = new DropMonster { Level = 50 }, MapGroups = [group] }).Items.Single();

        Assert.That(own.Draws, Is.EqualTo(new[] { "int 0..3" }));
        Assert.That(others.Draws, Is.EqualTo(new[] { "int 0..1" }));
        Assert.That(item.Definition, Is.SameAs(items[3]));
    }

    [Test]
    public void AGroupCountsAsTheMonstersOwnWhereverItComesFrom()
    {
        var group = new DropItemGroup { Chance = 1, PossibleItems = [new() { DropLevel = 99 }] };
        var monster = new DropMonster { Level = 50, MaximumItemDrops = 2, DropItemGroups = [group] };

        var result = new DefaultDropGenerator(new DropConfiguration(), new ScriptedRandomSource(0, 0))
            .GenerateItemDrops(new MonsterKill { Monster = monster, MapGroups = [group] });

        Assert.That(result.Items, Has.Count.EqualTo(2));
    }

    [TestCase(1, null, 1, 0)]
    [TestCase(0, null, 0, 0)]
    [TestCase(-1, null, 0, 0)]
    [TestCase(9, 1f, 3, 2)]
    [TestCase(2, 0f, 1, 0)]
    [TestCase(null, 0.4f, 3, 2)]
    [TestCase(null, null, 1, 2)]
    public void AGroupCanChangeTheExcellentOptions(int? maximum, float? chance, int expected, int rolls)
    {
        var definition = new DropItemDefinition { Durability = 10, OptionPools = [ExcellentPool] };
        var group = new DropItemGroup
        {
            Chance = 1,
            ItemType = SpecialItemType.Excellent,
            PossibleItems = [definition],
            MaximumExcellentOptions = maximum,
            ExcellentOptionChance = chance,
        };
        double[] rolled = expected == 3 ? [0, 0, 0.3, 0, 0.3, 0] : [0, 0, 0.3, 0.3];
        var random = new ScriptedRandomSource(rolled);

        var item = Generate(random, new DropConfiguration(), group, 100)!;

        Assert.That(item.Options, Has.Count.EqualTo(expected));
        Assert.That(item.Durability, Is.EqualTo(expected == 0 ? 10 : 25));
        Assert.That(random.Draws.Count(draw => draw == "double"), Is.EqualTo(rolls));
    }

    [TestCase(SpecialItemType.Excellent, false)]
    [TestCase(SpecialItemType.Ancient, true)]
    [TestCase(SpecialItemType.None, true)]
    [TestCase(SpecialItemType.RandomItem, true)]
    [TestCase(SpecialItemType.SocketItem, true)]
    public void OnlyExcellentItemsGetNoSockets(SpecialItemType type, bool hasSockets)
    {
        var definition = new DropItemDefinition { MaximumSockets = 5 };
        var random = new ScriptedRandomSource(0, 3);

        var item = Generate(random, new DropConfiguration(), new DropItemGroup { Chance = 1, ItemType = type, PossibleItems = [definition] }, 1)!;

        Assert.That(item.SocketCount, Is.EqualTo(hasSockets ? 3 : 0));
        Assert.That(random.Draws, Is.EqualTo(hasSockets ? new[] { "int 0..1", "int 1..6" } : ["int 0..1"]));
    }

    /// <summary>Classic has no sockets, ancient items, guardian options, Muuns and pentagrams. The other realms have the same rules.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="hasAll">Whether the realm has them.</param>
    [TestCase(RealmKind.SeasonSix, true)]
    [TestCase(RealmKind.SeasonNine, true)]
    [TestCase(RealmKind.Arena, true)]
    [TestCase(RealmKind.Classic, false)]
    public void ClassicLeavesOutSomeItems(RealmKind realm, bool hasAll)
    {
        var configuration = new DropConfiguration { Realm = realm, Items = [Kris, Flameberge] };
        var guardian = new DropItemDefinition { MaximumSockets = 3, OptionPools = [new([new DropOption(ItemOptionKind.Guardian)], 1), new([Luck], 1)] };

        var ancient = GenerateOfType(SpecialItemType.Ancient, 15, 0, 0.9, 0.9, 0, 0, 0);
        var socket = GenerateOfType(SpecialItemType.SocketItem, 96, 0, 0.9, 0.9, 3, 0);
        var excellent = GenerateOfType(SpecialItemType.Excellent, 35, 0, 0.9, 0.9, 0, 0, 0.9, 0.9);
        var ordinary = GenerateOfType(SpecialItemType.RandomItem, 15, 0, 0.9, 0.9, 0);
        var random = hasAll ? new ScriptedRandomSource(0, 0, 0, 0, 0, 0, 0, 2) : new ScriptedRandomSource(0, 0, 0, 0);
        var listed = Generate(random, configuration, new DropItemGroup { Chance = 1, PossibleItems = [guardian] }, 1)!;
        var muun = Generate(new ScriptedRandomSource(0), configuration, new DropItemGroup { Chance = 1, PossibleItems = [new() { IsMuunOrPentagram = true }] }, 1);

        Assert.That(ancient?.IsAncient ?? false, Is.EqualTo(hasAll));
        Assert.That(socket?.SocketCount ?? 0, Is.EqualTo(hasAll ? 3 : 0));
        Assert.That(excellent!.IsExcellent, Is.True);
        Assert.That(ordinary, Is.Not.Null);
        Assert.That(listed.Options.Select(link => link.Option.Kind), Is.EqualTo(hasAll ? new[] { ItemOptionKind.Guardian, ItemOptionKind.Luck } : [ItemOptionKind.Luck]));
        Assert.That(listed.SocketCount, Is.EqualTo(hasAll ? 2 : 0));
        Assert.That(muun is not null, Is.EqualTo(hasAll));

        GeneratedItem? GenerateOfType(SpecialItemType type, int level, params double[] script)
            => Generate(new ScriptedRandomSource(script), configuration, new DropItemGroup { Chance = 1, ItemType = type }, level);
    }

    /// <summary>A box follows the same rules of the realm as a monster.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="hasAll">Whether the realm has them.</param>
    [TestCase(RealmKind.SeasonSix, true)]
    [TestCase(RealmKind.SeasonNine, true)]
    [TestCase(RealmKind.Arena, true)]
    [TestCase(RealmKind.Classic, false)]
    public void ClassicAlsoLeavesThemOutOfBoxes(RealmKind realm, bool hasAll)
    {
        var plain = new DropItemDefinition();
        var configuration = new DropConfiguration { Realm = realm, Items = [new() { Sets = [Ancient] }] };

        Assert.That(IsInBox(new DropItemGroup { Chance = 1, ItemType = SpecialItemType.Ancient }), Is.EqualTo(hasAll));
        Assert.That(IsInBox(new DropItemGroup { Chance = 1, ItemType = SpecialItemType.Ancient, PossibleItems = [plain] }), Is.EqualTo(hasAll));
        Assert.That(IsInBox(new DropItemGroup { Chance = 1, ItemType = SpecialItemType.SocketItem, PossibleItems = [plain] }), Is.EqualTo(hasAll));
        Assert.That(IsInBox(new DropItemGroup { Chance = 1, PossibleItems = [new() { IsMuunOrPentagram = true }] }), Is.EqualTo(hasAll));
        Assert.That(IsInBox(new DropItemGroup { Chance = 1, ItemType = SpecialItemType.Excellent, PossibleItems = [plain] }), Is.True);

        bool IsInBox(DropItemGroup group)
            => new DefaultDropGenerator(configuration, new ScriptedRandomSource(0.5, 0, 0, 0)).GenerateItemDrop([group]).Items.Count == 1;
    }

    [TestCase(SpecialItemType.Excellent, true)]
    [TestCase(SpecialItemType.Ancient, true)]
    [TestCase(SpecialItemType.RandomItem, false)]
    public void ExcellentAndAncientItemsOfAnOwnListAlwaysHaveTheSkill(SpecialItemType type, bool expected)
    {
        var definition = new DropItemDefinition { CanHaveSkill = true };
        var random = new ScriptedRandomSource(0, 90);

        var item = Generate(random, new DropConfiguration(), new DropItemGroup { Chance = 1, ItemType = type, PossibleItems = [definition] }, 1)!;

        Assert.That(item.HasSkill, Is.EqualTo(expected));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..1", "int 0..100" }));
    }

    [Test]
    public void AnAncientBoxGroupWithoutItemsDrawsALevel()
    {
        var definition = new DropItemDefinition { Durability = 40, MaximumItemLevel = 11, Sets = [Ancient] };
        var group = new BoxDropItemGroup { Chance = 1, ItemType = SpecialItemType.Ancient, MinimumLevel = 5, MaximumLevel = 7 };
        var random = new ScriptedRandomSource(0.5, 0, 0, 1, 6);

        var item = new DefaultDropGenerator(new DropConfiguration { Items = [definition] }, random).GenerateItemDrop([group]).Items.Single();

        Assert.That((item.Level, item.Durability, item.IsAncient), Is.EqualTo((6, 60, true)));
        Assert.That(random.Draws, Is.EqualTo(new[] { "double", "int 0..1", "int 0..1", "int 0..2", "int 5..8" }));
    }

    [TestCase(SpecialItemType.RandomItem, 53, 1, 41)]
    [TestCase(SpecialItemType.Excellent, 78, 0, 40)]
    public void ABoxGroupOfAMonsterNeedsItsOwnItemsToSetTheLevel(SpecialItemType type, int monsterLevel, int expected, int durability)
    {
        var definition = new DropItemDefinition { DropLevel = 50, Durability = 40, MaximumItemLevel = 11 };
        var group = new BoxDropItemGroup { Chance = 1, ItemType = type, ItemLevel = 9, MinimumLevel = 9, MaximumLevel = 9 };
        var random = new ScriptedRandomSource(0, 9);

        var item = Generate(random, new DropConfiguration { Items = [definition] }, group, monsterLevel)!;

        Assert.That((item.Level, item.Durability), Is.EqualTo((expected, durability)));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..1" }));
    }

    [Test]
    public void AnItemWithoutAncientSetIsNotAncient()
    {
        var definition = new DropItemDefinition { Durability = 40, Sets = [new ItemSetMembership(false)] };
        var random = new ScriptedRandomSource(0);

        var item = Generate(random, new DropConfiguration(), new DropItemGroup { Chance = 1, ItemType = SpecialItemType.Ancient, PossibleItems = [definition] }, 1)!;

        Assert.That((item.IsAncient, item.Durability, item.Options.Count), Is.EqualTo((false, 40, 0)));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..1" }));
    }

    /// <summary>Unconfirmed: the chance is still drawn when no option is left.</summary>
    [Test]
    public void AUsedUpPoolStillDrawsTheChance()
    {
        var definition = new DropItemDefinition { OptionPools = [new([Luck], 1, 3)] };
        var random = new ScriptedRandomSource(0, 0.5, 0, 0, 0.5, 0.5);

        var item = Generate(random, SpecialItemType.RandomItem, 0, definition)!;

        Assert.That(item.Options, Has.Count.EqualTo(1));
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 0..1", "double", "int 0..1", "int 0..1", "double", "double" }));
    }

    [TestCase(0, 50, 62)]
    [TestCase(10, 60, 72)]
    [TestCase(40, 90, 102)]
    public void TheLevelDeltaOfExcellentItemsCanBeSet(int delta, int lowest, int highest)
    {
        var configuration = new DropConfiguration { Items = [new() { DropLevel = 50 }], ExcellentItemDropLevelDelta = delta };
        var group = new DropItemGroup { Chance = 1, ItemType = SpecialItemType.Excellent };

        var levels = Enumerable.Range(0, 150).Where(level => Generate(new ScriptedRandomSource(0), configuration, group, level) is not null);

        Assert.That(levels, Is.EqualTo(Enumerable.Range(lowest, highest - lowest + 1)));
    }

    /// <summary>Generates many items from random definitions and checks each one against the rules.</summary>
    [Test]
    public void EveryGeneratedItemFollowsTheRules()
    {
        SpecialItemType[] types = [SpecialItemType.RandomItem, SpecialItemType.SocketItem, SpecialItemType.Excellent, SpecialItemType.Ancient];
        int[] raise = [0, 1, 2, 3, 4, 6, 8, 10, 12, 14, 17, 21, 26, 32, 39, 47];
        var input = new Random(21);
        var generated = 0;
        for (var round = 0; round < 20_000; round++)
        {
            var items = Enumerable.Range(0, 12).Select(_ => RandomDefinition(input)).ToArray();
            var type = types[input.Next(types.Length)];
            var level = input.Next(0, 80);
            var random = new SeededRandomSource(round);

            var item = Generate(random, new DropConfiguration { Items = items }, new DropItemGroup { Chance = 1, ItemType = type }, level);

            var candidates = items.Where(definition => IsCandidate(definition, type, level)).ToArray();
            if (item is null)
            {
                Assert.That((candidates.Length, random.Draws.Count), Is.EqualTo((0, 0)));
                continue;
            }

            generated++;
            var isGeneral = type is SpecialItemType.RandomItem or SpecialItemType.SocketItem;
            var definition = item.Definition;
            Assert.That(random.Draws[0].Range, Is.EqualTo($"int 0..{candidates.Length}"));
            Assert.That(definition, Is.SameAs(candidates[(int)random.Draws[0].Value]));
            Assert.That(item.Level, Is.EqualTo(isGeneral ? Math.Min((level - definition.DropLevel) / 3, definition.MaximumItemLevel) : 0));
            Assert.That(item.IsExcellent, Is.EqualTo(type == SpecialItemType.Excellent));
            Assert.That(item.IsAncient, Is.EqualTo(type == SpecialItemType.Ancient));
            Assert.That(
                item.Durability,
                Is.EqualTo(Math.Min(255, definition.Durability + raise[item.Level] + (item.IsAncient ? 20 : item.IsExcellent ? 15 : 0))));
            Assert.That(item.SocketCount, definition.MaximumSockets == 0 ? Is.Zero : Is.InRange(1, definition.MaximumSockets));
            Assert.That(item.Options.Select(link => link.Option), Is.Unique);
            Assert.That(random.Draws.Count(draw => draw.Range == "int 0..100"), Is.EqualTo(definition.CanHaveSkill ? 1 : 0));
            var skillRoll = random.Draws.Find(draw => draw.Range == "int 0..100").Value;
            Assert.That(item.HasSkill, Is.EqualTo(definition.CanHaveSkill && (!isGeneral || skillRoll <= 50)));
        }

        Assert.That(generated, Is.GreaterThan(10_000));
    }

    private static bool IsCandidate(DropItemDefinition definition, SpecialItemType type, int monsterLevel)
    {
        if (type == SpecialItemType.Ancient)
        {
            return definition.Sets.Count > 0;
        }

        var level = type == SpecialItemType.Excellent ? monsterLevel - 25 : monsterLevel;
        return level - definition.DropLevel is >= 0 and <= 12
            && (definition.MaximumDropLevel ?? 1000) >= level
            && (definition.MaximumSockets > 0) == (type == SpecialItemType.SocketItem);
    }

    private static DropItemDefinition RandomDefinition(Random input) => new()
    {
        DropLevel = input.Next(0, 60),
        MaximumDropLevel = input.Next(3) == 0 ? input.Next(0, 80) : null,
        MaximumItemLevel = input.Next(0, 16),
        Durability = input.Next(0, 256),
        MaximumSockets = input.Next(3) == 0 ? input.Next(1, 6) : 0,
        CanHaveSkill = input.Next(2) == 0,
        OptionPools = [LuckPool, OptionPool with { MaximumOptionsPerItem = input.Next(0, 3) }, ExcellentPool with { Options = Enumerable.Range(1, 4).Select(i => new DropOption(ItemOptionKind.Excellent, i)).ToArray() }],
        Sets = input.Next(2) == 0 ? [Ancient] : [],
    };

    private static int[] FindEligibleDropLevels(SpecialItemType type, int monsterLevel, params int[] dropLevels)
    {
        return dropLevels
            .Where(dropLevel => Generate(new ScriptedRandomSource(0), type, monsterLevel, new DropItemDefinition { DropLevel = dropLevel }) is not null)
            .ToArray();
    }

    private static GeneratedItem? Generate(IRandomizer random, SpecialItemType type, int monsterLevel, params DropItemDefinition[] items)
        => Generate(random, new DropConfiguration { Items = items }, new DropItemGroup { Chance = 1, ItemType = type }, monsterLevel);

    private static GeneratedItem? Generate(IRandomizer random, DropConfiguration configuration, DropItemGroup group, int monsterLevel)
    {
        var kill = new MonsterKill { Monster = new DropMonster { Level = monsterLevel, DropItemGroups = [group] } };
        return new DefaultDropGenerator(configuration, random).GenerateItemDrops(kill).Items.SingleOrDefault();
    }
}

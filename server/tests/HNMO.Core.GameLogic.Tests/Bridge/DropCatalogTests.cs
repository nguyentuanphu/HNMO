// <copyright file="DropCatalogTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Bridge;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;
using static ModelBuilder;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests how the stored configuration becomes the settings of the drops, and a drop becomes an item.</summary>
[TestFixture]
internal class DropCatalogTests
{
    private readonly Model.GameConfiguration _configuration = new() { MaximumItemOptionLevelDrop = 4, ExcellentItemDropLevelDelta = 26 };

    /// <summary>Removes the items.</summary>
    [SetUp]
    public void SetUp() => this._configuration.Items.Clear();

    /// <summary>The numbers are handed on, and the items keep their order.</summary>
    [Test]
    public void SettingsAreHandedOn()
    {
        var definition = Definition(3);
        (definition.Number, definition.MaximumDropLevel, definition.MaximumSockets, definition.DropsFromMonsters) = (7, 90, 5, true);
        var other = Definition();
        (other.IsActive, other.PetExperienceFormula) = (false, "level");
        this._configuration.Items.Add(definition);
        this._configuration.Items.Add(other);

        var result = new DropCatalog(this._configuration).Configuration;
        Assert.That((result.MaximumItemOptionLevelDrop, result.ExcellentItemDropLevelDelta, result.Items.Count), Is.EqualTo((4, 26, 2)));
        var (first, second) = (result.Items[0], result.Items[1]);
        Assert.That((first.Number, first.DropLevel, first.MaximumDropLevel, first.MaximumItemLevel, first.Durability, first.MaximumSockets), Is.EqualTo((7, 30, 90, 15, 40, 5)));
        Assert.That((first.IsActive, first.DropsFromMonsters, first.IsWearable, first.IsTrainablePet, first.CanHaveSkill), Is.EqualTo((true, true, true, false, false)));
        Assert.That((second.IsActive, second.DropsFromMonsters, second.IsWearable, second.IsTrainablePet, second.MaximumDropLevel), Is.EqualTo((false, false, false, true, (int?)null)));
    }

    /// <summary>An item only gets a skill if somebody can use it.</summary>
    /// <param name="hasSkill">If set to <c>true</c>, there is a skill.</param>
    /// <param name="hasClass">If set to <c>true</c>, a class can wear the item.</param>
    /// <param name="slots">The slots.</param>
    /// <param name="expected">The expected result.</param>
    [TestCase(true, true, new[] { 0 }, true)]
    [TestCase(false, true, new[] { 0 }, false)]
    [TestCase(true, false, new[] { 0 }, false)]
    [TestCase(true, true, new int[0], false)]
    public void SkillsNeedAUser(bool hasSkill, bool hasClass, int[] slots, bool expected)
    {
        var definition = Definition(slots);
        definition.Skill = hasSkill ? new Model.Skill() : null;
        if (hasClass)
        {
            definition.QualifiedCharacters.Add(new Model.CharacterClass());
        }

        this._configuration.Items.Add(definition);
        Assert.That(new DropCatalog(this._configuration).Configuration.Items.Single().CanHaveSkill, Is.EqualTo(expected));
    }

    /// <summary>Options and sets are handed on in their order.</summary>
    [Test]
    public void OptionsAndSetsAreHandedOn()
    {
        var definition = Definition(3);
        var options = Options(Option(ItemOptionTypes.Luck), Option(ItemOptionTypes.Option, Stats.DefenseBase, 4, (3, 12), (1, 4)));
        (options.AddChance, options.MaximumOptionsPerItem, options.AddsRandomly) = (0.3f, 2, false);
        definition.PossibleItemOptions.Add(options);
        Set([definition], Option(ItemOptionTypes.Option));
        var ancient = Set([Definition(2), definition], Option(ItemOptionTypes.AncientOption));
        ancient.Items.Last().BonusOption = Option(ItemOptionTypes.AncientBonus, Stats.TotalStrength, 0, (1, 5), (2, 10));
        this._configuration.Items.Add(definition);

        var result = new DropCatalog(this._configuration).Configuration.Items.Single();
        var pool = result.OptionPools.Single();
        Assert.That((pool.AddChance, pool.MaximumOptionsPerItem, pool.AddsRandomly), Is.EqualTo((0.3f, 2, false)));
        Assert.That(pool.Options.Select(x => (x.Kind, string.Join(',', x.Levels))), Is.EqualTo(new[] { (ItemOptionKind.Luck, string.Empty), (ItemOptionKind.Option, "3,1") }));
        Assert.That(result.Sets.Select(x => (x.IsAncient, x.BonusOption?.Kind, x.BonusOption?.Levels.Count)), Is.EqualTo(new[] { (false, (ItemOptionKind?)null, (int?)null), (true, ItemOptionKind.AncientBonus, 2) }));
    }

    /// <summary>Each type of options has its kind. All others are the same for drops.</summary>
    [Test]
    public void KindsOfOptions()
    {
        (ItemOptionType Type, ItemOptionKind Kind)[] kinds =
        [
            (ItemOptionTypes.Option, ItemOptionKind.Option), (ItemOptionTypes.Luck, ItemOptionKind.Luck), (ItemOptionTypes.Excellent, ItemOptionKind.Excellent),
            (ItemOptionTypes.Wing, ItemOptionKind.Wing), (ItemOptionTypes.AncientBonus, ItemOptionKind.AncientBonus), (ItemOptionTypes.GuardianOption, ItemOptionKind.Guardian),
            (ItemOptionTypes.HarmonyOption, ItemOptionKind.Harmony), (ItemOptionTypes.SocketOption, ItemOptionKind.Socket), (ItemOptionTypes.AncientOption, ItemOptionKind.Other),
        ];
        var definition = Definition(3);
        definition.PossibleItemOptions.Add(Options([.. kinds.Select(x => Option(x.Type))]));
        definition.PossibleItemOptions.Single().PossibleOptions.Add(new Model.IncreasableItemOption { Id = Guid.NewGuid() });
        this._configuration.Items.Add(definition);
        var options = new DropCatalog(this._configuration).Configuration.Items.Single().OptionPools.Single().Options;
        Assert.That(options.Select(x => x.Kind), Is.EqualTo(kinds.Select(x => x.Kind).Append(ItemOptionKind.Other)));
    }

    /// <summary>A monster and its groups refer to each other.</summary>
    [Test]
    public void MonstersAreHandedOn()
    {
        var monster = new Model.MonsterDefinition { Id = Guid.NewGuid(), NumberOfMaximumItemDrops = 3 };
        monster.Attributes.Add(new Model.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = Stored(Stats.MaximumHealth), Value = 900 });
        monster.Attributes.Add(new Model.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = Stored(Stats.Level), Value = 52 });
        var group = new Model.DropItemGroup { Id = Guid.NewGuid(), Monster = monster };
        monster.DropItemGroups.Add(group);

        var catalog = new DropCatalog(this._configuration);
        var result = catalog.GetMonster(monster);
        Assert.That((result.Level, result.MaximumItemDrops, result.IsDestructible), Is.EqualTo((52, 3, false)));
        Assert.That(result.DropItemGroups.Single(), Is.SameAs(catalog.GetGroup(group)));
        Assert.That(result.DropItemGroups.Single().Monster, Is.SameAs(result));
        Assert.That(catalog.GetMonster(monster), Is.SameAs(result));

        var other = new DropCatalog(this._configuration);
        Assert.That(other.GetGroup(group).Monster!.DropItemGroups.Single(), Is.SameAs(other.GetGroup(group)), "The group comes first.");
        var gate = catalog.GetMonster(new Model.MonsterDefinition { Id = Guid.NewGuid(), ObjectKind = NpcObjectKind.Destructible });
        Assert.That((gate.IsDestructible, gate.Level), Is.EqualTo((true, 0)));
    }

    /// <summary>All values of a group are handed on. Its items are the same objects as the ones of the configuration.</summary>
    [Test]
    public void GroupsAreHandedOn()
    {
        this._configuration.Items.Add(Definition(3));
        var group = new Model.DropItemGroup
        {
            Id = Guid.NewGuid(),
            Chance = 0.25,
            ItemType = SpecialItemType.Excellent,
            ItemLevel = 7,
            MinimumMonsterLevel = 10,
            MaximumMonsterLevel = 80,
            ExcellentOptionsMaximumOptionsPerItem = 2,
            ExcellentOptionsAddChance = 0.5f,
        };
        group.PossibleItems.Add(this._configuration.Items.Single());
        var catalog = new DropCatalog(this._configuration);
        var result = catalog.GetGroup(group);
        Assert.That((result.Chance, result.ItemType, result.ItemLevel, result.MinimumMonsterLevel, result.MaximumMonsterLevel), Is.EqualTo((0.25, SpecialItemType.Excellent, 7, 10, 80)));
        Assert.That((result.MaximumExcellentOptions, result.ExcellentOptionChance, result.Monster), Is.EqualTo((2, 0.5f, (DropMonster?)null)));
        Assert.That(result.PossibleItems.Single(), Is.SameAs(catalog.Configuration.Items.Single()));
        Assert.That(catalog.GetGroup(group), Is.SameAs(result));

        var empty = catalog.GetGroup(new Model.DropItemGroup { Id = Guid.NewGuid() });
        Assert.That((empty.ItemLevel, empty.MinimumMonsterLevel, empty.MaximumMonsterLevel, empty.MaximumExcellentOptions, empty.ExcellentOptionChance), Is.EqualTo(((int?)null, (int?)null, (int?)null, (int?)null, (float?)null)));
        Assert.That(empty, Is.Not.InstanceOf<BoxDropItemGroup>());
    }

    /// <summary>The group of a box has more values, next to all values of other groups.</summary>
    [Test]
    public void GroupsOfBoxesAreHandedOn()
    {
        var group = new Model.ItemDropItemGroup
        {
            Id = Guid.NewGuid(),
            Chance = 0.4,
            ItemType = SpecialItemType.Money,
            ItemLevel = 3,
            MinimumMonsterLevel = 1,
            MaximumMonsterLevel = 2,
            ExcellentOptionsMaximumOptionsPerItem = 4,
            ExcellentOptionsAddChance = 0.1f,
            Monster = new Model.MonsterDefinition { Id = Guid.NewGuid() },
            MinimumLevel = 5,
            MaximumLevel = 9,
            MoneyAmount = 50_000,
            DropEffect = ItemDropEffect.Swirl,
        };
        group.PossibleItems.Add(Definition());
        var result = (BoxDropItemGroup)new DropCatalog(this._configuration).GetGroup(group);
        Assert.That((result.MinimumLevel, result.MaximumLevel, result.MoneyAmount, result.DropEffect), Is.EqualTo((5, 9, 50_000u, ItemDropEffect.Swirl)));
        Assert.That((result.Chance, result.ItemType, result.ItemLevel, result.MinimumMonsterLevel, result.MaximumMonsterLevel), Is.EqualTo((0.4, SpecialItemType.Money, 3, 1, 2)));
        Assert.That((result.MaximumExcellentOptions, result.ExcellentOptionChance, result.Monster is not null, result.PossibleItems.Count), Is.EqualTo((4, 0.1f, true, 1)));
    }

    /// <summary>A drop becomes an item with the stored options and the right one of several sets.</summary>
    [Test]
    public void DropBecomesAnItem()
    {
        var definition = Definition(3);
        definition.DropsFromMonsters = true;
        definition.Skill = new Model.Skill();
        definition.QualifiedCharacters.Add(new Model.CharacterClass());
        var luck = Option(ItemOptionTypes.Luck);
        definition.PossibleItemOptions.Add(Options(luck));
        Set([definition], Option(ItemOptionTypes.AncientOption));
        var second = Set([definition], Option(ItemOptionTypes.AncientOption));
        this._configuration.Items.Add(definition);
        var catalog = new DropCatalog(this._configuration);

        var group = new Model.DropItemGroup { Id = Guid.NewGuid(), Chance = 1, ItemType = SpecialItemType.Ancient };
        var monster = new Model.MonsterDefinition { Id = Guid.NewGuid(), NumberOfMaximumItemDrops = 1 };
        monster.DropItemGroups.Add(group);
        var random = new ScriptedRandomSource(0, 0.1, 0, 99, 1);
        var drop = new DefaultDropGenerator(catalog.Configuration, random, new ScriptedRandomSource(0)).GenerateItemDrops(new() { Monster = catalog.GetMonster(monster) }).Items.Single();

        var item = catalog.CreateItem(drop);
        Assert.That(item.Definition, Is.SameAs(definition));
        Assert.That((item.Level, item.HasSkill, item.SocketCount, item.Durability), Is.EqualTo(((byte)0, true, 0, (double)drop.Durability)));
        Assert.That(item.ItemOptions.Select(x => (x.ItemOption, x.Level)), Is.EqualTo(new[] { ((IncreasableItemOption)luck, 0) }));
        Assert.That(item.ItemSetGroups.Single(), Is.SameAs(second.Items.Single()), "Both sets look the same, but the second one was drawn.");
    }

    /// <summary>The level, the sockets and the ancient bonus with its level are kept.</summary>
    [Test]
    public void LevelSocketsAndBonusAreKept()
    {
        var definition = Definition(3);
        (definition.DropsFromMonsters, definition.MaximumSockets) = (true, 5);
        var bonus = Option(ItemOptionTypes.AncientBonus, Stats.TotalStrength, 0, (1, 5), (2, 10));
        Set([definition], Option(ItemOptionTypes.AncientOption)).Items.Single().BonusOption = bonus;
        this._configuration.Items.Add(definition);
        var catalog = new DropCatalog(this._configuration);

        var box = new Model.ItemDropItemGroup { Id = Guid.NewGuid(), Chance = 1, ItemType = SpecialItemType.Ancient, MinimumLevel = 6, MaximumLevel = 6 };
        var drop = new DefaultDropGenerator(catalog.Configuration, new ScriptedRandomSource(0, 0, 3, 0, 6), new ScriptedRandomSource(1)).GenerateItemDrop([catalog.GetGroup(box)]).Items.Single();
        var item = catalog.CreateItem(drop);
        Assert.That((item.Level, item.SocketCount, item.HasSkill), Is.EqualTo(((byte)6, 3, false)));
        Assert.That(item.ItemOptions.Select(x => (x.ItemOption, x.Level)), Is.EqualTo(new[] { ((IncreasableItemOption)bonus, 2) }));
    }

    /// <summary>A set which doesn't list the item is drawn like the others, so that the draws stay the same.</summary>
    /// <param name="draw">The answer of the draw.</param>
    /// <param name="expected">The expected number of sets of the item.</param>
    [TestCase(0, 0)]
    [TestCase(1, 1)]
    public void SetWithoutTheItem(int draw, int expected)
    {
        var definition = Definition(3);
        definition.DropsFromMonsters = true;
        definition.PossibleItemSetGroups.Add(Set([Definition(2)], Option(ItemOptionTypes.AncientOption)));
        Set([definition], Option(ItemOptionTypes.AncientOption));
        this._configuration.Items.Add(definition);
        var catalog = new DropCatalog(this._configuration);
        var box = new Model.ItemDropItemGroup { Id = Guid.NewGuid(), Chance = 1, ItemType = SpecialItemType.Ancient };
        var random = new ScriptedRandomSource(0, 0, draw, 0);
        var drop = new DefaultDropGenerator(catalog.Configuration, random).GenerateItemDrop([catalog.GetGroup(box)]).Items.Single();
        Assert.That(catalog.CreateItem(drop).ItemSetGroups, Has.Count.EqualTo(expected));
        Assert.That(random.Draws, Does.Contain("int 0..2"));
    }

    /// <summary>A drop of another catalog has other objects, so it can't be used.</summary>
    [Test]
    public void DropOfAnotherCatalog()
    {
        this._configuration.Items.Add(Definition(3));
        var catalog = new DropCatalog(this._configuration);
        var group = new Model.ItemDropItemGroup { Id = Guid.NewGuid(), Chance = 1 };
        group.PossibleItems.Add(this._configuration.Items.Single());
        var drop = new DefaultDropGenerator(catalog.Configuration, new ScriptedRandomSource(0, 0, 0)).GenerateItemDrop([catalog.GetGroup(group)]).Items.Single();
        Assert.That(() => new DropCatalog(this._configuration).CreateItem(drop), Throws.ArgumentException);
    }

    /// <summary>The item in a set can be another object for the same stored item.</summary>
    [Test]
    public void SetFindsTheItemByItsId()
    {
        var definition = Definition(3);
        definition.DropsFromMonsters = true;
        Set([definition], Option(ItemOptionTypes.AncientOption)).Items.Single().ItemDefinition = new Model.ItemDefinition { Id = definition.Id };
        this._configuration.Items.Add(definition);
        var catalog = new DropCatalog(this._configuration);
        var box = new Model.ItemDropItemGroup { Id = Guid.NewGuid(), Chance = 1, ItemType = SpecialItemType.Ancient };
        var drop = new DefaultDropGenerator(catalog.Configuration, new ScriptedRandomSource(0, 0, 0, 0)).GenerateItemDrop([catalog.GetGroup(box)]).Items.Single();
        Assert.That(catalog.CreateItem(drop).ItemSetGroups, Has.Count.EqualTo(1));
    }

    /// <summary>If a group can't be read, nothing half-finished stays. The next call tries again.</summary>
    [Test]
    public void FailureLeavesNothingBehind()
    {
        var monster = new Model.MonsterDefinition { Id = Guid.NewGuid() };
        var other = new Model.MonsterDefinition { Id = Guid.NewGuid() };
        var ofOther = new Model.DropItemGroup { Id = Guid.NewGuid(), Monster = other };
        other.DropItemGroups.Add(ofOther);
        var broken = new UnreadableGroup { Monster = monster };
        other.DropItemGroups.Add(new Model.DropItemGroup { Id = Guid.NewGuid(), Monster = monster });
        monster.DropItemGroups.Add(ofOther);
        monster.DropItemGroups.Add(broken);
        var catalog = new DropCatalog(this._configuration);
        Assert.That(() => catalog.GetMonster(monster), Throws.InvalidOperationException);

        broken.IsReadable = true;
        Assert.That(catalog.GetMonster(other).DropItemGroups, Has.Count.EqualTo(2));
        var result = catalog.GetMonster(monster);
        Assert.That(result.DropItemGroups, Has.Count.EqualTo(2));
        Assert.That(catalog.GetMonster(other).DropItemGroups[1].Monster, Is.SameAs(result));
        Assert.That(result.DropItemGroups[0], Is.SameAs(catalog.GetMonster(other).DropItemGroups[0]));
    }

    /// <summary>The level of a monster is cut to a whole number.</summary>
    [Test]
    public void LevelOfAMonsterIsCut()
    {
        var monster = new Model.MonsterDefinition { Id = Guid.NewGuid() };
        monster.Attributes.Add(new Model.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = Stored(Stats.Level), Value = 52.9f });
        Assert.That(new DropCatalog(this._configuration).GetMonster(monster).Level, Is.EqualTo(52));
    }

    /// <summary>Kills on several maps ask at the same time. Everybody gets the same objects.</summary>
    [Test]
    public void SeveralThreadsGetTheSameObjects()
    {
        var definition = Definition(3);
        this._configuration.Items.Add(definition);
        var monsters = Enumerable.Range(0, 200).Select(_ => new Model.MonsterDefinition { Id = Guid.NewGuid() }).ToArray();
        var groups = monsters.Select(x => new Model.DropItemGroup { Id = Guid.NewGuid(), Monster = x, Chance = 1 }).ToArray();
        for (var i = 0; i < monsters.Length; i++)
        {
            groups[i].PossibleItems.Add(definition);
            monsters[i].DropItemGroups.Add(groups[i]);
            monsters[i].DropItemGroups.Add(groups[(i + 1) % groups.Length]);
        }

        for (var round = 0; round < 10; round++)
        {
            var catalog = new DropCatalog(this._configuration);
            var results = new DropMonster[monsters.Length * 8];
            Parallel.For(0, results.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
            {
                var index = i % monsters.Length;
                results[i] = i % 2 == 0 ? catalog.GetMonster(monsters[index]) : catalog.GetGroup(groups[index]).Monster!;
                var drop = new DefaultDropGenerator(catalog.Configuration, new ScriptedRandomSource(0, 0, 0)).GenerateItemDrop([results[i].DropItemGroups[0]]).Items.Single();
                Assert.That(catalog.CreateItem(drop).Definition, Is.SameAs(definition));
            });
            for (var i = 0; i < results.Length; i++)
            {
                Assert.That(results[i], Is.SameAs(results[i % monsters.Length]));
                Assert.That(results[i].DropItemGroups, Has.Count.EqualTo(2));
            }
        }
    }

    /// <summary>A temporary item has empty lists, and a stored item can take over its values.</summary>
    [Test]
    public void TemporaryItemCanBeStored()
    {
        var option = Option(ItemOptionTypes.Luck);
        var item = new TemporaryItem { Definition = Definition(3), Level = 5 };
        Assert.That((item.ItemOptions.Count, item.ItemSetGroups.Count), Is.EqualTo((0, 0)));
        item.ItemOptions.Add(new ItemOptionLink { ItemOption = option, Level = 2 });
        var copy = new TemporaryItem();
        copy.AssignValues(item);
        Assert.That((copy.Definition, copy.Level, copy.ItemOptions.Single().ItemOption, copy.ItemOptions.Single().Level), Is.EqualTo((item.Definition, (byte)5, (IncreasableItemOption)option, 2)));
        Assert.That(copy.ItemOptions.Single(), Is.Not.SameAs(item.ItemOptions.Single()));
    }

    private sealed class UnreadableGroup : Model.DropItemGroup
    {
        public UnreadableGroup() => this.Id = Guid.NewGuid();

        public bool IsReadable { get; set; }

        public override ICollection<ItemDefinition> PossibleItems => this.IsReadable ? base.PossibleItems : throw new InvalidOperationException();
    }
}

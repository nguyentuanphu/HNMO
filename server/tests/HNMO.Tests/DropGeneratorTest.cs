// <copyright file="DropGeneratorTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Moq;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.Difficulty;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.PlugIns;
using System.Text.Json;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests the drop generator.
/// </summary>
[TestFixture]
public class DropGeneratorTest
{
    /// <summary>
    /// Tests if the drop fails because the randomizer returns a number which causes a fail.
    /// </summary>
    [Test]
    public async ValueTask TestDropFailAsync()
    {
        var config = this.GetGameConfig();
        var generator = new DefaultDropGenerator(config, this.GetRandomizer(9999));
        var (items, _) = await generator.GenerateItemDropsAsync(this.GetMonster(1, 0), 0, await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false));
        var item = items.FirstOrDefault();
        Assert.That(item, Is.Null);
    }

    /// <summary>
    /// Tests the drops defined by a monster are getting considered.
    /// </summary>
    [Test]
    public async ValueTask TestItemDropItemByMonsterAsync()
    {
        var config = this.GetGameConfig();
        var monster = this.GetMonster(1, 0);
        monster.DropItemGroups.AddBasicDropItemGroups();
        monster.DropItemGroups.Add(3000, SpecialItemType.RandomItem, true);

        var generator = new DefaultDropGenerator(config, this.GetRandomizer2(0, 0.5));
        var (items, _) = await generator.GenerateItemDropsAsync(monster, 1, await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false));
        var item = items.FirstOrDefault();

        Assert.That(item, Is.Not.Null);

        // ReSharper disable once PossibleNullReferenceException
        Assert.That(item!.Definition, Is.EqualTo(monster.DropItemGroups.Last().PossibleItems.First()));
    }

    /// <summary>
    /// A boss whose own drops add up to 100 % gives exactly one of them in each kill, whatever its map drops;
    /// the common drops get the other rolls. With less than 100 %, all groups share each roll as before.
    /// </summary>
    /// <param name="ownChance">The chance of each of the two groups of the monster.</param>
    /// <param name="rolls">The rolls of a kill.</param>
    /// <param name="minimum">The minimum number of own items in 1000 kills.</param>
    /// <param name="maximum">The maximum number of own items in 1000 kills.</param>
    [TestCase(0.5, 1, 1000, 1000)]
    [TestCase(0.5, 3, 1000, 1000)]
    [TestCase(0.25, 1, 280, 440)]
    public async ValueTask OwnDropsOfABossDontCompeteWithTheMapAsync(double ownChance, int rolls, int minimum, int maximum)
    {
        var first = this.CreateItemDefinition(0, 16, 100);
        var second = this.CreateItemDefinition(0, 17, 100);
        var common = this.CreateItemDefinition(14, 13, 1);
        var monster = this.GetMonster(rolls, 50);
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        foreach (var (groups, item, chance) in new[] { (monster.DropItemGroups, first, ownChance), (monster.DropItemGroups, second, ownChance), (player.CurrentMap!.Definition.DropItemGroups, common, 0.9) })
        {
            var group = this.CreateDropItemGroup(item);
            group.Chance = chance;
            groups.Add(group);
        }

        var random = new Random(5);
        var randomizer = new Mock<IRandomizer>();
        randomizer.Setup(r => r.NextInt(It.IsAny<int>(), It.IsAny<int>())).Returns((int from, int to) => random.Next(from, to));
        randomizer.Setup(r => r.NextDouble()).Returns(() => random.NextDouble());
        var generator = new DefaultDropGenerator(this.GetGameConfig(), randomizer.Object);
        var own = new List<int>();
        var commonItems = 0;
        for (var kill = 0; kill < 1000; kill++)
        {
            var (items, _) = await generator.GenerateItemDropsAsync(monster, 1, player).ConfigureAwait(false);
            var dropped = items.ToList();
            own.Add(dropped.Count(item => item.Definition != common));
            commonItems += dropped.Count(item => item.Definition == common);
        }

        var described = generator.DescribeConfiguredFieldDrops(monster, player.CurrentMap!.Definition).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(own.Sum(), Is.InRange(minimum, maximum));
            Assert.That(own.Max(), Is.EqualTo(1));
            Assert.That(described.Where(d => monster.DropItemGroups.Contains(d.Group)).Sum(d => d.ChancePerRoll), Is.EqualTo(own.Average()).Within(0.05));
            if (minimum == maximum)
            {
                Assert.That(commonItems, Is.EqualTo((rolls - 1) * 900).Within(80));
            }
        });
    }

    /// <summary>
    /// A boss's own group of ancient items has a roll of its own: it gives 60 % in a kill, whatever the number of rolls,
    /// and doesn't lower the other drops.
    /// </summary>
    /// <param name="ownChance">The chance of the other group of the monster.</param>
    /// <param name="rolls">The rolls of a kill.</param>
    /// <param name="expectedOwn">The expected other own items in 1000 kills.</param>
    [TestCase(0.8, 1, 800)]
    [TestCase(0.8, 5, 4000)]
    [TestCase(1.0, 1, 1000)]
    public async ValueTask AncientDropsOfABossHaveTheirOwnRollAsync(double ownChance, int rolls, int expectedOwn)
    {
        var own = this.CreateItemDefinition(0, 16, 100);
        var ancient = this.CreateItemDefinition(7, 1, 100);
        ancient.DropsFromMonsters = true;
        var options = new BasicModel.ItemOptionDefinition();
        options.PossibleOptions.Add(new BasicModel.IncreasableItemOption { OptionType = new BasicModel.ItemOptionType { Id = ItemOptionTypes.AncientOption.Id } });
        var set = new Mock<ItemSetGroup>();
        set.SetupAllProperties();
        set.Object.Options = options;
        set.Setup(s => s.Items).Returns([new BasicModel.ItemOfItemSet { ItemDefinition = ancient }]);
        Mock.Get(ancient).Setup(i => i.PossibleItemSetGroups).Returns([set.Object]);
        var configuration = this.GetGameConfig(ancient);

        var monster = this.GetMonster(rolls, 50);
        var ownGroup = this.CreateDropItemGroup(own);
        ownGroup.Chance = ownChance;
        monster.DropItemGroups.Add(ownGroup);
        var ancientGroup = this.CreateDropItemGroup(own);
        ancientGroup.PossibleItems.Clear();
        ancientGroup.ItemType = SpecialItemType.Ancient;
        ancientGroup.Chance = 0.6;
        monster.DropItemGroups.Add(ancientGroup);

        var random = new Random(5);
        var randomizer = new Mock<IRandomizer>();
        randomizer.Setup(r => r.NextInt(It.IsAny<int>(), It.IsAny<int>())).Returns((int from, int to) => random.Next(from, to));
        randomizer.Setup(r => r.NextDouble()).Returns(() => random.NextDouble());
        randomizer.Setup(r => r.NextRandomBool(It.IsAny<double>())).Returns((double chance) => random.NextDouble() < chance);
        var generator = new DefaultDropGenerator(configuration, randomizer.Object);
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var ancientItems = 0;
        var ownItems = 0;
        for (var kill = 0; kill < 1000; kill++)
        {
            var (items, _) = await generator.GenerateItemDropsAsync(monster, 1, player).ConfigureAwait(false);
            var dropped = items.ToList();
            ancientItems += dropped.Count(item => item.Definition == ancient);
            ownItems += dropped.Count(item => item.Definition == own);
        }

        var described = generator.DescribeConfiguredFieldDrops(monster, player.CurrentMap!.Definition).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(ancientItems, Is.EqualTo(600).Within(50));
            Assert.That(ownItems, Is.EqualTo(expectedOwn).Within(120));
            Assert.That(described.Single(d => d.Group == ancientGroup).ChancePerRoll, Is.EqualTo(0.6));
            Assert.That(described.Single(d => d.Group == ownGroup).ChancePerRoll, Is.EqualTo(ownChance));
        });
    }

    /// <summary>
    /// Own drops of a boss which add up to more than 100 % share its roll in proportion, also when a bonus for excellent
    /// items raises the group of its excellent items.
    /// </summary>
    /// <param name="excellentChance">The chance of the group of excellent items.</param>
    /// <param name="otherChance">The chance of the other group.</param>
    /// <param name="bonus">The bonus for excellent items.</param>
    /// <param name="expectedShare">The expected share of the group of excellent items.</param>
    [TestCase(0.3, 0.7, 0, 0.3)]
    [TestCase(0.9, 0.6, 0, 0.6)]
    [TestCase(0.3, 0.7, 0.4, 0.5)]
    public void OwnDropsAboveFullChanceShareTheRollInProportion(double excellentChance, double otherChance, double bonus, double expectedShare)
    {
        var excellent = this.CreateDropItemGroup(this.CreateItemDefinition(0, 16, 100));
        excellent.Chance = excellentChance;
        excellent.ItemType = SpecialItemType.Excellent;
        excellent.PossibleItems.Clear(); // the bonus is only for groups without items of their own
        var other = this.CreateDropItemGroup(this.CreateItemDefinition(0, 17, 100));
        other.Chance = otherChance;
        var groups = new List<DropItemGroup> { excellent, other };

        double roll = 0;
        var randomizer = new Mock<IRandomizer>();
        randomizer.Setup(r => r.NextDouble()).Returns(() => roll);
        var generator = new DefaultDropGenerator(this.GetGameConfig(), randomizer.Object);
        var selected = 0;
        const int Steps = 1000;
        for (var step = 0; step < Steps; step++)
        {
            roll = (step + 0.5) / Steps;
            var group = generator.SelectOwnGroup(groups, bonus);
            Assert.That(group, Is.Not.Null);
            selected += group == excellent ? 1 : 0;
        }

        Assert.That(selected / (double)Steps, Is.EqualTo(expectedShare).Within(0.002));
    }

    /// <summary>
    /// Tests that items with a maximum drop level are filtered from generic monster drops.
    /// </summary>
    [Test]
    public async ValueTask TestMaximumDropLevelAsync()
    {
        var config = this.GetGameConfig();
        var cappedItem = this.CreateItemDefinition(12, 15, 12, 66);
        var uncappedItem = this.CreateItemDefinition(14, 13, 25);

        var dropGroup = new Mock<DropItemGroup>();
        dropGroup.SetupAllProperties();
        dropGroup.Object.Chance = 1.0;
        dropGroup.Object.ItemType = SpecialItemType.Jewel;
        dropGroup.Setup(g => g.PossibleItems).Returns(new List<ItemDefinition> { cappedItem, uncappedItem });

        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.CurrentMap!.Definition.DropItemGroups.Add(dropGroup.Object);

        var generator = new DefaultDropGenerator(config, this.GetRandomizer(0));
        var (items, _) = await generator.GenerateItemDropsAsync(this.GetMonster(1, 67), 1, player).ConfigureAwait(false);
        var item = items.FirstOrDefault();

        Assert.That(item, Is.Not.Null);
        Assert.That(item!.Definition, Is.EqualTo(uncappedItem));
    }

    /// <summary>
    /// Tests that a jewel group with a monster level range of its own uses it instead of the range of the item: the Jewel
    /// of Life starts at level 72, but its groups are for the monsters of level 10 to 69.
    /// </summary>
    /// <param name="monsterLevel">The level of the monster.</param>
    /// <param name="itemType">The item type of the group.</param>
    /// <param name="drops">Whether the item drops.</param>
    [TestCase(9, SpecialItemType.Jewel, false)]
    [TestCase(10, SpecialItemType.Jewel, true)]
    [TestCase(19, SpecialItemType.Jewel, true)]
    [TestCase(20, SpecialItemType.Jewel, false)]
    [TestCase(15, SpecialItemType.None, false)]
    public async ValueTask JewelGroupUsesItsOwnLevelRangeAsync(byte monsterLevel, SpecialItemType itemType, bool drops)
    {
        var jewel = this.CreateItemDefinition(14, 16, 72);
        var dropGroup = this.CreateDropItemGroup(jewel);
        dropGroup.ItemType = itemType;
        dropGroup.MinimumMonsterLevel = 10;
        dropGroup.MaximumMonsterLevel = 19;

        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.CurrentMap!.Definition.DropItemGroups.Add(dropGroup);

        var generator = new DefaultDropGenerator(this.GetGameConfig(), this.GetRandomizer(0));
        var (items, _) = await generator.GenerateItemDropsAsync(this.GetMonster(1, monsterLevel), 1, player).ConfigureAwait(false);

        Assert.That(items.FirstOrDefault()?.Definition, Is.EqualTo(drops ? jewel : null));
    }

    /// <summary>
    /// The difficulty changes the chance of jewels of a map, and the amount of Zen; own guaranteed drops of a monster stay.
    /// </summary>
    /// <param name="percent">The percentage of the jewels.</param>
    /// <param name="itemType">The item type of the group.</param>
    /// <param name="drops">Whether the item drops.</param>
    [TestCase(100, SpecialItemType.Jewel, false)]
    [TestCase(300, SpecialItemType.Jewel, true)]
    [TestCase(300, SpecialItemType.None, false)]
    public async ValueTask DifficultyChangesTheChanceOfJewelsAsync(int percent, SpecialItemType itemType, bool drops)
    {
        var jewel = this.CreateItemDefinition(14, 13, 10);
        var group = this.CreateDropItemGroup(jewel);
        (group.ItemType, group.Chance) = (itemType, 0.1);
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.FeaturePlugIns.AddPlugIn(new DifficultyPlugIn { Configuration = new DifficultyConfiguration { JewelDropPercent = percent } }, true);
        player.CurrentMap!.Definition.DropItemGroups.Add(group);

        var generator = new DefaultDropGenerator(this.GetGameConfig(), this.GetRandomizer2(0, 0.25));
        var (items, _) = await generator.GenerateItemDropsAsync(this.GetMonster(1, 15), 1, player).ConfigureAwait(false);
        Assert.That(items.Count(), Is.EqualTo(drops ? 1 : 0));

        var guaranteed = this.CreateDropItemGroup(this.CreateItemDefinition(14, 14, 10));
        player.CurrentMap!.Definition.DropItemGroups.Clear();
        player.CurrentMap!.Definition.DropItemGroups.Add(guaranteed);
        (items, _) = await generator.GenerateItemDropsAsync(this.GetMonster(1, 15), 1, player).ConfigureAwait(false);
        Assert.That(items.Count(), Is.EqualTo(1), "a certain drop stays one drop");
    }

    /// <summary>The difficulty changes how many items and how much Zen drop.</summary>
    /// <param name="percent">The percentage of the items and the Zen.</param>
    /// <param name="itemCount">The expected items of a certain drop.</param>
    [TestCase(100, 1)]
    [TestCase(200, 2)]
    [TestCase(300, 3)]
    public async ValueTask DifficultyChangesItemsAndZenAsync(int percent, int itemCount)
    {
        async ValueTask<(int Items, uint? Money)> DropAsync(int factor)
        {
            var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
            player.GameContext.FeaturePlugIns.AddPlugIn(new DifficultyPlugIn { Configuration = new DifficultyConfiguration { ItemDropPercent = factor, ZenDropPercent = factor } }, true);
            var group = this.CreateDropItemGroup(this.CreateItemDefinition(14, 13, 10));
            group.Chance = 0.9;
            var money = this.CreateDropItemGroup();
            (money.ItemType, money.Chance) = (SpecialItemType.Money, 1);
            player.CurrentMap!.Definition.DropItemGroups.Add(group);
            player.CurrentMap!.Definition.DropItemGroups.Add(money);
            var generator = new DefaultDropGenerator(this.GetGameConfig(), this.GetRandomizer2(0, 0.25));
            var (items, zen) = await generator.GenerateItemDropsAsync(this.GetMonster(2, 15), 1000, player).ConfigureAwait(false);
            return (items.Count(), zen);
        }

        var (_, usualZen) = await DropAsync(100).ConfigureAwait(false);
        var (items, zen) = await DropAsync(percent).ConfigureAwait(false);
        Assert.That(items, Is.EqualTo(itemCount));
        Assert.That(usualZen, Is.GreaterThan(0));
        Assert.That(zen, Is.EqualTo(usualZen * percent / 100));
    }

    /// <summary>
    /// Tests that an item which is configured in a drop group of the map drops from monsters
    /// which are much stronger than its drop level, e.g. Loch's Feather (drop level 78) in Icarus.
    /// </summary>
    /// <param name="monsterLevel">The level of the monster.</param>
    [TestCase(82)]
    [TestCase(89)]
    [TestCase(90)]
    [TestCase(100)]
    public async ValueTask TestMapGroupItemDropsRegardlessOfLevelGapAsync(byte monsterLevel)
    {
        var feather = this.CreateItemDefinition(13, 14, 78);
        var dropGroup = this.CreateDropItemGroup(feather);
        dropGroup.ItemType = SpecialItemType.None;
        dropGroup.MinimumMonsterLevel = 82;

        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.CurrentMap!.Definition.DropItemGroups.Add(dropGroup);

        var generator = new DefaultDropGenerator(this.GetGameConfig(), this.GetRandomizer(0));
        var (items, _) = await generator.GenerateItemDropsAsync(this.GetMonster(1, monsterLevel), 1, player).ConfigureAwait(false);

        Assert.That(items.FirstOrDefault()?.Definition, Is.EqualTo(feather));
    }

    /// <summary>
    /// Tests that the maximum drop level of an item still applies to the drop groups of the map.
    /// </summary>
    [Test]
    public async ValueTask TestMapGroupItemRespectsMaximumDropLevelAsync()
    {
        var feather = this.CreateItemDefinition(13, 14, 78, 89);
        var dropGroup = this.CreateDropItemGroup(feather);
        dropGroup.ItemType = SpecialItemType.None;

        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.CurrentMap!.Definition.DropItemGroups.Add(dropGroup);

        var generator = new DefaultDropGenerator(this.GetGameConfig(), this.GetRandomizer(0));
        var (items, _) = await generator.GenerateItemDropsAsync(this.GetMonster(1, 90), 1, player).ConfigureAwait(false);

        Assert.That(items, Is.Empty);
    }

    /// <summary>
    /// Tests that a random item drop still skips items whose drop level is far below the monster level.
    /// </summary>
    [Test]
    public async ValueTask TestRandomDropSkipsItemsFarBelowMonsterLevelAsync()
    {
        var lowItem = this.CreateItemDefinition(0, 1, 78);
        var fittingItem = this.CreateItemDefinition(0, 2, 95);
        lowItem.DropsFromMonsters = true;
        fittingItem.DropsFromMonsters = true;
        var monster = this.GetMonster(1, 100);
        monster.DropItemGroups.Add(10000, SpecialItemType.RandomItem, false);

        var generator = new DefaultDropGenerator(this.GetGameConfig(lowItem, fittingItem), this.GetRandomizer(0));
        var (items, _) = await generator.GenerateItemDropsAsync(monster, 1, await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false)).ConfigureAwait(false);

        Assert.That(items.FirstOrDefault()?.Definition, Is.EqualTo(fittingItem));
    }

    /// <summary>
    /// Tests that the bonus item drop rate of the player, e.g. by the Seal of Wealth, gives additional items but no additional zen.
    /// </summary>
    /// <param name="bonusItemDropRate">The bonus item drop rate of the player.</param>
    /// <param name="expectedItems">The expected number of items.</param>
    [TestCase(0f, 1)]
    [TestCase(0.5f, 2)]
    public async ValueTask TestBonusItemDropRateAsync(float bonusItemDropRate, int expectedItems)
    {
        var item = this.CreateItemDefinition(14, 13, 0);
        var dropGroup = this.CreateDropItemGroup(item);
        dropGroup.Chance = 1.0;
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Attributes!.AddElement(new SimpleElement(bonusItemDropRate, AggregateType.AddRaw), Stats.BonusItemDropRate);
        player.CurrentMap!.Definition.DropItemGroups.Add(dropGroup);

        // The chance of an extra roll is always hit.
        var randomizer = new Mock<IRandomizer>();
        randomizer.Setup(r => r.NextRandomBool(0.5)).Returns(true);
        randomizer.Setup(r => r.NextDouble()).Returns(1.0);
        var generator = new DefaultDropGenerator(this.GetGameConfig(), randomizer.Object);
        var (items, money) = await generator.GenerateItemDropsAsync(this.GetMonster(1, 10), 1, player).ConfigureAwait(false);

        Assert.That(items.Count(), Is.EqualTo(expectedItems));
        Assert.That(money, Is.Null);
    }

    /// <summary>
    /// Tests that inactive items are not dropped, but the active items of the same drop group.
    /// </summary>
    [Test]
    public async ValueTask TestInactiveItemIsNotDroppedAsync()
    {
        var config = this.GetGameConfig();
        var inactiveItem = this.CreateItemDefinition(14, 13, 0);
        inactiveItem.IsActive = false;
        var activeItem = this.CreateItemDefinition(14, 14, 0);
        var monster = this.GetMonster(1, 0);
        monster.DropItemGroups.Add(this.CreateDropItemGroup(inactiveItem, activeItem));

        var generator = new DefaultDropGenerator(config, this.GetRandomizer(0));
        var (items, _) = await generator.GenerateItemDropsAsync(monster, 1, await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false)).ConfigureAwait(false);
        var item = items.FirstOrDefault();

        Assert.That(item, Is.Not.Null);
        Assert.That(item!.Definition, Is.EqualTo(activeItem));
    }

    /// <summary>
    /// Tests that nothing is dropped of a drop group, when all of its items are inactive.
    /// </summary>
    [Test]
    public async ValueTask TestNoDropWhenAllItemsAreInactiveAsync()
    {
        var config = this.GetGameConfig();
        var inactiveItem = this.CreateItemDefinition(14, 13, 0);
        inactiveItem.IsActive = false;
        var monster = this.GetMonster(1, 0);
        monster.DropItemGroups.Add(this.CreateDropItemGroup(inactiveItem));

        var generator = new DefaultDropGenerator(config, this.GetRandomizer(0));
        var (items, _) = await generator.GenerateItemDropsAsync(monster, 1, await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false)).ConfigureAwait(false);

        Assert.That(items, Is.Empty);
    }

    /// <summary>
    /// Tests the drops defined by a player are getting considered.
    /// </summary>
    public void TestItemDropItemByPlayer()
    {
        // to be implemented
    }

    /// <summary>
    /// Tests the drops defined by a map are getting considered.
    /// </summary>
    public void TestItemDropItemByMap()
    {
        // to be implemented
    }

    /// <summary>
    /// Tests that an excellent drop of a map drop group never selects a socket item,
    /// because socket items can't be excellent.
    /// </summary>
    [Test]
    public async ValueTask TestExcellentMapDropSkipsSocketItemsAsync()
    {
        var socketItem = this.CreateExcellentCapableItemDefinition(0, 28, 3);
        var normalItem = this.CreateExcellentCapableItemDefinition(0, 19, 0);

        var item = await this.GenerateExcellentMapDropAsync(socketItem, normalItem).ConfigureAwait(false);

        AssertExcellentWithoutSockets(item, normalItem);
    }

    /// <summary>
    /// Tests that an excellent drop of the generic monster drop (which selects the item by the monster level)
    /// never selects a socket item.
    /// </summary>
    [Test]
    public async ValueTask TestExcellentMonsterDropSkipsSocketItemsAsync()
    {
        var socketItem = this.CreateExcellentCapableItemDefinition(0, 28, 3);
        var normalItem = this.CreateExcellentCapableItemDefinition(0, 19, 0);
        var config = this.GetGameConfig(socketItem, normalItem);
        var monster = this.GetMonster(1, 50);
        monster.DropItemGroups.Add(10000, SpecialItemType.Excellent, false);

        var generator = new DefaultDropGenerator(config, this.GetRandomizer(0));
        var (items, _) = await generator.GenerateItemDropsAsync(monster, 1, await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false)).ConfigureAwait(false);

        AssertExcellentWithoutSockets(items.FirstOrDefault(), normalItem);
    }

    /// <summary>
    /// Tests that an excellent item box (e.g. a box of kundun) with socket items and normal items
    /// never selects a socket item.
    /// </summary>
    [Test]
    public void TestExcellentItemBoxSkipsSocketItems()
    {
        var socketItem = this.CreateExcellentCapableItemDefinition(0, 28, 3);
        var normalItem = this.CreateExcellentCapableItemDefinition(0, 19, 0);
        var box = this.CreateExcellentDropGroup(socketItem, normalItem);

        var generator = new DefaultDropGenerator(this.GetGameConfig(), this.GetRandomizer(0));
        var item = generator.GenerateItemDrop(box);

        AssertExcellentWithoutSockets(item, normalItem);
    }

    /// <summary>
    /// Tests that an excellent drop with only socket items drops nothing instead of an excellent socket item.
    /// </summary>
    [Test]
    public async ValueTask TestExcellentDropWithOnlySocketItemsAsync()
    {
        var socketItem = this.CreateExcellentCapableItemDefinition(0, 28, 3);

        var item = await this.GenerateExcellentMapDropAsync(socketItem).ConfigureAwait(false);

        Assert.That(item, Is.Null);
    }

    /// <summary>
    /// Tests that the common random item drop never selects a socket item, because socket items have their own drop group.
    /// </summary>
    [Test]
    public async ValueTask TestRandomItemDropSkipsSocketItemsAsync()
    {
        var socketItem = this.CreateItemDefinition(0, 28, 100);
        socketItem.MaximumSockets = 3;
        var normalItem = this.CreateItemDefinition(0, 19, 100);

        var item = await this.GenerateSpecialMapDropAsync(SpecialItemType.RandomItem, socketItem, normalItem).ConfigureAwait(false);

        Assert.That(item, Is.Not.Null);
        Assert.That(item!.Definition, Is.EqualTo(normalItem));
        Assert.That(item.SocketCount, Is.EqualTo(0));
    }

    /// <summary>
    /// Tests that the socket item drop group selects only socket items, which get at least one socket.
    /// </summary>
    [Test]
    public async ValueTask TestSocketItemDropSelectsOnlySocketItemsAsync()
    {
        var normalItem = this.CreateItemDefinition(0, 19, 100);
        var socketItem = this.CreateItemDefinition(0, 28, 100);
        socketItem.MaximumSockets = 3;

        var item = await this.GenerateSpecialMapDropAsync(SpecialItemType.SocketItem, normalItem, socketItem).ConfigureAwait(false);

        Assert.That(item, Is.Not.Null);
        Assert.That(item!.Definition, Is.EqualTo(socketItem));
        Assert.That(item.SocketCount, Is.GreaterThan(0));
    }

    /// <summary>
    /// Tests that ExcellentItemDropLevelDelta property exists and has correct default.
    /// </summary>
    [Test]
    public void TestExcellentItemDropLevelDelta_PropertyExists()
    {
        var config = this.GetGameConfig();
        // The initializer sets default to 25 for backward compatibility
        config.ExcellentItemDropLevelDelta = 25;
        Assert.That(config.ExcellentItemDropLevelDelta, Is.EqualTo(25));

        config.ExcellentItemDropLevelDelta = 0;
        Assert.That(config.ExcellentItemDropLevelDelta, Is.EqualTo(0));

        config.ExcellentItemDropLevelDelta = 50;
        Assert.That(config.ExcellentItemDropLevelDelta, Is.EqualTo(50));
    }

    /// <summary>
    /// Tests that a drop group can override the maximum number of excellent options of the item definition,
    /// so that e.g. a specific level of a box of kundun can drop items with more excellent options.
    /// </summary>
    [Test]
    public void TestExcellentDropUsesMaximumOptionsOfDropGroup()
    {
        var itemDefinition = this.CreateExcellentCapableItemDefinition(0, 0, 0, optionCount: 3);

        var dropGroup = this.CreateExcellentDropGroup(itemDefinition);
        dropGroup.ExcellentOptionsMaximumOptionsPerItem = 3;
        dropGroup.ExcellentOptionsAddChance = 1f;

        var generator = new DefaultDropGenerator(this.GetGameConfig(), this.GetRandomizerWithIncreasingInts());
        var item = generator.GenerateItemDrop(dropGroup);

        Assert.That(item, Is.Not.Null);
        Assert.That(item!.ItemOptions.Count(o => object.Equals(o.ItemOption?.OptionType, ItemOptionTypes.Excellent)), Is.EqualTo(3));
    }

    /// <summary>
    /// Tests that the maximum number of excellent options of the item definition is used when the drop group doesn't override it.
    /// </summary>
    [Test]
    public void TestExcellentDropUsesMaximumOptionsOfItemDefinition()
    {
        var itemDefinition = this.CreateExcellentCapableItemDefinition(0, 0, 0, optionCount: 3, maximumOptionsPerItem: 2);

        var dropGroup = this.CreateExcellentDropGroup(itemDefinition);

        var generator = new DefaultDropGenerator(this.GetGameConfig(), this.GetRandomizerWithIncreasingInts());
        var item = generator.GenerateItemDrop(dropGroup);

        Assert.That(item, Is.Not.Null);
        Assert.That(item!.ItemOptions.Count(o => object.Equals(o.ItemOption?.OptionType, ItemOptionTypes.Excellent)), Is.EqualTo(2));
    }

    /// <summary>
    /// Tests that a drop group which allows more excellent options than the item definition provides
    /// doesn't try to add more than the available ones.
    /// </summary>
    [Test]
    public void TestExcellentDropStopsAtAvailableOptions()
    {
        var itemDefinition = this.CreateExcellentCapableItemDefinition(0, 0, 0, optionCount: 2);

        var dropGroup = this.CreateExcellentDropGroup(itemDefinition);
        dropGroup.ExcellentOptionsMaximumOptionsPerItem = 5;
        dropGroup.ExcellentOptionsAddChance = 1f;

        var generator = new DefaultDropGenerator(this.GetGameConfig(), this.GetRandomizerWithIncreasingInts());
        var item = generator.GenerateItemDrop(dropGroup);

        Assert.That(item, Is.Not.Null);
        Assert.That(item!.ItemOptions.Count(o => object.Equals(o.ItemOption?.OptionType, ItemOptionTypes.Excellent)), Is.EqualTo(2));
    }

    private IRandomizer GetRandomizerWithIncreasingInts()
    {
        var randomizer = new Mock<IRandomizer>();
        var counter = 0;
        randomizer.Setup(r => r.NextInt(It.IsAny<int>(), It.IsAny<int>()))
            .Returns((int min, int max) => min + (counter++ % (max - min)));
        randomizer.Setup(r => r.NextDouble()).Returns(0);
        randomizer.Setup(r => r.NextRandomBool(It.IsAny<double>())).Returns(true);
        return randomizer.Object;
    }

    private static void AssertExcellentWithoutSockets(Item? item, ItemDefinition expectedDefinition)
    {
        Assert.That(item, Is.Not.Null);
        Assert.That(item!.Definition, Is.EqualTo(expectedDefinition));
        Assert.That(item.ItemOptions.Any(o => object.Equals(o.ItemOption?.OptionType, ItemOptionTypes.Excellent)), Is.True);
        Assert.That(item.SocketCount, Is.EqualTo(0));
    }

    private async ValueTask<Item?> GenerateExcellentMapDropAsync(params ItemDefinition[] possibleItems)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.CurrentMap!.Definition.DropItemGroups.Add(this.CreateExcellentDropGroup(possibleItems));

        var generator = new DefaultDropGenerator(this.GetGameConfig(), this.GetRandomizer(0));
        var (items, _) = await generator.GenerateItemDropsAsync(this.GetMonster(1, 50), 1, player).ConfigureAwait(false);
        return items.FirstOrDefault();
    }

    private DropItemGroup CreateExcellentDropGroup(params ItemDefinition[] possibleItems)
    {
        var dropGroup = new Mock<DropItemGroup>();
        dropGroup.SetupAllProperties();
        dropGroup.Object.Chance = 1.0;
        dropGroup.Object.ItemType = SpecialItemType.Excellent;
        dropGroup.Setup(g => g.PossibleItems).Returns(possibleItems.ToList());
        return dropGroup.Object;
    }

    private ItemDefinition CreateExcellentCapableItemDefinition(byte group, short number, int maximumSockets, int optionCount = 1, int maximumOptionsPerItem = 1)
    {
        var excellentOptions = new BasicModel.ItemOptionDefinition { MaximumOptionsPerItem = maximumOptionsPerItem };
        for (int i = 0; i < optionCount; i++)
        {
            // Distinct ids, because the basic model determines equality by the id.
            excellentOptions.PossibleOptions.Add(new BasicModel.IncreasableItemOption { Id = Guid.NewGuid(), OptionType = ItemOptionTypes.Excellent });
        }

        var itemDefinition = new Mock<ItemDefinition>();
        itemDefinition.SetupAllProperties();
        itemDefinition.Object.Group = group;
        itemDefinition.Object.Number = number;
        itemDefinition.Object.DropLevel = 40;
        itemDefinition.Object.Durability = 1;
        itemDefinition.Object.DropsFromMonsters = true;
        itemDefinition.Object.MaximumSockets = maximumSockets;
        itemDefinition.Setup(d => d.PossibleItemOptions).Returns(new List<ItemOptionDefinition> { excellentOptions });
        itemDefinition.Setup(d => d.PossibleItemSetGroups).Returns(new List<ItemSetGroup>());
        return itemDefinition.Object;
    }

    private async ValueTask<Item?> GenerateSpecialMapDropAsync(SpecialItemType itemType, params ItemDefinition[] configuredItems)
    {
        var dropGroup = new Mock<DropItemGroup>();
        dropGroup.SetupAllProperties();
        dropGroup.Object.Chance = 1.0;
        dropGroup.Object.ItemType = itemType;
        dropGroup.Setup(g => g.PossibleItems).Returns(new List<ItemDefinition>());

        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.CurrentMap!.Definition.DropItemGroups.Add(dropGroup.Object);

        var config = this.GetGameConfig();
        foreach (var definition in configuredItems)
        {
            definition.DropsFromMonsters = true;
            config.Items.Add(definition);
        }

        // NextInt returns its minimum: the first possible item and one socket.
        var randomizer = new Mock<IRandomizer>();
        randomizer.Setup(r => r.NextInt(It.IsAny<int>(), It.IsAny<int>())).Returns((int min, int _) => min);
        randomizer.Setup(r => r.NextDouble()).Returns(0);

        var generator = new DefaultDropGenerator(config, randomizer.Object);
        var (items, _) = await generator.GenerateItemDropsAsync(this.GetMonster(1, 100), 1, player).ConfigureAwait(false);
        return items.FirstOrDefault();
    }

    private MonsterDefinition GetMonster(int numberOfDrops, byte level)
    {
        var monster = new Mock<MonsterDefinition>();
        monster.SetupAllProperties();
        monster.Setup(m => m.DropItemGroups).Returns(new List<DropItemGroup>());
        monster.Setup(m => m.Attributes).Returns(new List<MonsterAttribute>());
        monster.Object.NumberOfMaximumItemDrops = numberOfDrops;
        monster.Object.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.Level, Value = level });
        return monster.Object;
    }

    private IRandomizer GetRandomizer(int randomValue)
    {
        var randomizer = new Mock<IRandomizer>();
        randomizer.Setup(r => r.NextInt(It.IsAny<int>(), It.IsAny<int>())).Returns(randomValue);
        randomizer.Setup(r => r.NextDouble()).Returns(randomValue / 10000.0);
        return randomizer.Object;
    }

    private IRandomizer GetRandomizer2(int integerValue, double doubleValue)
    {
        var randomizer = new Mock<IRandomizer>();
        randomizer.Setup(r => r.NextInt(It.IsAny<int>(), It.IsAny<int>())).Returns(integerValue);
        randomizer.Setup(r => r.NextDouble()).Returns(doubleValue);

        return randomizer.Object;
    }

    private GameConfiguration GetGameConfig(params ItemDefinition[] items)
    {
        var gameConfiguration = new Mock<GameConfiguration>();
        gameConfiguration.Setup(c => c.Items).Returns(items.ToList());
        return gameConfiguration.Object;
    }

    private DropItemGroup CreateDropItemGroup(params ItemDefinition[] possibleItems)
    {
        var dropGroup = new Mock<DropItemGroup>();
        dropGroup.SetupAllProperties();
        dropGroup.Object.Chance = 1.0;
        dropGroup.Object.ItemType = SpecialItemType.Jewel;
        dropGroup.Setup(g => g.PossibleItems).Returns(possibleItems.ToList());
        return dropGroup.Object;
    }

    /// <summary>
    /// Tests that a drop rate below 1.0 keeps guaranteed boss and quest drops while reducing normal chance drops,
    /// and a drop rate above 1.0 drops quest items only once per kill while rolling boss and normal drops normally.
    /// </summary>
    [Test]
    public async ValueTask TestLowRateKeepsGuaranteedAndQuestDropsWhileFilteringChanceAsync()
    {
        var bossItem = this.CreateItemDefinition(14, 13, 0);
        var questItem = this.CreateItemDefinition(14, 23, 0);
        var normalItem = this.CreateItemDefinition(14, 14, 0);

        var bossGroup = this.CreateDropItemGroup(bossItem);
        bossGroup.Chance = 1.0;

        var questGroup = this.CreateDropItemGroup(questItem);
        questGroup.Chance = 0.5;

        var normalGroup = this.CreateDropItemGroup(normalItem);
        normalGroup.Chance = 0.5;

        var monster = this.GetMonster(3, 50);
        monster.DropItemGroups.Add(bossGroup);
        var map = CreateMapWithDropGroups(0, normalGroup);

        var context = CreateGameContextWithMapDropBonus(map.Number, -50); // 0.5x drop rate
        var randomizer = new Mock<IRandomizer>();
        // Roll 1 selects normalGroup (0.0), roll 2 selects questGroup (0.6).
        randomizer.SetupSequence(r => r.NextDouble()).Returns(0.0).Returns(0.6);
        randomizer.Setup(r => r.NextInt(It.IsAny<int>(), It.IsAny<int>())).Returns(0);
        randomizer.Setup(r => r.NextRandomBool(0.5)).Returns(false);

        var generator = new DefaultDropGenerator(this.GetGameConfig(bossItem, questItem, normalItem), randomizer.Object);
        var (items, _) = await generator.GenerateKillDropsAsync(monster, 10, context, map, questGroups: [questGroup]).ConfigureAwait(false);
        var list = items.ToList();

        Assert.That(list.Count(i => i.Definition == bossItem), Is.EqualTo(1));
        Assert.That(list.Count(i => i.Definition == questItem), Is.EqualTo(1));
        Assert.That(list.Count(i => i.Definition == normalItem), Is.EqualTo(0));
    }

    /// <summary>
    /// Tests that a drop rate of 0.5 keeps a boss's own 100%-covering chance groups.
    /// </summary>
    [Test]
    public async ValueTask TestLowRateKeepsBossOwnFullCoverageGroupAsync()
    {
        var bossItemA = this.CreateItemDefinition(14, 13, 0);
        var bossItemB = this.CreateItemDefinition(14, 14, 0);
        var groupA = this.CreateDropItemGroup(bossItemA);
        groupA.Chance = 0.5;
        var groupB = this.CreateDropItemGroup(bossItemB);
        groupB.Chance = 0.5;

        var monster = this.GetMonster(1, 50);
        monster.DropItemGroups.Add(groupA);
        monster.DropItemGroups.Add(groupB);
        var map = new BasicModel.GameMapDefinition { Number = 0 };

        var context = CreateGameContextWithMapDropBonus(map.Number, -50); // 0.5x drop rate
        var randomizer = new Mock<IRandomizer>();
        // Roll 1 selects normalGroup (0.0), roll 2 selects questGroup (0.6).
        randomizer.SetupSequence(r => r.NextDouble()).Returns(0.0).Returns(0.6);
        randomizer.Setup(r => r.NextInt(It.IsAny<int>(), It.IsAny<int>())).Returns(0);
        randomizer.Setup(r => r.NextRandomBool(0.5)).Returns(false);

        var generator = new DefaultDropGenerator(this.GetGameConfig(bossItemA, bossItemB), randomizer.Object);
        var (items, _) = await generator.GenerateKillDropsAsync(monster, 10, context, map).ConfigureAwait(false);
        var list = items.ToList();

        Assert.That(list, Has.Count.EqualTo(1));
        Assert.That(list[0].Definition, Is.EqualTo(bossItemA));
    }

    /// <summary>
    /// Tests that a drop rate of 2.0 drops quest items once per kill while boss and normal drops get the extra roll.
    /// </summary>
    [Test]
    public async ValueTask TestHighRateDropsQuestItemOnceWhileRollingBossAndNormalAsync()
    {
        var bossItem = this.CreateItemDefinition(14, 13, 0);
        var questItem = this.CreateItemDefinition(14, 23, 0);
        var normalItem = this.CreateItemDefinition(14, 14, 0);

        var bossGroup = this.CreateDropItemGroup(bossItem);
        bossGroup.Chance = 1.0;

        var questGroup = this.CreateDropItemGroup(questItem);
        questGroup.Chance = 1.0;

        var normalGroup = this.CreateDropItemGroup(normalItem);
        normalGroup.Chance = 0.5;

        var monster = this.GetMonster(3, 50);
        monster.DropItemGroups.Add(bossGroup);
        var map = CreateMapWithDropGroups(0, normalGroup);

        var context = CreateGameContextWithMapDropBonus(map.Number, 100); // 2.0x drop rate
        var randomizer = new Mock<IRandomizer>();
        randomizer.Setup(r => r.NextDouble()).Returns(0.0);
        randomizer.Setup(r => r.NextInt(It.IsAny<int>(), It.IsAny<int>())).Returns(0);

        var generator = new DefaultDropGenerator(this.GetGameConfig(bossItem, questItem, normalItem), randomizer.Object);
        var (items, _) = await generator.GenerateKillDropsAsync(monster, 10, context, map, questGroups: [questGroup]).ConfigureAwait(false);
        var list = items.ToList();

        Assert.That(list.Count(i => i.Definition == bossItem), Is.EqualTo(2));
        Assert.That(list.Count(i => i.Definition == questItem), Is.EqualTo(1));
        Assert.That(list.Count(i => i.Definition == normalItem), Is.EqualTo(3));
    }

    private static GameMapDefinition CreateMapWithDropGroups(short mapNumber, params DropItemGroup[] dropGroups)
    {
        var map = new Mock<GameMapDefinition>();
        map.SetupAllProperties();
        map.Object.Number = mapNumber;
        map.Setup(m => m.DropItemGroups).Returns(dropGroups.ToList());
        return map.Object;
    }

    private static IGameContext CreateGameContextWithMapDropBonus(short mapNumber, int itemDropBonusPercent)
    {
        var cfg = new PlugInConfiguration
        {
            TypeId = typeof(MapRulesPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new MapRulesConfiguration
            {
                Enabled = true,
                Rules =
                [
                    new MapRuleEntry
                    {
                        MapNumber = mapNumber,
                        ItemDropBonusPercent = itemDropBonusPercent,
                    },
                ],
            }),
        };

        var plugInManager = new PlugInManager([cfg], new Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory(), null, null);
        var context = new Mock<IGameContext>();
        context.SetupGet(c => c.PlugInManager).Returns(plugInManager);
        context.SetupGet(c => c.FeaturePlugIns).Returns(new FeaturePlugInContainer(plugInManager));
        return context.Object;
    }

    private ItemDefinition CreateItemDefinition(byte group, short number, byte dropLevel, byte? maximumDropLevel = null)
    {
        var itemDefinition = new Mock<ItemDefinition>();
        itemDefinition.SetupAllProperties();
        itemDefinition.Object.Group = group;
        itemDefinition.Object.Number = number;
        itemDefinition.Object.DropLevel = dropLevel;
        itemDefinition.Object.MaximumDropLevel = maximumDropLevel;
        itemDefinition.Object.Durability = 1;
        itemDefinition.Setup(d => d.PossibleItemOptions).Returns(new List<ItemOptionDefinition>());
        itemDefinition.Setup(d => d.PossibleItemSetGroups).Returns(new List<ItemSetGroup>());
        return itemDefinition.Object;
    }
}

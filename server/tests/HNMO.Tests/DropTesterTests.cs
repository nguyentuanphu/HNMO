// <copyright file="DropTesterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.DropRules;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests for the <see cref="DropTester"/>.
/// </summary>
[TestFixture]
public class DropTesterTests
{
    /// <summary>With a fixed random source, the numbers are exact: 30 % jewels, 50 % Zen, the rest nothing.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task CountsItemsZenAndNothingAsync()
    {
        var game = new TestGame();

        var result = await new DropTester(game.Context, CreateCyclingRandomizer()).RunAsync(game.Monster, game.Map, 10).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result.Kills, Is.EqualTo(1000));
            Assert.That(result.Items, Has.Count.EqualTo(1));
            Assert.That(result.Items[0].Definition, Is.SameAs(game.Jewel));
            Assert.That(result.Items[0].Count, Is.EqualTo(300));
            Assert.That(result.KillsWithZen, Is.EqualTo(500));

            // A monster of level 10 gives 145 experience to a character of level 10; the game adds 7.
            Assert.That(result.TotalZen, Is.EqualTo(500 * (145 + 7)));
            Assert.That(result.KillsWithNothing, Is.EqualTo(200));
        });
    }

    /// <summary>The server's experience rate doesn't change the Zen, like in the game.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ExperienceRateDoesNotChangeTheZenAsync()
    {
        var game = new TestGame(experienceRate: 100);

        var result = await new DropTester(game.Context, CreateCyclingRandomizer()).RunAsync(game.Monster, game.Map, 10).ConfigureAwait(false);

        // 145.83 × 100 = 14583, and back without the rate: 146.
        Assert.That(result.TotalZen, Is.EqualTo(500 * (146 + 7)));
    }

    /// <summary>
    /// The test reaches nothing of the game server but its settings: the strict mock throws at any other access, for
    /// example to the database, the maps, the players or the server's own drop generator. The settings stay as they
    /// are, and the items are temporary ones without a serial.
    /// </summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ChangesNothingAsync()
    {
        var game = new TestGame();
        var seen = new List<Item>();
        var plugIn = new CollectingPlugIn(seen);
        game.PlugIns.RegisterPlugInAtPlugInPoint<IMonsterItemDropPlugIn>(plugIn);
        var before = game.Describe();

        await new DropTester(game.Context, CreateCyclingRandomizer()).RunAsync(game.Monster, game.Map, 10).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(game.Describe(), Is.EqualTo(before));
            Assert.That(seen, Has.Count.EqualTo(300));
            Assert.That(seen, Has.All.TypeOf<TemporaryItem>());
            Assert.That(seen.Select(item => item.Serial), Has.All.Null);
            Assert.That(plugIn.RealDrops, Is.Zero, "a plug-in must not take it for a real kill");
        });
    }

    /// <summary>With the same random numbers, a real kill of a player and a tried one drop the same.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task DropsTheSameAsAKillOfAPlayerAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var map = player.CurrentMap!.Definition;
        var monster = TestGame.CreateMonster(3);
        monster.DropItemGroups.Add(TestGame.CreateGroup(0.3, SpecialItemType.Jewel, TestGame.CreateItem(14, 13), TestGame.CreateItem(14, 14)));
        map.DropItemGroups.Add(TestGame.CreateGroup(0.4, SpecialItemType.Money));
        var real = new DefaultDropGenerator(gameContext.Configuration, CreateSeededRandomizer(7));
        var tried = new DefaultDropGenerator(gameContext.Configuration, CreateSeededRandomizer(7));

        for (var kill = 0; kill < 200; kill++)
        {
            var (realItems, realMoney) = await real.GenerateItemDropsAsync(monster, 100, player).ConfigureAwait(false);
            var (triedItems, triedMoney) = await tried.GenerateKillDropsAsync(monster, 100, gameContext, map).ConfigureAwait(false);

            Assert.That(triedItems.Select(item => item.Definition!.Number), Is.EqualTo(realItems.Select(item => item.Definition!.Number)));
            Assert.That(triedMoney, Is.EqualTo(realMoney));
        }
    }

    /// <summary>The bonus of the killer to the item drop rate gives more items, but no more money.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task OwnItemDropBonusOfTheKillerCountsAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var monster = TestGame.CreateMonster(1);
        monster.DropItemGroups.Add(TestGame.CreateGroup(1, SpecialItemType.Jewel, TestGame.CreateItem(14, 13)));
        var generator = new DefaultDropGenerator(gameContext.Configuration, CreateSeededRandomizer(7));
        var (normal, _) = await generator.GenerateItemDropsAsync(monster, 100, player).ConfigureAwait(false);
        Assert.That(normal.Count(), Is.EqualTo(1));

        player.Attributes!.AddElement(new ConstantElement(1), Stats.BonusItemDropRate);

        var (more, _) = await generator.GenerateItemDropsAsync(monster, 100, player).ConfigureAwait(false);
        Assert.That(more.Count(), Is.EqualTo(2));
    }

    /// <summary>The options of the items are counted, excellent items are told apart, and their options are listed.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ExcellentItemsAreToldApartAsync()
    {
        var game = new TestGame();
        var sword = TestGame.CreateItem(0, 0);
        var options = new BasicModel.ItemOptionDefinition { Id = Guid.NewGuid(), MaximumOptionsPerItem = 1 };
        var option = new BasicModel.IncreasableItemOption { Id = Guid.NewGuid(), Number = 3, OptionType = ItemOptionTypes.Excellent };
        options.PossibleOptions.Add(option);
        sword.PossibleItemOptions.Add(options);
        var monster = TestGame.CreateMonster(1);
        monster.DropItemGroups.Add(TestGame.CreateGroup(1, SpecialItemType.Excellent, sword));

        var result = await new DropTester(game.Context, CreateCyclingRandomizer()).RunAsync(monster, game.Map, 10, 20).ConfigureAwait(false);

        Assert.That(result.Items, Has.Count.EqualTo(1));
        Assert.That(result.Items[0].IsExcellent, Is.True);
        Assert.That(result.Items[0].Count, Is.EqualTo(20));
        Assert.That(result.Items[0].ExcellentOptions, Is.EqualTo(new[] { ((IncreasableItemOption)option, 20) }));
    }

    /// <summary>The card pieces of the MuRummy event are part of the test when the event is on, with its own chance.</summary>
    /// <param name="isOn">Whether the event is on.</param>
    /// <param name="isSeasonNine">Whether it's the realm of Season 9, the only one with MuRummy.</param>
    /// <returns>The async task.</returns>
    [TestCase(true, true)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    public async Task ExtraDropsOfEventsAreIncludedAsync(bool isOn, bool isSeasonNine)
    {
        var game = new TestGame();
        game.Configuration.Items.Add(TestGame.CreateItem(14, 215));
        game.PlugIns.RegisterPlugInAtPlugInPoint<IAttackableGotKilledPlugIn>(new S6EventsPlugIn
        {
            Configuration = new S6EventsConfiguration { Enabled = isOn, MuRummyEnabled = true, MuRummyCardPieceDropRatePer10k = 1 },
            IsSeasonNineRealm = () => isSeasonNine,
        });

        // The random source always gives the smallest whole number, so every kill wins the piece.
        var result = await new DropTester(game.Context, CreateCyclingRandomizer()).RunAsync(game.Monster, game.Map, 10, 10).ConfigureAwait(false);

        Assert.That(result.Items.FirstOrDefault(item => item.Definition.Number == 215)?.Count ?? 0, Is.EqualTo(isOn && isSeasonNine ? 10 : 0));
    }

    /// <summary>
    /// A golden monster drops a Lucky Coin in 10 % of the kills, besides its sure box. Other monsters, a chance of 0,
    /// a switched off exchange and switched off events give none.
    /// </summary>
    /// <param name="monsterNumber">The number of the monster.</param>
    /// <param name="chance">The chance per 10,000 kills; -1: the default.</param>
    /// <param name="isOn">Whether the events are on.</param>
    /// <param name="exchangeIsOn">Whether the exchange of the coins is on.</param>
    /// <param name="expected">The expected coins in 1000 kills.</param>
    /// <returns>The async task.</returns>
    [TestCase((short)43, -1, true, true, 100)]
    [TestCase((short)83, -1, true, true, 100)]
    [TestCase((short)502, -1, true, true, 100)]
    [TestCase((short)43, 5000, true, true, 500)]
    [TestCase((short)43, 0, true, true, 0)]
    [TestCase((short)43, -1, false, true, 0)]
    [TestCase((short)43, -1, true, false, 0)]
    [TestCase((short)44, -1, true, true, 0)]
    public async Task GoldenMonstersDropLuckyCoinsAsync(short monsterNumber, int chance, bool isOn, bool exchangeIsOn, int expected)
    {
        var game = new TestGame();
        game.Configuration.Items.Add(TestGame.CreateItem(14, 100));
        var box = TestGame.CreateItem(14, 11);
        game.Configuration.Items.Add(box);
        var boxGroup = new BasicModel.DropItemGroup { Chance = 1 };
        boxGroup.PossibleItems.Add(box);
        var monster = TestGame.CreateMonster(1, monsterNumber);
        monster.DropItemGroups.Add(boxGroup);
        var settings = new S6EventsConfiguration { Enabled = isOn, LuckyCoinEnabled = exchangeIsOn, MuRummyEnabled = false };
        settings.LuckyCoinDropRatePer10k = chance < 0 ? settings.LuckyCoinDropRatePer10k : chance;
        game.PlugIns.RegisterPlugInAtPlugInPoint<IAttackableGotKilledPlugIn>(new S6EventsPlugIn { Configuration = settings });

        var result = await new DropTester(game.Context, CreateSeededRandomizer(7)).RunAsync(monster, game.Map, 10).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result.Items.FirstOrDefault(item => item.Definition.Number == 100)?.Count ?? 0, Is.EqualTo(expected).Within(expected == 0 ? 0 : 45));
            Assert.That(result.Items.Single(item => item.Definition == box).Count, Is.EqualTo(1000));
        });
    }

    /// <summary>A Devil Square gives no Zen, and in Chaos Castle single kills can't be tried.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task FollowsTheRulesOfMiniGamesAsync()
    {
        var game = new TestGame();
        var miniGame = new BasicModel.MiniGameDefinition { Id = Guid.NewGuid(), Type = MiniGameType.DevilSquare, Entrance = new BasicModel.ExitGate { Map = game.Map } };
        game.Configuration.MiniGameDefinitions.Add(miniGame);
        var tester = new DropTester(game.Context, CreateCyclingRandomizer());

        var result = await tester.RunAsync(game.Monster, game.Map, 10).ConfigureAwait(false);
        Assert.That(result.TotalZen, Is.Zero);
        Assert.That(result.KillsWithNothing, Is.EqualTo(700));

        miniGame.Type = MiniGameType.ChaosCastle;
        Assert.That(DropTester.IsSupported(game.Configuration, game.Map), Is.False);
        Assert.ThrowsAsync<NotSupportedException>(async () => await tester.RunAsync(game.Monster, game.Map, 10).ConfigureAwait(false));
    }

    /// <summary>There is a fixed limit, and a test can be stopped.</summary>
    [Test]
    public void HasALimitAndCanBeStopped()
    {
        var game = new TestGame();
        var tester = new DropTester(game.Context, CreateCyclingRandomizer());
        Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await tester.RunAsync(game.Monster, game.Map, 10, DropTester.MaximumKills + 1).ConfigureAwait(false));
        Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await tester.RunAsync(game.Monster, game.Map, 10, 0).ConfigureAwait(false));
        Assert.ThrowsAsync<OperationCanceledException>(async () => await tester.RunAsync(game.Monster, game.Map, 10, 10, new CancellationToken(true)).ConfigureAwait(false));
    }

    /// <summary>A monster is tried where it lives; one without a fixed place can be tried on every map.</summary>
    [Test]
    public void OffersTheMapsOfTheMonster()
    {
        var game = new TestGame();
        var other = new BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Number = 2, Name = "Devias" };
        game.Configuration.Maps.Add(other);

        Assert.That(DropTester.GetMaps(game.Configuration, game.Monster), Is.EqualTo(new[] { game.Map }));
        Assert.That(DropTester.GetMaps(game.Configuration, TestGame.CreateMonster(1, 99)), Is.EqualTo(new[] { game.Map, other }));
    }

    /// <summary>A random source whose decimal numbers run through 0.05, 0.15 ... 0.95; whole numbers are the smallest.</summary>
    private static IRandomizer CreateCyclingRandomizer()
    {
        var calls = 0;
        var randomizer = new Mock<IRandomizer>();
        randomizer.Setup(r => r.NextDouble()).Returns(() => ((calls++ % 10) / 10.0) + 0.05);
        randomizer.Setup(r => r.NextInt(It.IsAny<int>(), It.IsAny<int>())).Returns((int min, int _) => min);
        return randomizer.Object;
    }

    private static IRandomizer CreateSeededRandomizer(int seed)
    {
        var random = new Random(seed);
        var randomizer = new Mock<IRandomizer>();
        randomizer.Setup(r => r.NextDouble()).Returns(() => random.NextDouble());
        randomizer.Setup(r => r.NextInt(It.IsAny<int>(), It.IsAny<int>())).Returns((int min, int max) => random.Next(min, max));
        return randomizer.Object;
    }

    /// <summary>A game server of which only the settings can be reached.</summary>
    private sealed class TestGame
    {
        public TestGame(float experienceRate = 1)
        {
            this.Jewel = CreateItem(14, 13);
            this.Configuration.Items.Add(this.Jewel);
            this.Monster = CreateMonster(1);
            this.Monster.DropItemGroups.Add(CreateGroup(0.3, SpecialItemType.Jewel, this.Jewel));
            this.Configuration.Monsters.Add(this.Monster);
            this.Map.DropItemGroups.Add(CreateGroup(0.5, SpecialItemType.Money));
            this.Map.MonsterSpawns.Add(new BasicModel.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = this.Monster });
            this.Configuration.Maps.Add(this.Map);

            var context = new Mock<IGameServerContext>(MockBehavior.Strict);
            context.SetupGet(c => c.Configuration).Returns(this.Configuration);
            context.SetupGet(c => c.PlugInManager).Returns(this.PlugIns);
            context.SetupGet(c => c.FeaturePlugIns).Returns(new FeaturePlugInContainer(this.PlugIns));
            context.SetupGet(c => c.ExperienceRate).Returns(experienceRate);
            context.SetupGet(c => c.Id).Returns(251);
            this.Context = context.Object;
        }

        public IGameServerContext Context { get; }

        public GameConfiguration Configuration { get; } = new BasicModel.GameConfiguration();

        public PlugInManager PlugIns { get; } = new(null, NullLoggerFactory.Instance, null, null);

        public GameMapDefinition Map { get; } = new BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Number = 1, Name = "Dungeon", ExpMultiplier = 1 };

        public MonsterDefinition Monster { get; }

        public ItemDefinition Jewel { get; }

        public static MonsterDefinition CreateMonster(int drops, short number = 5)
        {
            var monster = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Number = number, Designation = "Hell Hound", ObjectKind = NpcObjectKind.Monster, NumberOfMaximumItemDrops = drops };
            monster.Attributes.Add(new BasicModel.MonsterAttribute { Id = Guid.NewGuid(), AttributeDefinition = Stats.Level, Value = 10 });
            return monster;
        }

        public static ItemDefinition CreateItem(byte group, short number)
            => new BasicModel.ItemDefinition { Id = Guid.NewGuid(), Group = group, Number = number, Name = $"Item {number}", Durability = 1, Width = 1, Height = 1 };

        public static DropItemGroup CreateGroup(double chance, SpecialItemType type, params ItemDefinition[] items)
        {
            var group = new BasicModel.DropItemGroup { Id = Guid.NewGuid(), Chance = chance, ItemType = type };
            foreach (var item in items)
            {
                group.PossibleItems.Add(item);
            }

            return group;
        }

        /// <summary>Everything the drops are made of, as text.</summary>
        public string Describe() => string.Join(
            "|",
            this.Configuration.Items.Count,
            this.Configuration.DropItemGroups.Count,
            this.Configuration.PlugInConfigurations.Count,
            string.Join(",", this.Configuration.Items.Select(item => $"{item.Group}:{item.Number}:{item.PossibleItemOptions.Count}:{item.PossibleItemSetGroups.Count}")),
            string.Join(",", this.Monster.DropItemGroups.Concat(this.Map.DropItemGroups).Select(group => $"{group.Chance}:{group.ItemType}:{group.PossibleItems.Count}")));
    }

    /// <summary>Sees every item like a drop rule, without taking one back.</summary>
    [System.Runtime.InteropServices.Guid("5A0C5E61-3F0B-4C1B-9B55-6B1D7C1E2F90")]
    private sealed class CollectingPlugIn(List<Item> items) : IMonsterItemDropPlugIn, IItemDropRule
    {
        public int RealDrops { get; private set; }

        public void ItemDropping(HNMO.GameLogic.NPC.AttackableNpcBase monster, Player killer, Item item, System.ComponentModel.CancelEventArgs eventArgs) => this.RealDrops++;

        public bool IsDropCancelled(IGameContext gameContext, Item item, IRandomizer randomizer)
        {
            items.Add(item);
            return false;
        }
    }
}

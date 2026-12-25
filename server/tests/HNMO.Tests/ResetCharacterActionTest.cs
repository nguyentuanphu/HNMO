// <copyright file="ResetCharacterActionTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Moq;

/// <summary>
/// Tests for <see cref="ResetCharacterAction"/>.
/// </summary>
[TestFixture]
public class ResetCharacterActionTest
{
    /// <summary>
    /// Verifies that reset is rejected when required items are missing, without charging zen.
    /// </summary>
    [Test]
    public async Task NotEnoughItemsRejectsResetAndKeepsZenAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Attributes![Stats.Level] = 400;
        player.Money = 1_000;

        var requiredItem = new ItemDefinition { Name = "Jewel of Creation", Group = 14, Number = 22, Width = 1, Height = 1 };
        var configuration = this.CreateConfiguration(requiredItem);
        player.GameContext.FeaturePlugIns.AddPlugIn(new ResetFeaturePlugIn { Configuration = configuration }, true);

        await AddRequiredItemsAsync(player, requiredItem, 1).ConfigureAwait(false);
        var action = new ResetCharacterAction(player, await CreateResetNpcAsync(player).ConfigureAwait(false));

        await action.ResetCharacterAsync().ConfigureAwait(false);

        Assert.That((int)player.Attributes[Stats.Resets], Is.EqualTo(0));
        Assert.That(player.Money, Is.EqualTo(1_000));
        Assert.That(player.Inventory!.Items.Count(i => i.Definition == requiredItem), Is.EqualTo(1));
    }

    /// <summary>
    /// Verifies that the reset doesn't ask for more than the realm's highest level (Classic ends at 350, the setting says 400).
    /// </summary>
    [Test]
    public async Task TheRealmsHighestLevelIsEnoughAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.MaximumLevel = 350;
        player.Attributes![Stats.Level] = 349;
        player.Money = 10_000;
        player.GameContext.FeaturePlugIns.AddPlugIn(new ResetFeaturePlugIn { Configuration = this.CreateConfigurationWithoutItem() }, true);
        var action = new ResetCharacterAction(player, await CreateResetNpcAsync(player).ConfigureAwait(false));

        await action.ResetCharacterAsync().ConfigureAwait(false);
        Assert.That((int)player.Attributes[Stats.Resets], Is.EqualTo(0));

        player.Attributes[Stats.Level] = 350;
        await action.ResetCharacterAsync().ConfigureAwait(false);
        Assert.That((int)player.Attributes[Stats.Resets], Is.EqualTo(1));
    }

    /// <summary>
    /// Verifies that reset consumes configured zen and required items when all conditions are met.
    /// </summary>
    [Test]
    public async Task EnoughItemsAndZenConsumesCostsOnceAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Attributes![Stats.Level] = 400;
        player.Money = 1_000;

        var requiredItem = new ItemDefinition { Name = "Jewel of Creation", Group = 14, Number = 22, Width = 1, Height = 1 };
        var configuration = this.CreateConfiguration(requiredItem);
        player.GameContext.FeaturePlugIns.AddPlugIn(new ResetFeaturePlugIn { Configuration = configuration }, true);

        await AddRequiredItemsAsync(player, requiredItem, 2).ConfigureAwait(false);
        Assert.That(player.Level, Is.EqualTo(400));
        Assert.That(player.Money, Is.EqualTo(1_000));
        Assert.That(
            player.Inventory!.Items.Count(i => i.Definition is { } definition && definition.Group == requiredItem.Group && definition.Number == requiredItem.Number),
            Is.EqualTo(2));
        var progression = ResetProgressionCalculator.Calculate((int)player.Attributes[Stats.Resets], (int)player.Attributes[Stats.PointsPerReset], configuration);
        Assert.That(progression.RequiredItemAmount, Is.EqualTo(2));
        Assert.That(progression.RequiredZen, Is.EqualTo(500));
        var action = new ResetCharacterAction(player, await CreateResetNpcAsync(player).ConfigureAwait(false));

        await action.ResetCharacterAsync().ConfigureAwait(false);

        Assert.That((int)player.Attributes[Stats.Resets], Is.EqualTo(1));
        Assert.That(player.Money, Is.EqualTo(500));
        Assert.That(player.Inventory!.Items.Count(i => i.Definition == requiredItem), Is.EqualTo(0));
        Assert.That(player.SelectedCharacter!.LevelUpPoints, Is.EqualTo(800));
        Assert.That((int)player.Attributes[Stats.Level], Is.EqualTo(1));
    }

    /// <summary>
    /// Verifies cumulative point replacement across multiple resets when point tiers are configured.
    /// </summary>
    [Test]
    public async Task ReplacePointsUsesCumulativeTierTotalAcrossResetsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Attributes![Stats.Level] = 400;
        player.Money = 2_000;

        var requiredItem = new ItemDefinition { Name = "Jewel of Creation", Group = 14, Number = 22, Width = 1, Height = 1 };
        var configuration = this.CreateConfiguration(requiredItem);
        player.GameContext.FeaturePlugIns.AddPlugIn(new ResetFeaturePlugIn { Configuration = configuration }, true);

        await AddRequiredItemsAsync(player, requiredItem, 4).ConfigureAwait(false);
        var action = new ResetCharacterAction(player, await CreateResetNpcAsync(player).ConfigureAwait(false));

        await action.ResetCharacterAsync().ConfigureAwait(false);
        Assert.That((int)player.Attributes[Stats.Resets], Is.EqualTo(1));
        Assert.That(player.SelectedCharacter!.LevelUpPoints, Is.EqualTo(800));
        Assert.That(player.Money, Is.EqualTo(1_500));

        player.Attributes[Stats.Level] = 400;
        await action.ResetCharacterAsync().ConfigureAwait(false);

        Assert.That((int)player.Attributes[Stats.Resets], Is.EqualTo(2));
        Assert.That(player.SelectedCharacter!.LevelUpPoints, Is.EqualTo(1_600));
        Assert.That(player.Money, Is.EqualTo(500));
    }

    /// <summary>
    /// Verifies add mode behavior when replace mode is disabled.
    /// </summary>
    [Test]
    public async Task TieredPointsAreAddedWhenReplaceIsDisabledAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Attributes![Stats.Level] = 400;
        player.Money = 1_000;
        player.SelectedCharacter!.LevelUpPoints = 1_000;

        var requiredItem = new ItemDefinition { Name = "Jewel of Creation", Group = 14, Number = 22, Width = 1, Height = 1 };
        var configuration = this.CreateConfiguration(requiredItem);
        configuration.ReplacePointsPerReset = false;
        player.GameContext.FeaturePlugIns.AddPlugIn(new ResetFeaturePlugIn { Configuration = configuration }, true);

        await AddRequiredItemsAsync(player, requiredItem, 2).ConfigureAwait(false);
        var action = new ResetCharacterAction(player, await CreateResetNpcAsync(player).ConfigureAwait(false));

        await action.ResetCharacterAsync().ConfigureAwait(false);

        Assert.That((int)player.Attributes[Stats.Resets], Is.EqualTo(1));
        Assert.That(player.SelectedCharacter!.LevelUpPoints, Is.EqualTo(1_800));
    }

    /// <summary>
    /// A reset which moves the character home puts it on a walkable landing point of the home map's spawn gate.
    /// Before, the point was picked without the terrain: with only (12, 11) walkable among the gate's 9 landing
    /// points, 5 resets in a row landed on a blocked one.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MoveHomePutsTheCharacterOnAWalkableCellOfTheSpawnGateAsync()
    {
        var gameConfiguration = PlayerTestHelper.CreateGameConfiguration();
        var mapDefinition = gameConfiguration.Maps.First();
        for (int x = 10; x <= 12; x++)
        {
            for (int y = 10; y <= 12; y++)
            {
                mapDefinition.TerrainData![3 + (y * 256) + x] = x == 12 && y == 11 ? (byte)0 : (byte)4;
            }
        }

        mapDefinition.ExitGates.Add(new HNMO.Persistence.BasicModel.ExitGate { Id = Guid.NewGuid(), Map = mapDefinition, X1 = 10, Y1 = 10, X2 = 13, Y2 = 13, IsSpawnGate = true });
        var mapInitializer = new MapInitializer(gameConfiguration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(gameConfiguration, new InMemoryPersistenceContextProvider(), mapInitializer, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        Mock.Get(player.SelectedCharacter!.CharacterClass!).Setup(c => c.HomeMap).Returns(mapDefinition);

        var requiredItem = new ItemDefinition { Name = "Jewel of Creation", Group = 14, Number = 22, Width = 1, Height = 1 };
        var configuration = this.CreateConfiguration(requiredItem);
        configuration.MoveHome = true;
        player.GameContext.FeaturePlugIns.AddPlugIn(new ResetFeaturePlugIn { Configuration = configuration }, true);
        const int resets = 5;
        await AddRequiredItemsAsync(player, requiredItem, 2 * resets).ConfigureAwait(false);
        player.Money = 100_000;
        var action = new ResetCharacterAction(player, await CreateResetNpcAsync(player).ConfigureAwait(false));

        for (var reset = 1; reset <= resets; reset++)
        {
            player.Attributes![Stats.Level] = 400;
            player.SelectedCharacter.PositionX = 0;
            player.SelectedCharacter.PositionY = 0;

            await action.ResetCharacterAsync().ConfigureAwait(false);

            Assert.That((int)player.Attributes[Stats.Resets], Is.EqualTo(reset));
            Assert.That(new Point(player.SelectedCharacter.PositionX, player.SelectedCharacter.PositionY), Is.EqualTo(new Point(12, 11)), $"reset {reset}");
        }
    }

    /// <summary>
    /// A reset to a level above 1 starts with the experience of that level. With 0, the character had to collect the
    /// experience of all lower levels again before its next level up.
    /// </summary>
    /// <param name="levelAfterReset">The configured level after the reset.</param>
    /// <returns>The task.</returns>
    [TestCase(1)]
    [TestCase(10)]
    public async Task ExperienceMatchesTheLevelAfterResetAsync(int levelAfterReset)
    {
        var (player, _) = await CreatePlayerWithHomeMapAsync().ConfigureAwait(false);
        player.SelectedCharacter!.Experience = player.GameContext.ExperienceTable[400] + 1234;
        var configuration = this.CreateConfigurationWithoutItem();
        configuration.LevelAfterReset = levelAfterReset;
        player.GameContext.FeaturePlugIns.AddPlugIn(new ResetFeaturePlugIn { Configuration = configuration }, true);

        await new ResetCharacterAction(player).ResetCharacterAsync().ConfigureAwait(false);

        var table = player.GameContext.ExperienceTable;
        Assert.That((int)player.Attributes![Stats.Level], Is.EqualTo(levelAfterReset));
        Assert.That(player.SelectedCharacter.Experience, Is.EqualTo(table[levelAfterReset]));
        Assert.That(player.SelectedCharacter.Experience, Is.LessThan(table[levelAfterReset + 1]));
        Assert.That(table[1], Is.EqualTo(0));

        await player.AddExperienceAsync((int)(table[levelAfterReset + 1] - table[levelAfterReset]) + 1, null).ConfigureAwait(false);
        Assert.That((int)player.Attributes[Stats.Level], Is.EqualTo(levelAfterReset + 1), "one level's experience is enough for the next level");
    }

    /// <summary>
    /// A reset which moves the character home without logging out warps the player to its home map. Before, only the
    /// saved position changed: the player stayed on its map, at the coordinates of the home map.
    /// </summary>
    /// <param name="atNpc">If set to <c>true</c>, the reset is done by talking to the reset NPC.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task MoveHomeWithoutLogoutWarpsToTheHomeMapAsync(bool atNpc)
    {
        var (player, homeGate) = await CreatePlayerWithHomeMapAsync().ConfigureAwait(false);
        var configuration = this.CreateConfigurationWithoutItem();
        configuration.MoveHome = true;
        player.GameContext.FeaturePlugIns.AddPlugIn(new ResetFeaturePlugIn { Configuration = configuration }, true);

        if (atNpc)
        {
            var npc = await CreateResetNpcAsync(player).ConfigureAwait(false);
            player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerTalkToNpcPlugIn>(new ResetCharacterNpcPlugin { Configuration = new NpcTalkPlugInConfiguration { Npc = npc.Definition } });
            await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);
        }
        else
        {
            await new ResetCharacterAction(player).ResetCharacterAsync().ConfigureAwait(false);
        }

        Assert.Multiple(() =>
        {
            Assert.That((int)player.Attributes![Stats.Resets], Is.EqualTo(1));
            Assert.That(player.SelectedCharacter!.CurrentMap, Is.SameAs(homeGate.Map));
            Assert.That(player.SelectedCharacter.PositionX, Is.InRange(homeGate.X1, homeGate.X2));
            Assert.That(player.SelectedCharacter.PositionY, Is.InRange(homeGate.Y1, homeGate.Y2));
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.ChangingMap), "the client still has to load the map");
            Assert.That(player.OpenedNpc, Is.Null);
        });
        Mock.Get(player.ViewPlugIns.GetPlugIn<IMapChangePlugIn>()!).Verify(p => p.MapChangeAsync(), Times.Once);
    }

    /// <summary>
    /// A reset which moves the character home and logs out only saves the position at home, where the character
    /// enters the game the next time.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MoveHomeWithLogoutSavesTheHomePositionAsync()
    {
        var (player, homeGate) = await CreatePlayerWithHomeMapAsync().ConfigureAwait(false);
        var configuration = this.CreateConfigurationWithoutItem();
        configuration.MoveHome = true;
        configuration.LogOut = true;
        player.GameContext.FeaturePlugIns.AddPlugIn(new ResetFeaturePlugIn { Configuration = configuration }, true);
        var character = player.SelectedCharacter!;
        var mapChange = Mock.Get(player.ViewPlugIns.GetPlugIn<IMapChangePlugIn>()!);

        await new ResetCharacterAction(player).ResetCharacterAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(character.LevelUpPoints, Is.EqualTo(800));
            Assert.That(character.CurrentMap, Is.SameAs(homeGate.Map));
            Assert.That(character.PositionX, Is.InRange(homeGate.X1, homeGate.X2));
            Assert.That(character.PositionY, Is.InRange(homeGate.Y1, homeGate.Y2));
            Assert.That(player.SelectedCharacter, Is.Null);
        });
        mapChange.Verify(p => p.MapChangeAsync(), Times.Never);
    }

    private static async ValueTask<(Player Player, ExitGate HomeGate)> CreatePlayerWithHomeMapAsync()
    {
        var gameConfiguration = PlayerTestHelper.CreateGameConfiguration();
        gameConfiguration.MaximumLevel = 400;
        var homeMap = new Mock<GameMapDefinition>();
        homeMap.SetupAllProperties();
        homeMap.Setup(m => m.DropItemGroups).Returns(new List<DropItemGroup>());
        homeMap.Setup(m => m.MonsterSpawns).Returns(new List<MonsterSpawnArea>());
        homeMap.Setup(m => m.ExitGates).Returns(new List<ExitGate>());
        homeMap.Object.Number = 1;
        homeMap.Object.TerrainData = new byte[ushort.MaxValue + 3];
        var homeGate = new HNMO.Persistence.BasicModel.ExitGate { Id = Guid.NewGuid(), Map = homeMap.Object, X1 = 130, Y1 = 120, X2 = 132, Y2 = 122, IsSpawnGate = true };
        homeMap.Object.ExitGates.Add(homeGate);
        gameConfiguration.Maps.Add(homeMap.Object);

        var mapInitializer = new MapInitializer(gameConfiguration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(gameConfiguration, new InMemoryPersistenceContextProvider(), mapInitializer, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Attributes![Stats.Level] = 400;
        player.Money = 1_000;
        Mock.Get(player.SelectedCharacter!.CharacterClass!).Setup(c => c.HomeMap).Returns(homeMap.Object);
        return (player, homeGate);
    }

    private static async ValueTask AddRequiredItemsAsync(Player player, ItemDefinition requiredItem, int count)
    {
        for (byte i = 0; i < count; i++)
        {
            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = requiredItem;
            item.Durability = 1;
            var added = await player.Inventory!.AddItemAsync(item).ConfigureAwait(false);
            Assert.That(added, Is.True);
        }
    }

    private static async ValueTask<NonPlayerCharacter> CreateResetNpcAsync(Player player)
    {
        var spawnArea = new MonsterSpawnArea
        {
            X1 = 125,
            X2 = 125,
            Y1 = 125,
            Y2 = 125,
        };

        var definition = new HNMO.Persistence.BasicModel.MonsterDefinition
        {
            Number = ResetCharacterNpcPlugin.LeoTheHelperNumber,
            ObjectKind = NpcObjectKind.PassiveNpc,
            Designation = "Reset Helper",
        };

        var map = await player.GameContext.GetMapAsync(0).ConfigureAwait(false)
                  ?? throw new InvalidOperationException("Could not resolve map 0 for NPC test setup.");
        return new NonPlayerCharacter(spawnArea, definition, map);
    }

    private ResetConfiguration CreateConfigurationWithoutItem()
    {
        var configuration = this.CreateConfiguration(null);
        configuration.ItemCostTiers = [];
        return configuration;
    }

    private ResetConfiguration CreateConfiguration(ItemDefinition? requiredItem)
    {
        return new ResetConfiguration
        {
            RequiredLevel = 400,
            LevelAfterReset = 1,
            RequiredMoney = 500,
            MultiplyRequiredMoneyByResetCount = true,
            RequiredResetItem = requiredItem,
            ItemCostTiers =
            [
                new() { MinimumResetCount = 1, RequiredItemAmount = 2 },
            ],
            PointsTiers =
            [
                new() { MinimumResetCount = 1, PointsGranted = 800 },
            ],
            MoveHome = false,
            LogOut = false,
            ResetStats = false,
            ReplacePointsPerReset = true,
        };
    }
}

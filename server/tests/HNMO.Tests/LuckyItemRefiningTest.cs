// <copyright file="LuckyItemRefiningTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.Views.NPC;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// Tests the refining of lucky armors at David, and the two jewels which it gives, with the season 6 data.
/// </summary>
[TestFixture]
public class LuckyItemRefiningTest
{
    private const byte JewelSlot = 20;
    private const byte ArmorSlot = 30;

    private GameConfiguration _gameConfiguration = null!;

    private IGameContext _gameContext = null!;

    private SimpleCraftingSettings _settings = null!;

    /// <summary>
    /// Sets up the test environment by initializing the season 6 configuration data.
    /// </summary>
    /// <returns>The task.</returns>
    [OneTimeSetUp]
    public async ValueTask SetupAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(0, false).ConfigureAwait(false);
        this._gameConfiguration = (await contextProvider.CreateNewConfigurationContext().GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var mapInitializer = new MapInitializer(this._gameConfiguration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(this._gameConfiguration, contextProvider, mapInitializer, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        this._gameContext = gameContext;

        var david = this._gameConfiguration.Monsters.Single(m => m.NpcWindow == NpcWindow.CombineLuckyItem);
        this._settings = david.ItemCraftings.Single(c => c.Number == 52).SimpleCraftingSettings!;
    }

    /// <summary>An unworn armor has the high rate, a worn one the low rate, and one without durability isn't accepted.</summary>
    /// <param name="durability">The durability of the armor.</param>
    /// <param name="expectedRate">The expected rate; <c>null</c>, if the armor isn't accepted.</param>
    /// <returns>The task.</returns>
    [TestCase(255, 60)]
    [TestCase(254, 10)]
    [TestCase(1, 10)]
    [TestCase(0, null)]
    public async ValueTask TheRateDependsOnTheDurabilityAsync(int durability, int? expectedRate)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(this._gameContext).ConfigureAwait(false);
        await player.TemporaryStorage!.AddItemAsync(this.CreateItem(player, 8, 62, durability)).ConfigureAwait(false);

        var preview = new LuckyItemRefiningCrafting(this._settings).GetPreview(player);

        Assert.That((int?)preview?.SuccessRate, Is.EqualTo(expectedRate));
    }

    /// <summary>The refining uses the armor up, and gives one of the two jewels when it succeeds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask TheArmorBecomesOneOfTheTwoJewelsAsync()
    {
        var results = new Dictionary<short, int>();
        var failures = 0;
        for (var i = 0; i < 200; i++)
        {
            var player = await PlayerTestHelper.CreatePlayerAsync(this._gameContext).ConfigureAwait(false);
            await player.TemporaryStorage!.AddItemAsync(this.CreateItem(player, 11, 72, 255)).ConfigureAwait(false);

            var (result, item) = await new LuckyItemRefiningCrafting(this._settings).DoMixAsync(player, 0).ConfigureAwait(false);

            if (result != CraftingResult.Success)
            {
                Assert.That(result, Is.EqualTo(CraftingResult.Failed));
                Assert.That(player.TemporaryStorage.Items, Is.Empty);
                failures++;
                continue;
            }

            Assert.That(player.TemporaryStorage.Items, Is.EquivalentTo(new[] { item }));
            Assert.That(item!.Definition!.Group, Is.EqualTo(14));
            Assert.That(item.Durability, Is.EqualTo(1));
            results[item.Definition.Number] = results.GetValueOrDefault(item.Definition.Number) + 1;
        }

        Assert.That(results.Keys, Is.EquivalentTo(new short[] { 160, 161 }));
        Assert.That(failures, Is.Positive);
    }

    /// <summary>A regular armor and two lucky armors aren't accepted, and nothing is used up.</summary>
    /// <param name="numbers">The numbers of the armors.</param>
    /// <returns>The task.</returns>
    [TestCase((short)5)]
    [TestCase((short)62, (short)63)]
    public async ValueTask OtherItemsAreNotAcceptedAsync(params short[] numbers)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(this._gameContext).ConfigureAwait(false);
        foreach (var number in numbers)
        {
            await player.TemporaryStorage!.AddItemAsync(this.CreateItem(player, 11, number, 255)).ConfigureAwait(false);
        }

        var (result, item) = await new LuckyItemRefiningCrafting(this._settings).DoMixAsync(player, 0).ConfigureAwait(false);

        Assert.That(result, Is.Not.EqualTo(CraftingResult.Success).And.Not.EqualTo(CraftingResult.Failed));
        Assert.That(item, Is.Null);
        Assert.That(player.TemporaryStorage!.Items.Count(), Is.EqualTo(numbers.Length));
    }

    /// <summary>The jewel of extension fills up a worn lucky armor, and isn't used up when it has nothing to do.</summary>
    /// <param name="group">The group of the armor.</param>
    /// <param name="number">The number of the armor.</param>
    /// <param name="durability">The durability of the armor.</param>
    /// <param name="restoredDurability">The durability which a jewel restores.</param>
    /// <param name="expected">The expected durability; <c>null</c>, if the jewel isn't used.</param>
    /// <returns>The task.</returns>
    [TestCase(8, 62, 1, 255, 255)]
    [TestCase(8, 62, 254, 255, 255)]
    [TestCase(8, 62, 10, 50, 60)]
    [TestCase(8, 62, 255, 255, null)]
    [TestCase(8, 62, 0, 255, null)]
    [TestCase(8, 5, 1, 255, null)]
    public async ValueTask ExtensionRestoresTheDurabilityAsync(int group, int number, int durability, int restoredDurability, int? expected)
    {
        var handler = new ExtensionJewelConsumeHandlerPlugIn { Configuration = new ExtensionJewelConsumeHandlerPlugInConfiguration { RestoredDurability = restoredDurability } };
        var (used, armor, jewel) = await this.UseJewelAsync(handler, 160, (byte)group, (short)number, durability).ConfigureAwait(false);

        Assert.That(used, Is.EqualTo(expected is not null));
        Assert.That(armor.Durability, Is.EqualTo(expected ?? durability));
        Assert.That(jewel.Durability, Is.EqualTo(expected is null ? 1 : 0));
    }

    /// <summary>The jewel of elevation adds one harmony option to a lucky armor, and is used up when it fails, too.</summary>
    /// <param name="successChance">The success chance.</param>
    /// <param name="expectedOptions">The expected number of options.</param>
    /// <returns>The task.</returns>
    [TestCase(1.0, 1)]
    [TestCase(0.0, 0)]
    public async ValueTask ElevationAddsAHarmonyOptionAsync(double successChance, int expectedOptions)
    {
        var handler = new ElevationJewelConsumeHandlerPlugIn();
        Assert.That(handler.Configuration!.SuccessChance, Is.EqualTo(new HarmonyJewelConsumeHandlerPlugIn().Configuration!.SuccessChance));
        var configuration = (ItemUpgradeConfiguration)handler.CreateDefaultConfig();
        configuration.SuccessChance = successChance;
        handler.Configuration = configuration;

        var (used, armor, jewel) = await this.UseJewelAsync(handler, 161, 8, 62, 255).ConfigureAwait(false);

        Assert.That(used, Is.True);
        Assert.That(jewel.Durability, Is.Zero);
        Assert.That(armor.ItemOptions.Count(o => o.ItemOption!.OptionType == ItemOptionTypes.HarmonyOption), Is.EqualTo(expectedOptions));
    }

    /// <summary>A regular armor takes no jewel of elevation, and a lucky armor no jewel of harmony.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask ElevationAndHarmonyHaveTheirOwnItemsAsync()
    {
        var elevation = await this.UseJewelAsync(new ElevationJewelConsumeHandlerPlugIn(), 161, 8, 5, 20).ConfigureAwait(false);
        var harmony = await this.UseJewelAsync(new HarmonyJewelConsumeHandlerPlugIn(), 42, 8, 62, 255).ConfigureAwait(false);

        Assert.That(elevation.Used, Is.False);
        Assert.That(harmony.Used, Is.False);
        Assert.That(harmony.Jewel.Durability, Is.EqualTo(1));
    }

    private async ValueTask<(bool Used, Item Armor, Item Jewel)> UseJewelAsync(IItemConsumeHandlerPlugIn handler, short jewelNumber, byte group, short number, int durability)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(this._gameContext).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        var jewel = this.CreateItem(player, 14, jewelNumber, 1);
        var armor = this.CreateItem(player, group, number, durability);
        Assert.That(await player.Inventory!.AddItemAsync(JewelSlot, jewel).ConfigureAwait(false), Is.True);
        Assert.That(await player.Inventory.AddItemAsync(ArmorSlot, armor).ConfigureAwait(false), Is.True);
        var used = await handler.ConsumeItemAsync(player, jewel, armor, FruitUsage.Undefined).ConfigureAwait(false);
        return (used, armor, jewel);
    }

    private Item CreateItem(Player player, byte group, short number, int durability)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = this._gameConfiguration.Items.Single(i => i.Group == group && i.Number == number);
        item.Durability = durability;
        return item;
    }
}

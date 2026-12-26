// <copyright file="ReferenceCraftingAndSetRulesTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests the rate of the item upgrades for excellent and level 380 items, the excellent option of the 3rd level wings,
/// and the set bonus of the lucky armors, on the data of a new Season 6 database.
/// </summary>
[TestFixture]
public class ReferenceCraftingAndSetRulesTest
{
    private GameConfiguration _gameConfiguration = null!;

    private IGameContext _gameContext = null!;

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
    }

    /// <summary>
    /// The +10 upgrade takes 10 % off for an excellent item and for a level 380 item, but only once for an item which is both.
    /// </summary>
    /// <param name="isGuardian">Whether the item can have the level 380 option.</param>
    /// <param name="isExcellent">Whether the item is excellent.</param>
    /// <param name="hasLuck">Whether the item has luck (+25 %).</param>
    /// <returns>The success rate.</returns>
    [TestCase(false, false, false, ExpectedResult = 60)]
    [TestCase(false, true, false, ExpectedResult = 50)]
    [TestCase(true, false, false, ExpectedResult = 50)]
    [TestCase(true, true, false, ExpectedResult = 50)]
    [TestCase(true, true, true, ExpectedResult = 75)]
    public async ValueTask<int> UpgradeRateTakesOneDeductionAsync(bool isGuardian, bool isExcellent, bool hasLuck)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(this._gameContext).ConfigureAwait(false);
        var definition = this._gameConfiguration.Items.First(i => i.Group == 0 && i.MaximumItemLevel >= 15 && HasOption(i, ItemOptionTypes.GuardianOption) == isGuardian && HasOption(i, ItemOptionTypes.Excellent) && i.MaximumSockets == 0);
        var item = await AddItemAsync(player, definition, 9).ConfigureAwait(false);
        if (isExcellent)
        {
            AddOption(item, ItemOptionTypes.Excellent);
        }

        if (hasLuck)
        {
            AddOption(item, ItemOptionTypes.Luck);
        }

        await AddItemAsync(player, this.GetItem(12, 15), 0).ConfigureAwait(false);
        await AddItemAsync(player, this.GetItem(14, 13), 0).ConfigureAwait(false);
        await AddItemAsync(player, this.GetItem(14, 14), 0).ConfigureAwait(false);
        var settings = this.GetChaosMachineCrafting(3).SimpleCraftingSettings!;

        var result = new SimpleItemCraftingHandler(settings).TryGetRequiredItems(player, out _, out var successRate);

        Assert.That(result, Is.Null);
        return successRate;
    }

    /// <summary>
    /// Additions (instead of deductions) which a host set still add up.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask AdditionsStillAddUpAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(this._gameContext).ConfigureAwait(false);
        var definition = this._gameConfiguration.Items.First(i => i.Group == 0 && HasOption(i, ItemOptionTypes.GuardianOption) && HasOption(i, ItemOptionTypes.Excellent) && i.MaximumSockets == 0);
        AddOption(await AddItemAsync(player, definition, 9).ConfigureAwait(false), ItemOptionTypes.Excellent);
        var settings = new BasicModel.SimpleCraftingSettings { SuccessPercent = 10, SuccessPercentageAdditionForExcellentItem = 3, SuccessPercentageAdditionForGuardianItem = 4 };
        var requiredItem = new BasicModel.ItemCraftingRequiredItem { MinimumAmount = 1, MaximumAmount = 1, MaximumItemLevel = 15 };
        requiredItem.PossibleItems.Add(definition);
        settings.RequiredItems.Add(requiredItem);

        new SimpleItemCraftingHandler(settings).TryGetRequiredItems(player, out _, out var successRate);

        Assert.That(successRate, Is.EqualTo(17));
    }

    /// <summary>
    /// The chance in the settings is the chance of the 3rd level wings to get one of the options; with 0, the built-in
    /// chance of about 5 % stays (Season 9, or a host who doesn't want the new one).
    /// </summary>
    /// <param name="chance">The chance in the settings, or <c>null</c> for the one of the database.</param>
    /// <param name="minimum">The least number of 20000 wings with an option.</param>
    /// <param name="maximum">The biggest number of 20000 wings with an option.</param>
    /// <returns>The task.</returns>
    [TestCase(null, 1750, 2250)]
    [TestCase(0, 850, 1150)]
    [TestCase(100, 20000, 20000)]
    public async Task ThirdWingsExcellentOptionChanceAsync(int? chance, int minimum, int maximum)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(this._gameContext).ConfigureAwait(false);
        var settings = this.GetChaosMachineCrafting(39).SimpleCraftingSettings!;
        if (chance is { } value)
        {
            settings = new BasicModel.SimpleCraftingSettings { ResultItemExcellentOptionChance = (byte)value };
        }

        var handler = new ExposedThirdWingsCrafting(settings);
        var wing = this.GetItem(12, 36);
        var counts = new Dictionary<int, int>();
        for (var i = 0; i < 20000; i++)
        {
            var item = new BasicModel.Item { Definition = wing, Durability = 1 };
            handler.AddExcellentOptions(item, player);
            Assert.That(item.ItemOptions, Has.Count.LessThanOrEqualTo(1));
            if (item.ItemOptions.SingleOrDefault()?.ItemOption is { } option)
            {
                var index = wing.PossibleItemOptions.First(o => o.PossibleOptions.Any(p => p.OptionType == ItemOptionTypes.Wing)).PossibleOptions.ToList().IndexOf(option);
                counts[index] = counts.GetValueOrDefault(index) + 1;
            }
        }

        Assert.That(counts.Values.Sum(), Is.InRange(minimum, maximum));
        Assert.That(counts.Keys, Is.EquivalentTo(new[] { 0, 1, 2, 3 }));
        Assert.That(counts[1], Is.LessThan(counts[2]), "full reflect stays the rarest option");
    }

    /// <summary>
    /// Lucky armors give the bonus of their set: from two items on one option less than there are items, and all options
    /// for the complete set. They don't count as a complete set of a level, which a master skill needs.
    /// </summary>
    /// <param name="number">The item number of the armors.</param>
    /// <param name="count">The number of equipped items.</param>
    /// <param name="expectedOptions">The number of options which take effect.</param>
    /// <param name="expectedHealth">The bonus of maximum health.</param>
    /// <param name="expectedDefenseIgnore">The bonus of the chance to ignore defense.</param>
    [TestCase(62, 1, 0, 0f, 0f)]
    [TestCase(62, 2, 1, 30f, 0f)]
    [TestCase(62, 4, 3, 30f, 0f)]
    [TestCase(62, 5, 8, 30f, 0f)]
    [TestCase(67, 5, 8, 50f, 0.05f)]
    [TestCase(71, 3, 2, 50f, 0f)]
    [TestCase(71, 4, 8, 50f, 0.05f)]
    [TestCase(72, 4, 8, 50f, 0.05f)]
    public void LuckyArmorsGiveTheirSetBonus(int number, int count, int expectedOptions, float expectedHealth, float expectedDefenseIgnore)
    {
        var items = this._gameConfiguration.Items
            .Where(i => i.Group is >= 7 and <= 11 && i.Number == number)
            .OrderBy(i => i.Group)
            .Take(count)
            .Select(definition => (Item)new BasicModel.Item { Definition = definition, Durability = 255 })
            .ToList();
        Assert.That(items, Has.Count.EqualTo(count));
        var attributes = new AttributeSystem([], [], []);
        attributes.AddElement(new SimpleElement(100f, AggregateType.AddRaw), Stats.ArmorSetDefenseBonus);

        var powerUps = new ItemPowerUpFactory(new NullLogger<ItemPowerUpFactory>(), this._gameConfiguration).GetSetPowerUps(items, attributes, this._gameConfiguration).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(powerUps, Has.Count.EqualTo(expectedOptions), "one power-up per option, none for the complete set of a level");
            Assert.That(attributes[Stats.MaximumHealth], Is.EqualTo(expectedHealth));
            Assert.That(attributes[Stats.DefenseIgnoreChance], Is.EqualTo(expectedDefenseIgnore).Within(0.0001f));
            Assert.That(items.Any(i => i.IsAncient()), Is.False);
        });
    }

    private static bool HasOption(ItemDefinition definition, ItemOptionType type)
        => definition.PossibleItemOptions.Any(o => o.PossibleOptions.Any(p => p.OptionType == type));

    private static void AddOption(Item item, ItemOptionType type)
        => item.ItemOptions.Add(new BasicModel.ItemOptionLink { ItemOption = item.Definition!.PossibleItemOptions.SelectMany(o => o.PossibleOptions).First(o => o.OptionType == type) });

    private static async ValueTask<Item> AddItemAsync(Player player, ItemDefinition definition, byte level)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = definition;
        item.Level = level;
        item.Durability = 1;
        Assert.That(await player.TemporaryStorage!.AddItemAsync(item).ConfigureAwait(false), Is.True);
        return item;
    }

    private ItemDefinition GetItem(byte group, short number) => this._gameConfiguration.Items.Single(i => i.Group == group && i.Number == number);

    private ItemCrafting GetChaosMachineCrafting(byte number)
        => this._gameConfiguration.Monsters.First(m => m.NpcWindow == NpcWindow.ChaosMachine).ItemCraftings.Single(c => c.Number == number);

    private sealed class ExposedThirdWingsCrafting : ThirdWingsCrafting
    {
        public ExposedThirdWingsCrafting(SimpleCraftingSettings settings)
            : base(settings)
        {
        }

        public void AddExcellentOptions(Item item, Player player) => this.AddRandomExcellentOptions(item, player);
    }
}

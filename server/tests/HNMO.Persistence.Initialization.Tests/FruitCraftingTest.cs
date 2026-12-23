// <copyright file="FruitCraftingTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;

/// <summary>
/// Tests the fruit crafting of the season 6 data: its crafting handler and the level table of its fruits.
/// </summary>
[TestFixture]
internal class FruitCraftingTest
{
    private const byte FruitCraftingNumber = 6;

    /// <summary>
    /// Tests that a new database has the fruit crafting with the simple crafting handler and the fruit level table.
    /// </summary>
    [Test]
    public async Task NewDatabaseHasFruitLevelTableAsync()
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;

        AssertFruitCrafting(GetFruitCrafting(gameConfiguration));
    }

    /// <summary>
    /// Tests that the update repairs a database which installed its first version: the fruit crafting loses the
    /// second wings crafting handler and gets the fruit level table. Applying it again changes nothing.
    /// </summary>
    [Test]
    public async Task PreviousVersionIsRepairedOnceAsync()
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        var crafting = GetFruitCrafting(gameConfiguration);
        var table = crafting.SimpleCraftingSettings!.ResultItemLevelTable!;

        // The state of the first version: the second wings handler, which created fruits with fixed level weights.
        crafting.ItemCraftingHandlerClassName = typeof(SecondWingsCrafting).FullName!;
        crafting.SimpleCraftingSettings.ResultItemLevelTable = null;
        crafting.SimpleCraftingSettings.ResultItems.Single().RandomMaximumLevel = 0;
        gameConfiguration.WeightedValueTables.Remove(table);
        var update = new FixChaosMixesPlugInSeason6();
        var entry = await GetInstalledEntryAsync(context, update).ConfigureAwait(false);
        entry.Version = 1;
        var tableCount = gameConfiguration.WeightedValueTables.Count;

        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        AssertFruitCrafting(crafting);
        Assert.That(gameConfiguration.WeightedValueTables, Has.Count.EqualTo(tableCount + 1));
        Assert.That(entry.Version, Is.EqualTo(update.Version));
    }

    /// <summary>
    /// Tests that the update keeps a level table which the fruit crafting already has, and its level range.
    /// </summary>
    [Test]
    public async Task UpdateKeepsOwnLevelTableAsync()
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        var settings = GetFruitCrafting(gameConfiguration).SimpleCraftingSettings!;
        var ownTable = context.CreateNew<WeightedValueTable>();
        gameConfiguration.WeightedValueTables.Add(ownTable);
        settings.ResultItemLevelTable = ownTable;
        settings.ResultItems.Single().RandomMaximumLevel = 2;
        var update = new FixChaosMixesPlugInSeason6();
        (await GetInstalledEntryAsync(context, update).ConfigureAwait(false)).Version = 1;

        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(settings.ResultItemLevelTable, Is.SameAs(ownTable));
        Assert.That(settings.ResultItems.Single().RandomMaximumLevel, Is.EqualTo(2));
    }

    /// <summary>
    /// Tests that the update repairs the fruit crafting of every chaos machine of a server which has two of them.
    /// </summary>
    [Test]
    public async Task UpdateSupportsTwoChaosMachinesAsync()
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        var crafting = GetFruitCrafting(gameConfiguration);
        crafting.SimpleCraftingSettings!.ResultItemLevelTable = null;
        var secondCrafting = context.CreateNew<ItemCrafting>();
        secondCrafting.Number = FruitCraftingNumber;
        secondCrafting.ItemCraftingHandlerClassName = string.Empty;
        secondCrafting.SimpleCraftingSettings = context.CreateNew<SimpleCraftingSettings>();
        var secondFruit = context.CreateNew<ItemCraftingResultItem>();
        secondFruit.ItemDefinition = crafting.SimpleCraftingSettings.ResultItems.Single().ItemDefinition;
        secondCrafting.SimpleCraftingSettings.ResultItems.Add(secondFruit);
        var secondMachine = context.CreateNew<MonsterDefinition>();
        secondMachine.NpcWindow = NpcWindow.ChaosMachine;
        secondMachine.ItemCraftings.Add(secondCrafting);
        gameConfiguration.Monsters.Add(secondMachine);

        await ApplyFromFirstVersionAsync(context, gameConfiguration).ConfigureAwait(false);

        AssertFruitCrafting(crafting);
        AssertFruitCrafting(secondCrafting);
    }

    /// <summary>
    /// Tests that the update does nothing on a server without a chaos machine or without the fruit crafting.
    /// </summary>
    /// <param name="hasMachine">Whether there is a chaos machine.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task UpdateSupportsAMissingFruitCraftingAsync(bool hasMachine)
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        var machine = gameConfiguration.Monsters.Single(m => m.NpcWindow == NpcWindow.ChaosMachine);
        machine.ItemCraftings.Remove(GetFruitCrafting(gameConfiguration));
        machine.NpcWindow = hasMachine ? NpcWindow.ChaosMachine : NpcWindow.Undefined;

        Assert.That(async () => await ApplyFromFirstVersionAsync(context, gameConfiguration).ConfigureAwait(false), Throws.Nothing);
    }

    /// <summary>
    /// Tests that the update only changes the levels of the fruits, not the ones of other results of the server owner.
    /// </summary>
    /// <param name="hasFruit">Whether the crafting still creates fruits.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task UpdateKeepsLevelsOfOtherResultsAsync(bool hasFruit)
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        var settings = GetFruitCrafting(gameConfiguration).SimpleCraftingSettings!;
        settings.ResultItemLevelTable = null;
        var fruit = settings.ResultItems.Single();
        fruit.RandomMaximumLevel = 0;
        var ownResult = context.CreateNew<ItemCraftingResultItem>();
        ownResult.ItemDefinition = gameConfiguration.Items.First(i => i is { Group: 0, Number: 0 });
        ownResult.RandomMinimumLevel = 7;
        ownResult.RandomMaximumLevel = 9;
        settings.ResultItems.Add(ownResult);
        if (!hasFruit)
        {
            settings.ResultItems.Remove(fruit);
        }

        await ApplyFromFirstVersionAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(ownResult.RandomMinimumLevel, Is.EqualTo(7));
        Assert.That(ownResult.RandomMaximumLevel, Is.EqualTo(9));
        Assert.That(settings.ResultItemLevelTable, hasFruit ? Is.Not.Null : Is.Null);
        Assert.That(fruit.RandomMaximumLevel, Is.EqualTo(hasFruit ? 4 : 0));
    }

    private static async Task ApplyFromFirstVersionAsync(IContext context, GameConfiguration gameConfiguration)
    {
        var update = new FixChaosMixesPlugInSeason6();
        (await GetInstalledEntryAsync(context, update).ConfigureAwait(false)).Version = 1;
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
    }

    private static void AssertFruitCrafting(ItemCrafting crafting)
    {
        var settings = crafting.SimpleCraftingSettings!;
        var resultItem = settings.ResultItems.Single();
        Assert.Multiple(() =>
        {
            Assert.That(crafting.ItemCraftingHandlerClassName, Is.Empty, "the simple crafting handler");
            Assert.That(resultItem.RandomMinimumLevel, Is.Zero);
            Assert.That(resultItem.RandomMaximumLevel, Is.EqualTo(4));
            Assert.That(settings.ResultItemLevelTable, Is.Not.Null);
            var weights = settings.ResultItemLevelTable!.Values.ToDictionary(v => v.Value, v => v.Weight);
            Assert.That(weights, Is.EquivalentTo(new Dictionary<int, double> { { 0, 30 }, { 1, 25 }, { 2, 20 }, { 3, 20 }, { 4, 5 } }));
        });
    }

    private static ItemCrafting GetFruitCrafting(GameConfiguration gameConfiguration)
    {
        return gameConfiguration.Monsters.Single(m => m.NpcWindow == NpcWindow.ChaosMachine).ItemCraftings.Single(c => c.Number == FruitCraftingNumber);
    }

    private static async Task<ConfigurationUpdate> GetInstalledEntryAsync(IContext context, IConfigurationUpdatePlugIn update)
    {
        return (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).Single(entry => entry.Key == update.Key);
    }

    private static async Task<(IContext Context, GameConfiguration GameConfiguration)> CreateSeason6ConfigurationAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        var context = provider.CreateNewContext();
        return (context, (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single());
    }
}

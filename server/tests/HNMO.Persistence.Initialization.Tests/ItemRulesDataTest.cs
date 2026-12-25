// <copyright file="ItemRulesDataTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.Initialization.VersionSeasonSix.Items;
using HNMO.Persistence.InMemory;

/// <summary>
/// Tests the item rule flags of the season 6 data (<see cref="ItemRules"/>).
/// </summary>
[TestFixture]
internal class ItemRulesDataTest
{
    private GameConfiguration _season6 = null!;

    /// <summary>
    /// Creates the season 6 data once for the tests which only read it.
    /// </summary>
    [OneTimeSetUp]
    public async Task CreateSeason6DataAsync()
    {
        this._season6 = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Tests that every listed item exists once in the season 6 data.
    /// </summary>
    [Test]
    public void EveryListedItemExists()
    {
        var gameConfiguration = this._season6;

        Assert.That(ItemRules.Rules.Select(rule => (rule.Group, rule.Number)), Is.Unique);
        foreach (var (group, number, _) in ItemRules.Rules)
        {
            Assert.That(gameConfiguration.Items.Count(item => item.Group == group && item.Number == number), Is.EqualTo(1), $"Item ({group},{number})");
        }
    }

    /// <summary>
    /// Tests that a new season 6 database contains the item rules.
    /// </summary>
    [Test]
    public void NewDatabaseContainsItemRules()
    {
        var gameConfiguration = this._season6;

        // Kris: a normal weapon allows everything.
        var kris = GetItem(gameConfiguration, 0, 0);
        Assert.That(new[] { kris.IsTradable, kris.IsDroppable, kris.IsStorable, kris.IsSellableToNpc, kris.IsPersonalStoreSellable, kris.IsRepairable }, Is.All.True);

        // Scroll of the Emperor: a quest item.
        var scroll = GetItem(gameConfiguration, 14, 23);
        Assert.That(scroll.IsTradable, Is.False);
        Assert.That(scroll.IsDroppable, Is.False);
        Assert.That(scroll.IsStorable, Is.False);
        Assert.That(scroll.IsPersonalStoreSellable, Is.False);
        Assert.That(scroll.IsRepairable, Is.False);

        // Potions can't be repaired: their durability is the number of pieces.
        Assert.That(GetItem(gameConfiguration, 14, 3).IsRepairable, Is.False);

        // The Wizards Ring is bound to the character, and its flags follow that.
        var wizardsRing = GetItem(gameConfiguration, 13, 20);
        Assert.That(wizardsRing.IsTradable, Is.False);
        Assert.That(wizardsRing.IsStorable, Is.False);
        Assert.That(wizardsRing.IsPersonalStoreSellable, Is.False);

        // The trainable pets stay repairable on the server.
        Assert.That(GetItem(gameConfiguration, 13, 4).IsRepairable, Is.True);
        Assert.That(GetItem(gameConfiguration, 13, 5).IsRepairable, Is.True);
    }

    /// <summary>
    /// Tests that the update sets the same rules on a database which was created before they existed.
    /// </summary>
    [Test]
    public async Task UpdateSetsItemRulesOnExistingDatabaseAsync()
    {
        var expected = this._season6;

        var contextProvider = new InMemoryPersistenceContextProvider();
        var dataInitialization = new VersionSeasonSix.DataInitialization(contextProvider, new NullLoggerFactory());
        await dataInitialization.CreateInitialDataAsync(1, true).ConfigureAwait(false);
        using var context = contextProvider.CreateNewContext();
        var gameConfiguration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        // The state after the database migration: every item allows everything.
        foreach (var item in gameConfiguration.Items)
        {
            item.IsTradable = item.IsDroppable = item.IsStorable = item.IsSellableToNpc = item.IsPersonalStoreSellable = item.IsRepairable = true;
        }

        await new AddItemRuleFlagsPlugIn().ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        foreach (var item in gameConfiguration.Items)
        {
            var expectedItem = GetItem(expected, item.Group, item.Number);
            Assert.That(Flags(item), Is.EqualTo(Flags(expectedItem)), $"Item ({item.Group},{item.Number})");
        }
    }

    /// <summary>
    /// The clients ask the server to put an item on the ground only when their item file allows it. It says the same as the
    /// server of every season.
    /// </summary>
    /// <param name="isClassic">If set, the data of Classic, else of Season 6.3 and Season 9.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ClientItemFileAllowsTheSameDropsAsync(bool isClassic)
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        IDataInitializationPlugIn initialization = isClassic
            ? new Version097d.DataInitialization(contextProvider, new NullLoggerFactory())
            : new VersionSeasonSix.DataInitialization(contextProvider, new NullLoggerFactory());
        await initialization.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = contextProvider.CreateNewContext();
        var gameConfiguration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        if (!isClassic)
        {
            // All items of Season 6.3 are in Season 9, too.
            await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        }

        var client = ReadClientDropRules();
        var different = gameConfiguration.Items
            .Where(item => client.TryGetValue((item.Group, item.Number), out var isDroppable) && isDroppable != item.IsDroppable)
            .Select(item => (item.Group, item.Number))
            .OrderBy(item => item)
            .ToList();
        Assert.That(different, Is.Empty);
    }

    /// <summary>
    /// An existing Season 9 database gets the same rule for the eggs and reward boxes, an item which a host made tradable is
    /// left alone, and the other seasons change nothing.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExistingSeasonNineKeepsEggsAndRewardBoxesInTheBagAsync()
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        var kept = SeasonNineKeptItemsUpdatePlugIn.KeptItems.Select(k => gameConfiguration.Items.Single(i => i.Group == k.Group && i.Number == k.Number)).ToList();
        Assert.That(kept.Any(i => i.IsDroppable || i.IsTradable), Is.False, "a new database");

        kept.ForEach(i => i.IsDroppable = true);
        kept[0].IsTradable = true;
        var others = gameConfiguration.Items.Except(kept).Select(i => i.IsDroppable).ToList();
        await new SeasonNineKeptItemsUpdatePlugIn(() => false).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        Assert.That(kept.All(i => i.IsDroppable), Is.True, "another season");

        await new SeasonNineKeptItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(kept[0].IsDroppable, Is.True, "made tradable by the host");
            Assert.That(kept.Skip(1).Any(i => i.IsDroppable), Is.False);
            Assert.That(gameConfiguration.Items.Except(kept).Select(i => i.IsDroppable), Is.EqualTo(others));
        });
    }

    private static Dictionary<(byte Group, short Number), bool> ReadClientDropRules([CallerFilePath] string path = "")
    {
        var folder = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", "..", "..", "client", "src", "bin", "Data", "Items"));
        var rules = new Dictionary<(byte, short), bool>();
        foreach (var file in Directory.EnumerateFiles(folder, "Group*.json"))
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            var group = document.RootElement.GetProperty("group").GetByte();
            foreach (var item in document.RootElement.GetProperty("items").EnumerateArray())
            {
                rules.Add((group, item.GetProperty("number").GetInt16()), !item.TryGetProperty("droppable", out var value) || value.GetBoolean());
            }
        }

        return rules;
    }

    private static (bool, bool, bool, bool, bool, bool) Flags(ItemDefinition item)
    {
        return (item.IsTradable, item.IsDroppable, item.IsStorable, item.IsSellableToNpc, item.IsPersonalStoreSellable, item.IsRepairable);
    }

    private static ItemDefinition GetItem(GameConfiguration gameConfiguration, byte group, short number)
    {
        return gameConfiguration.Items.Single(item => item.Group == group && item.Number == number);
    }

    private static async Task<GameConfiguration> CreateSeason6ConfigurationAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        var dataInitialization = new VersionSeasonSix.DataInitialization(contextProvider, new NullLoggerFactory());
        await dataInitialization.CreateInitialDataAsync(1, true).ConfigureAwait(false);

        using var context = contextProvider.CreateNewContext();
        return (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
    }
}

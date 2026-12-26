// <copyright file="LordsMixInitializationTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;

/// <summary>
/// Tests for the season 6 data of the Lord's Mix of the castle senior NPC.
/// </summary>
[TestFixture]
internal class LordsMixInitializationTest
{
    private const byte LordsMixNumber = 18;

    /// <summary>
    /// Tests that a new season 6 database has the Lord's Mix on the castle senior, limited to one mix per day.
    /// </summary>
    [Test]
    public async Task NewDatabaseHasLordsMixAsync()
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;

        AssertLordsMix(gameConfiguration);
        Assert.That(gameConfiguration.CastleSiegeConfiguration!.LordsMixEnabled, Is.True);
        Assert.That(gameConfiguration.CastleSiegeConfiguration!.LordsMixLimit, Is.EqualTo(1));
        Assert.That(gameConfiguration.CastleSiegeConfiguration.LordsMixLimitPeriod, Is.EqualTo(LordsMixLimitPeriod.Day));
    }

    /// <summary>
    /// Classic is created from the data of season 6, but nobody can combine there: the castle senior is switched off, and
    /// the update isn't for Classic.
    /// </summary>
    [Test]
    public async Task ClassicHasNoCastleSeniorAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        await new Version097d.DataInitialization(contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = contextProvider.CreateNewContext();
        var classic = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var seniors = classic.Monsters.Where(monster => monster.NpcWindow == NpcWindow.CastleSeniorNPC).ToList();
        Assert.That(seniors, Is.Not.Empty);
        Assert.That(seniors, Has.All.Matches<MonsterDefinition>(monster => !monster.IsActive));
        Assert.That(new AddLordsMixUpdatePlugIn().DataInitializationKey, Is.Not.EqualTo(Version097d.DataInitialization.Id));
    }

    /// <summary>
    /// Tests that the update adds the Lord's Mix and its limit to an existing database, and that applying it twice
    /// changes nothing.
    /// </summary>
    [Test]
    public async Task UpdateAddsLordsMixAsync()
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        var senior = GetSenior(gameConfiguration);
        var crafting = senior.ItemCraftings.Single(c => c.Number == LordsMixNumber);
        senior.ItemCraftings.Remove(crafting);
        gameConfiguration.WeightedValueTables.Remove(crafting.SimpleCraftingSettings!.ResultItemExcellentOptionCountTable!);
        gameConfiguration.CastleSiegeConfiguration!.LordsMixLimit = 0;
        gameConfiguration.CastleSiegeConfiguration.LordsMixLimitPeriod = LordsMixLimitPeriod.SiegeCycle;
        var tableCountBefore = gameConfiguration.WeightedValueTables.Count;

        var update = new AddLordsMixUpdatePlugIn();
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        AssertLordsMix(gameConfiguration);
        Assert.That(gameConfiguration.WeightedValueTables, Has.Count.EqualTo(tableCountBefore + 1));
        Assert.That(gameConfiguration.CastleSiegeConfiguration.LordsMixLimit, Is.EqualTo(1));
        Assert.That(gameConfiguration.CastleSiegeConfiguration.LordsMixLimitPeriod, Is.EqualTo(LordsMixLimitPeriod.Day));
    }

    /// <summary>
    /// Tests that the update keeps a limit and its period which the castle siege configuration already has.
    /// </summary>
    [Test]
    public async Task UpdateKeepsExistingLimitAsync()
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;
        gameConfiguration.CastleSiegeConfiguration!.LordsMixEnabled = false;
        gameConfiguration.CastleSiegeConfiguration.LordsMixLimit = 3;
        gameConfiguration.CastleSiegeConfiguration.LordsMixLimitPeriod = LordsMixLimitPeriod.SiegeCycle;

        await new AddLordsMixUpdatePlugIn().ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(gameConfiguration.CastleSiegeConfiguration.LordsMixEnabled, Is.False);
        Assert.That(gameConfiguration.CastleSiegeConfiguration.LordsMixLimit, Is.EqualTo(3));
        Assert.That(gameConfiguration.CastleSiegeConfiguration.LordsMixLimitPeriod, Is.EqualTo(LordsMixLimitPeriod.SiegeCycle));
    }

    /// <summary>
    /// Tests that the update is blocked and changes nothing when the host deleted items which the mix needs, that the
    /// host reads which ones, that the other updates still run, and that it works when the items are back.
    /// </summary>
    /// <param name="culture">The culture of the user interface.</param>
    /// <param name="expectedText">A part of the expected report.</param>
    [TestCase("en", "Add them again")]
    [TestCase("vi", "Hãy thêm lại")]
    public async Task UpdateIsBlockedByMissingItemsAsync(string culture, string expectedText)
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var gameConfiguration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var senior = GetSenior(gameConfiguration);
        var crafting = senior.ItemCraftings.Single(c => c.Number == LordsMixNumber);
        var optionCountTable = crafting.SimpleCraftingSettings!.ResultItemExcellentOptionCountTable!;
        senior.ItemCraftings.Remove(crafting);
        gameConfiguration.WeightedValueTables.Remove(optionCountTable);

        // The memory repository keeps an object which is only taken out of its collection, and the parts of a deleted one.
        var settings = crafting.SimpleCraftingSettings!;
        foreach (var value in optionCountTable.Values.ToList())
        {
            await context.DeleteAsync(value).ConfigureAwait(false);
        }

        foreach (var required in settings.RequiredItems.ToList())
        {
            await context.DeleteAsync(required).ConfigureAwait(false);
        }

        foreach (var result in settings.ResultItems.ToList())
        {
            await context.DeleteAsync(result).ConfigureAwait(false);
        }

        await context.DeleteAsync(settings).ConfigureAwait(false);
        Assert.That(await context.DeleteAsync(crafting).ConfigureAwait(false), Is.True);
        Assert.That(await context.DeleteAsync(optionCountTable).ConfigureAwait(false), Is.True);
        gameConfiguration.CastleSiegeConfiguration!.LordsMixLimit = 0;
        var tableCount = gameConfiguration.WeightedValueTables.Count;
        var deletedItems = gameConfiguration.Items.Where(i => i is { Group: 0, Number: 24 } or { Group: 12, Number: 31 }).ToList();
        Assert.That(deletedItems, Has.Count.EqualTo(2));
        deletedItems.ForEach(item => gameConfiguration.Items.Remove(item));

        var update = new AddLordsMixUpdatePlugIn();
        var other = new ZenLossBagOnlyUpdatePlugIn();
        var markers = (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).ToList();
        foreach (var marker in markers.Where(m => m.Key == update.Key || m.Key == other.Key))
        {
            marker.Version = 0;
        }

        await context.SaveChangesAsync().ConfigureAwait(false);
        var service = new DataUpdateService(provider, new HNMO.PlugIns.PlugInManager(null, new NullLoggerFactory(), null, null));
        var progress = new Progress<(Guid CurrentUpdatingKey, bool IsCompleted)>();
        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            await service.ApplyUpdatesAsync([update, other], progress).ConfigureAwait(false);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
        }

        Assert.That(service.BlockedUpdates, Has.Count.EqualTo(1));
        var report = service.BlockedUpdates[0].Report;
        Assert.That(report, Does.Contain("Packed Jewel of Soul (12/31), Daybreak (0/24)"));
        Assert.That(report, Does.Contain(expectedText));
        Assert.That(senior.ItemCraftings, Has.None.Matches<ItemCrafting>(c => c.Number == LordsMixNumber));
        Assert.That(gameConfiguration.WeightedValueTables, Has.Count.EqualTo(tableCount));
        Assert.That(gameConfiguration.CastleSiegeConfiguration.LordsMixLimit, Is.Zero);
        markers = (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).ToList();
        Assert.That(markers.Where(m => m.Key == update.Key), Has.None.Matches<ConfigurationUpdate>(m => m.Version == update.Version));
        Assert.That(markers.Single(m => m.Key == other.Key).Version, Is.EqualTo(other.Version));

        deletedItems.ForEach(gameConfiguration.Items.Add);
        await context.SaveChangesAsync().ConfigureAwait(false);
        await service.ApplyUpdatesAsync([update], progress).ConfigureAwait(false);

        Assert.That(service.BlockedUpdates, Is.Empty);
        AssertLordsMix(gameConfiguration);
    }

    private static void AssertLordsMix(GameConfiguration gameConfiguration)
    {
        var crafting = GetSenior(gameConfiguration).ItemCraftings.Single(c => c.Number == LordsMixNumber);
        var settings = crafting.SimpleCraftingSettings!;
        var excellentResults = settings.ResultItems.Where(r => r.ExcellentOptionChance == 100).Select(r => r.ItemDefinition!).ToList();
        var normalResults = settings.ResultItems.Where(r => r.ExcellentOptionChance == 0).Select(r => (r.ItemDefinition!.Group, r.ItemDefinition.Number)).ToList();
        (byte Group, short Number)[] expectedNormalResults = [(0, 20), (0, 21), (2, 12), (4, 20), (5, 11), (8, 21), (8, 22), (8, 23), (8, 24), (8, 28)];

        Assert.Multiple(() =>
        {
            Assert.That(crafting.Name.ValueInNeutralLanguage, Is.EqualTo("Lord's Mix"));
            Assert.That(crafting.ItemCraftingHandlerClassName, Is.EqualTo(typeof(LordsMixCrafting).FullName));
            Assert.That(settings.Money, Is.EqualTo(1_000_000_000));
            Assert.That(settings.SuccessPercent, Is.EqualTo(100));
            Assert.That(settings.ResultItemSelect, Is.EqualTo(ResultItemSelection.Any));
            Assert.That(settings.ResultItemLuckOptionChance, Is.EqualTo(20));
            Assert.That(settings.ResultItemSkillChance, Is.EqualTo(50), "like for dropped items");

            AssertRequiredItem(settings, 14, 31, 30, 0); // Jewel of Guardian
            AssertRequiredItem(settings, 12, 30, 1, 2); // Packed Jewel of Bless, 30 jewels
            AssertRequiredItem(settings, 12, 31, 1, 2); // Packed Jewel of Soul, 30 jewels
            Assert.That(settings.RequiredItems, Has.Count.EqualTo(3));

            Assert.That(settings.ResultItems, Has.Count.EqualTo(76));
            Assert.That(settings.ResultItems.Select(r => r.ExcellentOptionChance), Is.All.EqualTo(100).Or.EqualTo(0));
            Assert.That(excellentResults, Has.Count.EqualTo(66), "18 weapons and shields, 48 pieces of 10 armor sets");
            Assert.That(excellentResults, Is.Unique);
            Assert.That(excellentResults.Count(i => i.Group <= 6), Is.EqualTo(18));
            Assert.That(excellentResults.Where(i => i.Group > 6).Select(i => i.Number).Distinct(), Is.EquivalentTo(new short[] { 21, 22, 23, 24, 28, 34, 35, 36, 37, 38 }));
            Assert.That(normalResults, Is.EquivalentTo(expectedNormalResults));
            Assert.That(settings.ResultItems.Select(r => r.ItemDefinition!), Has.None.Matches<ItemDefinition>(i => i.MaximumSockets > 0));

            Assert.That(ToWeights(settings.ResultItemExcellentOptionCountTable), Is.EquivalentTo(new Dictionary<int, double> { { 2, 1 }, { 3, 1 }, { 4, 1 } }));
            Assert.That(settings.ResultItemSocketCountTable, Is.Null);
            Assert.That(gameConfiguration.WeightedValueTables, Does.Contain(settings.ResultItemExcellentOptionCountTable));
        });
    }

    private static void AssertRequiredItem(SimpleCraftingSettings settings, byte group, short number, byte amount, byte level)
    {
        var requiredItem = settings.RequiredItems.SingleOrDefault(r => r.PossibleItems.Any(i => i.Group == group && i.Number == number));
        Assert.That(requiredItem, Is.Not.Null, $"{group}/{number}");
        Assert.That(requiredItem!.MinimumAmount, Is.EqualTo(amount), $"{group}/{number}");
        Assert.That(requiredItem.MaximumAmount, Is.EqualTo(amount), $"{group}/{number}");
        Assert.That(requiredItem.MinimumItemLevel, Is.EqualTo(level), $"{group}/{number}");
        Assert.That(requiredItem.MaximumItemLevel, Is.EqualTo(level), $"{group}/{number}");
    }

    private static Dictionary<int, double> ToWeights(WeightedValueTable? table)
    {
        return table?.Values.ToDictionary(v => v.Value, v => v.Weight) ?? [];
    }

    private static MonsterDefinition GetSenior(GameConfiguration gameConfiguration)
    {
        return gameConfiguration.Monsters.Single(monster => monster.NpcWindow == NpcWindow.CastleSeniorNPC);
    }

    private static async Task<(IContext Context, GameConfiguration GameConfiguration)> CreateSeason6ConfigurationAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        var dataInitialization = new VersionSeasonSix.DataInitialization(contextProvider, new NullLoggerFactory());
        await dataInitialization.CreateInitialDataAsync(1, true).ConfigureAwait(false);

        var context = contextProvider.CreateNewContext();
        var gameConfiguration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        return (context, gameConfiguration);
    }
}

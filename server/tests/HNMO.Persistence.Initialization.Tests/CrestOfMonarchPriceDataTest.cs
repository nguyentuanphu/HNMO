// <copyright file="CrestOfMonarchPriceDataTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// Tests the price of the Crest of Monarch (Loch's Feather +1): 100,000 zen; Loch's Feather +0 stays at 180,000.
/// Season 9 and the Arena use the data of Season 6.3.
/// </summary>
[TestFixture]
internal class CrestOfMonarchPriceDataTest
{
    private const string SeasonSix = "season6";
    private const string Classic = "classic";

    /// <summary>A new database has the price, and the item is in the game.</summary>
    /// <param name="version">The version of the data.</param>
    /// <returns>The task.</returns>
    [TestCase(SeasonSix)]
    [TestCase(Classic)]
    public async Task NewDatabaseHasThePriceAsync(string version)
    {
        var (context, configuration) = await CreateConfigurationAsync(version).ConfigureAwait(false);
        using var _ = context;

        Assert.That(GetItem(configuration).IsActive, Is.True);
        Assert.That(PricesOf(configuration), Is.EqualTo((180_000, 100_000)));
    }

    /// <summary>The update of an existing database replaces only our old price; twice is safe.</summary>
    /// <param name="version">The version of the data.</param>
    /// <param name="price">The price before the update.</param>
    /// <param name="expected">The price after it.</param>
    /// <returns>The task.</returns>
    [TestCase(SeasonSix, 7_500_000, 100_000)]
    [TestCase(SeasonSix, 5_000_000, 5_000_000)]
    [TestCase(Classic, 7_500_000, 100_000)]
    [TestCase(Classic, 5_000_000, 5_000_000)]
    public async Task UpdateKeepsThePriceOfTheHostAsync(string version, long price, long expected)
    {
        var (context, configuration) = await CreateConfigurationAsync(version).ConfigureAwait(false);
        using var _ = context;
        GetItem(configuration).PriceDefinition!.PricePerLevel.Single(row => row.Level == 1).Price = price;
        IConfigurationUpdatePlugIn update = version == Classic ? new CrestOfMonarchPriceUpdatePlugIn097d() : new CrestOfMonarchPriceUpdatePlugIn();

        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);

        Assert.That(PricesOf(configuration), Is.EqualTo((180_000, expected)));
    }

    /// <summary>A price definition which the host made for the item stays, also with our old number.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpdateKeepsThePriceDefinitionOfTheHostAsync()
    {
        var (context, configuration) = await CreateConfigurationAsync(SeasonSix).ConfigureAwait(false);
        using var _ = context;
        var own = context.CreateNew<ItemPriceDefinition>();
        own.Name = "Host's feathers";
        own.BasePriceFormula = "7500000";
        configuration.ItemPriceDefinitions.Add(own);
        GetItem(configuration).PriceDefinition = own;

        await new CrestOfMonarchPriceUpdatePlugIn().ApplyUpdateAsync(context, configuration).ConfigureAwait(false);

        Assert.That(PricesOf(configuration), Is.EqualTo((7_500_000, 7_500_000)));
    }

    /// <summary>The name and the description of the update have a text of their own in each language.</summary>
    [Test]
    public void TextsAreTranslated()
    {
        var resources = Properties.PlugInResources.ResourceManager;
        foreach (var key in new[] { "CrestOfMonarchPriceUpdatePlugIn_Name", "CrestOfMonarchPriceUpdatePlugIn_Description" })
        {
            var texts = new[] { "en", "de", "vi", "zh-CN" }.Select(language => resources.GetString(key, CultureInfo.GetCultureInfo(language))).ToList();
            Assert.That(texts, Is.All.Not.Null, key);
            Assert.That(texts, Is.Unique, key);
        }
    }

    private static ItemDefinition GetItem(GameConfiguration configuration) => configuration.Items.Single(item => item is { Group: 13, Number: 14 });

    private static (long Feather, long Crest) PricesOf(GameConfiguration configuration)
    {
        return (PriceAt(0), PriceAt(1));

        long PriceAt(byte level) => new ItemPriceCalculator().CalculateFinalBuyingPrice(new BasicModel.Item { Definition = GetItem(configuration), Level = level, Durability = 1 });
    }

    private static async Task<(IContext Context, GameConfiguration Configuration)> CreateConfigurationAsync(string version)
    {
        var provider = new InMemoryPersistenceContextProvider();
        IDataInitializationPlugIn initialization = version == Classic
            ? new Version097d.DataInitialization(provider, new NullLoggerFactory())
            : new VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await initialization.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        var context = provider.CreateNewContext();
        return (context, (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single());
    }
}

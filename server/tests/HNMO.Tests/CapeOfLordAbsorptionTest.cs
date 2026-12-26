// <copyright file="CapeOfLordAbsorptionTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// The Cape of Lord absorbs 10 % of the damage and 1 % more per item level; all other wings and capes 2 % per level.
/// </summary>
[TestFixture]
public class CapeOfLordAbsorptionTest
{
    /// <summary>A Dark Lord who puts the cape on takes 10, 19 and 25 % less damage at +0, +9 and +15, and as before without it.</summary>
    /// <param name="season">The data: Season 6.3 (the Arena uses it, too), Season 9 or Classic.</param>
    /// <returns>A task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("classic")]
    public async Task CharacterAbsorbsTenPercentAndOnePerLevelAsync(string season)
    {
        var (provider, context, configuration) = await CreateDataAsync(season).ConfigureAwait(false);
        using var disposable = context;
        AssertOthersKeepTwoPercent(configuration);
        var player = await CreateDarkLordAsync(provider, configuration).ConfigureAwait(false);
        var without = player.Attributes![Stats.DamageReceiveDecrement];
        foreach (var (level, percent) in new[] { (0, 10), (9, 19), (15, 25) })
        {
            var cape = context.CreateNew<Item>();
            cape.Definition = Cape(configuration);
            cape.Level = (byte)level;
            cape.Durability = 200;
            Assert.That(await player.Inventory!.AddItemAsync(InventoryConstants.WingsSlot, cape).ConfigureAwait(false), Is.True);
            Assert.That(player.Attributes![Stats.DamageReceiveDecrement] / without, Is.EqualTo(1 - (percent / 100f)).Within(0.0001), $"+{level}");
            await player.Inventory!.RemoveItemAsync(cape).ConfigureAwait(false);
            Assert.That(player.Attributes![Stats.DamageReceiveDecrement], Is.EqualTo(without));
        }
    }

    /// <summary>The update of an existing database gives the cape its own table once, and changes nothing else.</summary>
    /// <param name="season">The data.</param>
    /// <returns>A task.</returns>
    [TestCase("s6")]
    [TestCase("classic")]
    public async Task UpdateChangesOnlyTheCapeAsync(string season)
    {
        var (_, context, configuration) = await CreateDataAsync(season).ConfigureAwait(false);
        using var disposable = context;
        var cape = Absorption(Cape(configuration));
        configuration.ItemLevelBonusTables.Remove(cape.BonusPerLevelTable!);
        var tableOfWings = Absorption(configuration.Items.Single(item => item is { Group: 12, Number: 0 })).BonusPerLevelTable!;
        cape.BonusPerLevelTable = tableOfWings;
        var tables = configuration.ItemLevelBonusTables.Count;

        await UpdateTwiceAsync(season, context, configuration).ConfigureAwait(false);

        Assert.That(configuration.ItemLevelBonusTables, Has.Count.EqualTo(tables + 1).And.Contain(cape.BonusPerLevelTable));
        Assert.That(cape.BaseValue, Is.EqualTo(0.9f));
        Assert.That(cape.BonusPerLevelTable!.BonusPerLevel.OrderBy(b => b.Level).Select(b => (b.Level, Percent: MathF.Round(b.AdditionalValue * 100))), Is.EqualTo(Enumerable.Range(1, 15).Select(level => (level, (float)-level))));
        AssertOthersKeepTwoPercent(configuration);
    }

    /// <summary>A cape or a table which the host changed stays as it is.</summary>
    /// <param name="changesTable">Whether the table was changed, else the absorption at +0.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ValuesOfTheHostStayAsync(bool changesTable)
    {
        var (_, context, configuration) = await CreateDataAsync("s6").ConfigureAwait(false);
        using var disposable = context;
        var cape = Absorption(Cape(configuration));
        var tableOfWings = Absorption(configuration.Items.Single(item => item is { Group: 12, Number: 0 })).BonusPerLevelTable!;
        cape.BonusPerLevelTable = tableOfWings;
        if (changesTable)
        {
            tableOfWings.BonusPerLevel.Single(b => b.Level == 15).AdditionalValue = -0.35f;
        }
        else
        {
            cape.BaseValue = 0.8f;
        }

        await UpdateTwiceAsync("s6", context, configuration).ConfigureAwait(false);

        Assert.That(cape.BonusPerLevelTable, Is.SameAs(tableOfWings));
        Assert.That(cape.BaseValue, Is.EqualTo(changesTable ? 0.9f : 0.8f));
    }

    private static async Task UpdateTwiceAsync(string season, IContext context, GameConfiguration configuration)
    {
        CapeOfLordAbsorptionUpdatePlugInBase update = season == "classic" ? new CapeOfLordAbsorptionUpdatePlugIn097d() : new CapeOfLordAbsorptionUpdatePlugInSeason6();
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
    }

    private static void AssertOthersKeepTwoPercent(GameConfiguration configuration)
    {
        var others = configuration.Items.Where(item => item.Group == 12 && item.BasePowerUpAttributes.Any(p => p.TargetAttribute == Stats.DamageReceiveDecrement)).ToList();
        Assert.That(others.Select(item => (int)item.Number), Is.SupersetOf(new[] { 0, 1, 2, 3, 4, 5, 6, 36, 37, 38, 39, 40, 41, 42, 43, 49, 50, 130, 131, 132, 133, 134, 135 }));
        foreach (var item in others)
        {
            Assert.That(Absorption(item).BonusPerLevelTable!.BonusPerLevel.Single(b => b.Level == 15).AdditionalValue, Is.EqualTo(-0.3f).Within(0.0001), $"{item.Group}/{item.Number}");
        }
    }

    private static ItemDefinition Cape(GameConfiguration configuration) => configuration.Items.Single(item => item is { Group: 13, Number: 30 });

    private static ItemBasePowerUpDefinition Absorption(ItemDefinition item) => item.BasePowerUpAttributes.Single(p => p.TargetAttribute == Stats.DamageReceiveDecrement);

    // The Arena runs on the Season 6 data, Season 9 on the Season 6 data with its own items added.
    private static async Task<(IPersistenceContextProvider Provider, IContext Context, GameConfiguration Configuration)> CreateDataAsync(string season)
    {
        var provider = new InMemoryPersistenceContextProvider();
        HNMO.Persistence.Initialization.DataInitializationBase initialization = season == "classic"
            ? new HNMO.Persistence.Initialization.Version097d.DataInitialization(provider, new NullLoggerFactory())
            : new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await initialization.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        if (season == "s9")
        {
            await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        }

        return (provider, context, configuration);
    }

    private static async Task<Player> CreateDarkLordAsync(IPersistenceContextProvider provider, GameConfiguration configuration)
    {
        var mapInitializer = new MapInitializer(configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var gameContext = new GameContext(configuration, provider, mapInitializer, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        var character = PlayerTestHelper.CreateCharacter(gameContext);
        character.CharacterClass = configuration.CharacterClasses.Single(c => c.Number == (byte)HNMO.Persistence.Initialization.CharacterClasses.CharacterClassNumber.DarkLord);
        character.Attributes.Clear();
        foreach (var attribute in character.CharacterClass.StatAttributes)
        {
            character.Attributes.Add(new StatAttribute(attribute.Attribute!, attribute.BaseValue));
        }

        return await PlayerTestHelper.CreatePlayerAsync(gameContext, character).ConfigureAwait(false);
    }
}

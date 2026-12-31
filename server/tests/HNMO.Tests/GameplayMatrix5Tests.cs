// <copyright file="GameplayMatrix5Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.Persistence.Initialization.CharacterClasses;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Scope-gate audit tests for GAME-110-ITEMS-DROPS-MATRIX-5 (XCT-001) and IOL-018 gate guard.
/// </summary>
[TestFixture]
public class GameplayMatrix5Tests
{
    /// <summary>
    /// XCT-001: Season 9 supports the 7 implemented Master classes and excludes unimplemented Grow Lancer.
    /// </summary>
    [Test]
    public async Task SeasonNineSupportsSevenMasterClassesAndExcludesGrowLancerAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        await new SeasonNineSystemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);

        var masterClasses = config.CharacterClasses.Where(c => c.IsMasterClass).ToList();
        Assert.That(masterClasses, Has.Count.EqualTo(7));
        Assert.That(masterClasses.Select(c => (CharacterClassNumber)c.Number), Is.EquivalentTo(new[]
        {
            CharacterClassNumber.GrandMaster,
            CharacterClassNumber.BladeMaster,
            CharacterClassNumber.HighElf,
            CharacterClassNumber.DuelMaster,
            CharacterClassNumber.LordEmperor,
            CharacterClassNumber.DimensionMaster,
            CharacterClassNumber.FistMaster,
        }));

        Assert.That(
            config.CharacterClasses.Any(c => c.Name.ValueInNeutralLanguage.Contains("Lancer", StringComparison.OrdinalIgnoreCase)),
            Is.False);
        Assert.That(
            Enum.GetNames<CharacterClassNumber>().Any(n => n.Contains("Lancer", StringComparison.OrdinalIgnoreCase)),
            Is.False);
    }

    /// <summary>
    /// XCT-001: Season 9 raises Master Level cap to 330 and enables Muun &amp; Pentagram systems.
    /// </summary>
    [Test]
    public async Task SeasonNineRaisesMasterLevelCapTo330AndEnablesMuunAndPentagramAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        await new SeasonNineSystemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);
        await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);

        Assert.That(config.MaximumMasterLevel, Is.EqualTo(330));

        var s9Config = new SeasonNineSystemsConfiguration();
        Assert.That(s9Config.MasterLevelMaxCap, Is.EqualTo(330));
        Assert.That(s9Config.MuunEnabled, Is.True);
        Assert.That(s9Config.PentagramEnabled, Is.True);

        Assert.That(config.Items.Any(i => i.Group == 13 && i.Number == 239), Is.True); // Muun Energy Converter
        Assert.That(config.Items.Any(i => i.Group == 12 && i.Number == 200), Is.True); // Pentagram
    }

    /// <summary>
    /// XCT-001: Unimplemented Ruud currency is excluded from Season 9 attributes and items.
    /// </summary>
    [Test]
    public async Task SeasonNineExcludesUnimplementedRuudCurrencyAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        await new SeasonNineSystemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);
        await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, config).ConfigureAwait(false);

        Assert.That(
            config.Attributes.Any(a => a.Designation?.Contains("Ruud", StringComparison.OrdinalIgnoreCase) ?? false),
            Is.False);
        Assert.That(
            config.Items.Any(i => i.Name.ValueInNeutralLanguage.Contains("Ruud", StringComparison.OrdinalIgnoreCase)),
            Is.False);
        Assert.That(
            typeof(Stats).GetProperties().Any(p => p.Name.Contains("Ruud", StringComparison.OrdinalIgnoreCase)),
            Is.False);
    }

    /// <summary>
    /// IOL-018: Default ItemStatProfile LevelPerItemLevel stays gated at 0 until owner confirms balance values.
    /// </summary>
    [Test]
    public async Task Iol018DefaultItemStatProfileLevelPerItemLevelRemainsGatedAtZeroAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var defaultProfile = config.ItemStatProfiles.FirstOrDefault(p => p.Name == ItemStatProfile.DefaultName);
        Assert.That(defaultProfile, Is.Not.Null);
        Assert.That(defaultProfile!.LevelPerItemLevel, Is.EqualTo(0));
    }
}

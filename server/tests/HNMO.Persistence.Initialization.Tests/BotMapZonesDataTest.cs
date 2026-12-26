// <copyright file="BotMapZonesDataTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Bots;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.InMemory;

/// <summary>
/// Tests on the real maps of all four realms that the bots' split of a map (<see cref="BotMapZones"/>) finds the
/// monsters next to each warp entry.
/// </summary>
[TestFixture]
internal class BotMapZonesDataTest
{
    private const short LostTowerNumber = 4;

    // The values of the bots' navigator: twice the hunting range, and the hunting range.
    private const int ScatterSpan = 12;
    private const int ScatterRange = 6;

    /// <summary>
    /// Tests that each entry of the Lost Tower leads to a floor of its own with monsters, and that a character
    /// can walk from the town of each playable home map to monsters - otherwise a new bot would stand there forever.
    /// </summary>
    /// <param name="realm">The realm.</param>
    /// <returns>The task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task EntriesAndTownsLeadToMonstersAsync(string realm)
    {
        var (context, configuration) = await CreateAsync(realm).ConfigureAwait(false);
        using var _ = context;

        var tower = configuration.Maps.Single(m => m.Number == LostTowerNumber);
        var entries = configuration.WarpList.Where(w => w.Gate?.Map == tower).Select(w => w.Gate!).ToList();
        var regions = BotMapRegions.Get(tower);
        var zones = regions.GetZones(entries);
        Assert.That(entries, Has.Count.EqualTo(7));
        Assert.That(entries.Select(e => regions.GetRegion(e.GetRandomWalkablePoint())), Is.Unique);
        for (var entry = 0; entry < entries.Count; entry++)
        {
            Assert.That(GetHuntingAreas(tower).Any(a => zones.IsAreaWithin(a, entry, ScatterSpan, ScatterRange)), Is.True, $"floor {entry + 1}");
        }

        var homeMaps = configuration.CharacterClasses.Select(c => c.HomeMap).OfType<GameMapDefinition>().Where(m => m.IsActive).Distinct().ToList();
        Assert.That(homeMaps, Is.Not.Empty);
        foreach (var homeMap in homeMaps)
        {
            var homeRegions = BotMapRegions.Get(homeMap);
            int[] town = [homeRegions.GetRegion(homeMap.ExitGates.First(g => g.IsSpawnGate).GetRandomWalkablePoint())];
            Assert.That(GetHuntingAreas(homeMap).Any(a => homeRegions.IsAreaWithin(a, town, ScatterSpan, ScatterRange)), Is.True, homeMap.Name.ToString());
        }
    }

    private static IEnumerable<MonsterSpawnArea> GetHuntingAreas(GameMapDefinition map)
        => map.MonsterSpawns.Where(a => a is { Quantity: > 0, SpawnTrigger: SpawnTrigger.Automatic, MonsterDefinition.ObjectKind: NpcObjectKind.Monster });

    private static async Task<(IContext Context, GameConfiguration Configuration)> CreateAsync(string realm)
    {
        if (realm == "classic")
        {
            var provider = new InMemoryPersistenceContextProvider();
            await new Version097d.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
            var classicContext = provider.CreateNewContext();
            return (classicContext, (await classicContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single());
        }

        // Arena runs on the Season 6.3 maps and warps.
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        if (realm == "s9")
        {
            await new SeasonNineMonstersUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
            await new SeasonNineMapsAndGatesUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
            await new SeasonNineTerrainUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        }

        return (context, configuration);
    }
}

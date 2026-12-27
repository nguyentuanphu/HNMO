// <copyright file="DeduplicateMapSpawnsUpdateTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Verifies that fresh Season 6.3 and Classic 0.97d initialization have no duplicate Q030 spawns
/// and that <see cref="DeduplicateMapSpawnsUpdatePlugInBase"/> removes exact duplicates while
/// preserving host-customized spawns.
/// </summary>
[TestFixture]
internal class DeduplicateMapSpawnsUpdateTest
{
    /// <summary>
    /// Verifies that fresh Season 6.3 initialization has only one spawn at each formerly duplicated Q030 spot.
    /// </summary>
    [Test]
    public async Task FreshSeason6HasNoDuplicateQ030SpawnsAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        var init = new DataInitialization(provider, new NullLoggerFactory());
        await init.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var elvenland = config.Maps.Single(m => m.Number == 51 && m.Discriminator == 0);
        Assert.That(elvenland.MonsterSpawns.Count(s => s.MonsterDefinition?.Number == 418 && s.X1 == 24 && s.Y1 == 144), Is.EqualTo(1));

        var lostTower = config.Maps.Single(m => m.Number == 4 && m.Discriminator == 0);
        Assert.That(lostTower.MonsterSpawns.Count(s => s.MonsterDefinition?.Number == 103 && s.X1 == 45 && s.Y1 == 110 && s.Direction == Direction.SouthWest), Is.EqualTo(1));
    }

    /// <summary>
    /// Verifies that <see cref="DeduplicateMapSpawnsUpdatePlugInSeason6"/> removes exact duplicate spawns
    /// on existing databases while preserving host-customized spawns.
    /// </summary>
    [Test]
    public async Task DeduplicateMapSpawnsRemovesExactDuplicatesAndPreservesCustomizedAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var config = context.CreateNew<GameConfiguration>();

        var aida = context.CreateNew<GameMapDefinition>();
        aida.Number = 33;
        config.Maps.Add(aida);

        var blueGolem = context.CreateNew<MonsterDefinition>();
        blueGolem.Number = 305;
        config.Monsters.Add(blueGolem);

        MonsterSpawnArea AddSpawn(short quantity, Direction dir, SpawnTrigger trigger, int? maxHp = null)
        {
            var s = context.CreateNew<MonsterSpawnArea>();
            s.GameMap = aida;
            s.MonsterDefinition = blueGolem;
            s.X1 = 94;
            s.X2 = 94;
            s.Y1 = 158;
            s.Y2 = 158;
            s.Quantity = quantity;
            s.Direction = dir;
            s.SpawnTrigger = trigger;
            s.MaximumHealthOverride = maxHp;
            aida.MonsterSpawns.Add(s);
            return s;
        }

        var orig = AddSpawn(1, Direction.Undefined, SpawnTrigger.Automatic);
        var exactDup = AddSpawn(1, Direction.Undefined, SpawnTrigger.Automatic);
        var customQty = AddSpawn(3, Direction.Undefined, SpawnTrigger.Automatic);
        var customDir = AddSpawn(1, Direction.SouthEast, SpawnTrigger.Automatic);
        var customHp = AddSpawn(1, Direction.Undefined, SpawnTrigger.Automatic, maxHp: 9999);

        var update = new DeduplicateMapSpawnsUpdatePlugInSeason6();
        await update.ApplyUpdateAsync(context, config).ConfigureAwait(false);

        Assert.That(aida.MonsterSpawns, Does.Contain(orig));
        Assert.That(aida.MonsterSpawns, Does.Not.Contain(exactDup));
        Assert.That(aida.MonsterSpawns, Does.Contain(customQty));
        Assert.That(aida.MonsterSpawns, Does.Contain(customDir));
        Assert.That(aida.MonsterSpawns, Does.Contain(customHp));
        Assert.That(aida.MonsterSpawns, Has.Count.EqualTo(4));
    }
}

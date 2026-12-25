// <copyright file="IllusionTempleArenaMonstersTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.Updates;

/// <summary>
/// Tests for the arena monsters of the illusion temples 5 and 6, and the update which adds them to an
/// existing database.
/// </summary>
[TestFixture]
internal class IllusionTempleArenaMonstersTest
{
    private const int SpawnCount = 32;

    /// <summary>
    /// Tests that the arena monsters of both temples are in a new installation.
    /// </summary>
    [Test]
    public async Task NewDatabaseHasAllArenaMonstersAsync()
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;

        AssertArenaMonsters(gameConfiguration);
    }

    /// <summary>
    /// Tests that the update brings an old database to the state of a new installation, keeps a spawn which the
    /// server owner changed, and that applying it a second time changes nothing.
    /// </summary>
    [Test]
    public async Task UpdateAddsMissingArenaMonstersAndCanBeReappliedAsync()
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        var newStats = GetStats(gameConfiguration);
        RevertToOldState(gameConfiguration);
        var temple5 = gameConfiguration.Maps.Single(map => map.Number == 49);
        var changedSpawn = GetSpawns(temple5)[2];
        var changedMonster = gameConfiguration.Monsters.Single(monster => monster.Number == 397);
        changedSpawn.MonsterDefinition = changedMonster;
        var update = new AddIllusionTempleArenaMonstersUpdatePlugIn();

        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(changedSpawn.MonsterDefinition, Is.SameAs(changedMonster));
        changedSpawn.MonsterDefinition = gameConfiguration.Monsters.Single(monster => monster.Number == 400);
        AssertArenaMonsters(gameConfiguration);
        Assert.That(GetStats(gameConfiguration), Is.EqualTo(newStats));
    }

    private static void AssertArenaMonsters(GameConfiguration gameConfiguration)
    {
        Assert.That(
            gameConfiguration.Monsters.Where(monster => monster.Number is >= 386 and <= 403).Select(monster => (int)monster.Number),
            Is.EquivalentTo(Enumerable.Range(386, 18)));
        foreach (var (mapNumber, firstMonster) in new[] { (49, 398), (50, 401) })
        {
            var map = gameConfiguration.Maps.Single(m => m.Number == mapNumber);
            Assert.That(
                GetSpawns(map).Select(spawn => (int?)spawn.MonsterDefinition?.Number),
                Is.EqualTo(Enumerable.Range(0, SpawnCount).Select(i => (int?)(firstMonster + (i % 3)))),
                $"map {mapNumber}");
            Assert.That(map.MonsterSpawns.Count(spawn => spawn.MonsterDefinition?.Number is >= 386 and <= 403), Is.EqualTo(SpawnCount), $"map {mapNumber}");
            Assert.That(GetSpawns(map).Select(spawn => spawn.SpawnTrigger), Is.All.EqualTo(SpawnTrigger.AutomaticDuringEvent));
        }
    }

    private static void RevertToOldState(GameConfiguration gameConfiguration)
    {
        var temple5Spawns = GetSpawns(gameConfiguration.Maps.Single(map => map.Number == 49));
        for (var i = 0; i < temple5Spawns.Count; i++)
        {
            temple5Spawns[i].MonsterDefinition = gameConfiguration.Monsters.Single(monster => monster.Number == 398 + (i % 2));
        }

        var temple6 = gameConfiguration.Maps.Single(map => map.Number == 50);
        foreach (var spawn in GetSpawns(temple6))
        {
            temple6.MonsterSpawns.Remove(spawn);
        }

        foreach (var monster in gameConfiguration.Monsters.Where(monster => monster.Number is >= 400 and <= 403).ToList())
        {
            gameConfiguration.Monsters.Remove(monster);
        }
    }

    private static List<(short Number, int Attributes, float Level, float Health)> GetStats(GameConfiguration gameConfiguration)
        => gameConfiguration.Monsters
            .Where(monster => monster.Number is >= 400 and <= 403)
            .OrderBy(monster => monster.Number)
            .Select(monster => (monster.Number, monster.Attributes.Count, monster[Stats.Level], monster[Stats.MaximumHealth]))
            .ToList();

    private static List<MonsterSpawnArea> GetSpawns(GameMapDefinition map)
        => Enumerable.Range(120, SpawnCount)
            .Select(number => map.MonsterSpawns.SingleOrDefault(spawn => spawn.GetId() == GuidHelper.CreateGuid<MonsterSpawnArea>(map.Number, (short)number)))
            .OfType<MonsterSpawnArea>()
            .ToList();
}

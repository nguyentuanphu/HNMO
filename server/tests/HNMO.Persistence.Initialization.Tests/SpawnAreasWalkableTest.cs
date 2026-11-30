// <copyright file="SpawnAreasWalkableTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.InMemory;

/// <summary>
/// Every monster that spawns on its own has at least one cell it can stand on in its spawn area: otherwise the game server
/// logs "couldn't be initialized" (no valid spawn point) at every start.
/// </summary>
[TestFixture]
internal class SpawnAreasWalkableTest
{
    private const int MapSize = 256;

    /// <summary>The automatic and wandering spawns of a new database each have a walkable cell.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EveryAutomaticSpawnAreaHasAWalkableCellAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        var dataInitialization = new VersionSeasonSix.DataInitialization(contextProvider, new NullLoggerFactory());
        await dataInitialization.CreateInitialDataAsync(1, true).ConfigureAwait(false);
        using var context = contextProvider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var blocked = new List<string>();
        foreach (var map in configuration.Maps.Where(m => m.TerrainData is { Length: >= 3 + (MapSize * MapSize) }))
        {
            foreach (var spawn in map.MonsterSpawns.Where(s => s.SpawnTrigger is SpawnTrigger.Automatic or SpawnTrigger.Wandering))
            {
                if (!HasValidCell(map.TerrainData!, spawn))
                {
                    blocked.Add($"map {map.Number} ({map.Name}): {spawn}");
                }
            }
        }

        Assert.That(blocked, Is.Empty, "Spawn areas without a walkable cell:\n" + string.Join("\n", blocked));
    }

    // The rule of NonPlayerCharacter.IsValidSpawnPoint: monsters and guards need a walkable cell, monsters and traps no safezone.
    private static bool HasValidCell(byte[] terrain, MonsterSpawnArea spawn)
    {
        var kind = spawn.MonsterDefinition?.ObjectKind ?? NpcObjectKind.Monster;
        var safezoneAllowed = kind != NpcObjectKind.Monster && kind != NpcObjectKind.Trap;
        var mustWalk = kind is NpcObjectKind.Monster or NpcObjectKind.Guard;
        for (var y = Math.Min(spawn.Y1, spawn.Y2); y <= Math.Max(spawn.Y1, spawn.Y2); y++)
        {
            for (var x = Math.Min(spawn.X1, spawn.X2); x <= Math.Max(spawn.X1, spawn.X2); x++)
            {
                // The terrain attribute bits: 1 = safezone (walkable), anything else (2 no move, 4 blocked, 8 no ground, 16 water) is not.
                var value = terrain[3 + (y * MapSize) + x];
                if ((safezoneAllowed || (value & 1) == 0) && (!mustWalk || (value & ~1) == 0))
                {
                    return true;
                }
            }
        }

        return false;
    }
}

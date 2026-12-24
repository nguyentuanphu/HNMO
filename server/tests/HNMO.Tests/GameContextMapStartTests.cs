// <copyright file="GameContextMapStartTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.Pathfinding;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// Tests that a map which an event asks for right after the start of a game server gets its monsters.
/// </summary>
[TestFixture]
public class GameContextMapStartTests
{
    /// <summary>
    /// The periodic tasks of the events start with the game context. The first map they ask for must be complete, because
    /// it is kept until the server stops.
    /// </summary>
    [Test]
    public async Task AMapIsCompleteAsSoonAsTheGameContextExistsAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        using var context = contextProvider.CreateNewContext();
        var configuration = context.CreateNew<HNMO.Persistence.BasicModel.GameConfiguration>();
        configuration.RecoveryInterval = int.MaxValue;
        var map = context.CreateNew<HNMO.Persistence.BasicModel.GameMapDefinition>();
        map.TerrainData = new byte[ushort.MaxValue + 3];
        configuration.Maps.Add(map);
        var npc = context.CreateNew<HNMO.Persistence.BasicModel.MonsterDefinition>();
        npc.ObjectKind = NpcObjectKind.PassiveNpc;
        var spawn = context.CreateNew<HNMO.Persistence.BasicModel.MonsterSpawnArea>();
        spawn.MonsterDefinition = npc;
        spawn.GameMap = map;
        spawn.Quantity = 1;
        spawn.X1 = spawn.X2 = 100;
        spawn.Y1 = spawn.Y2 = 100;
        map.MonsterSpawns.Add(spawn);

        var mapInitializer = new MapInitializer(configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugInManager = new PlugInManager([], new NullLoggerFactory(), null, null);
        await using var gameContext = new GameContext(configuration, contextProvider, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());

        GameMap? created;
        try
        {
            created = await gameContext.GetMapAsync(0).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // An event asks again at its next second.
            created = await gameContext.GetMapAsync(0).ConfigureAwait(false);
        }

        Assert.That(created!.GetNpcsInRange(new Point(100, 100), 5), Has.Count.EqualTo(1), "The map has no monsters until the next restart.");
    }
}

// <copyright file="InvasionMonsterValuesTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.Pathfinding;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>The values of invasion monsters which a host changes between two invasions.</summary>
[TestFixture]
public class InvasionMonsterValuesTest
{
    /// <summary>The golden titans of the next invasion have the life which was set after those of the last one were gone.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheNextInvasionHasTheChangedValuesAsync()
    {
        const float newLife = 123456;
        var titan = (short)InvasionMonsters.GoldenTitan;
        await using var game = await CreateGameAsync().ConfigureAwait(false);
        var life = game.Configuration.Monsters.Single(monster => monster.Number == titan)
            .Attributes.Single(attribute => attribute.AttributeDefinition!.Id == Stats.MaximumHealth.Id);

        // One plug-in runs both invasions, as on a server. The first one is over at once.
        var settings = InvasionConfigurationDefaults.Golden;
        settings.PreStartMessageDelay = TimeSpan.Zero;
        settings.TaskDuration = TimeSpan.Zero;
        var plugIn = new GoldenInvasionPlugIn { Configuration = settings };

        var first = await StartInvasionAsync(plugIn, game, titan).ConfigureAwait(false);
        Assert.That(first, Is.Not.Empty);
        Assert.That(first.Select(monster => monster.Attributes[Stats.MaximumHealth]), Is.All.EqualTo(life.Value).And.All.Not.EqualTo(newLife));
        foreach (var monster in first)
        {
            await monster.CurrentMap.RemoveAsync(monster).ConfigureAwait(false);
            await monster.DisposeAsync().ConfigureAwait(false);
        }

        life.Value = newLife;
        var next = await StartInvasionAsync(plugIn, game, titan).ConfigureAwait(false);
        Assert.That(next, Is.Not.Empty);
        Assert.That(next.Select(monster => (monster.Attributes[Stats.MaximumHealth], monster.Health)), Is.All.EqualTo((newLife, (int)newLife)));
    }

    private static async Task<List<Monster>> StartInvasionAsync(GoldenInvasionPlugIn plugIn, GameContext game, short number)
    {
        plugIn.ForceStart();

        // The end of the last invasion (if there was one), the announcement, the start with its monsters.
        for (var i = 0; i < 3; i++)
        {
            await plugIn.ExecuteTaskAsync(game).ConfigureAwait(false);
            if (await FindMonstersAsync(game, number).ConfigureAwait(false) is { Count: > 0 } monsters)
            {
                return monsters;
            }
        }

        return [];
    }

    private static async Task<List<Monster>> FindMonstersAsync(GameContext game, short number)
    {
        var result = new List<Monster>();
        foreach (var definition in game.Configuration.Maps.Where(map => map.Discriminator == 0))
        {
            if (await game.GetMapAsync((ushort)definition.Number, false).ConfigureAwait(false) is { } map)
            {
                result.AddRange(map.GetAttackablesInRange(new Point(128, 128), byte.MaxValue).OfType<Monster>().Where(monster => monster.Definition.Number == number));
            }
        }

        return result;
    }

    private static async Task<GameContext> CreateGameAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        var configuration = (await provider.CreateNewContext().GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        configuration.RecoveryInterval = int.MaxValue;
        foreach (var map in configuration.Maps)
        {
            // Only the monsters of the invasion are wanted here.
            map.MonsterSpawns.Clear();
        }

        var drops = new DefaultDropGenerator(configuration, Rand.GetRandomizer());
        var maps = new MapInitializer(configuration, new NullLogger<MapInitializer>(), drops, null);
        var game = new GameContext(configuration, provider, maps, new NullLoggerFactory(), new PlugInManager(null, new NullLoggerFactory(), null, null), drops, new ConfigurationChangeMediator());
        maps.PlugInManager = game.PlugInManager;
        maps.PathFinderPool = game.PathFinderPool;
        return game;
    }
}

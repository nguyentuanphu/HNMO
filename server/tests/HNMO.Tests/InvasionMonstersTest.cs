// <copyright file="InvasionMonstersTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>The invasions and Loren Deep with the real data: each monster of a list comes, can be killed and leaves its reward.</summary>
[TestFixture]
public class InvasionMonstersTest
{
    /// <summary>The numbers of the golden monsters which leave a sure Box of Kundun, with the level of the item.</summary>
    private static readonly Dictionary<ushort, byte> GoldenBoxes = new()
    {
        [53] = 9, [54] = 9, [78] = 8, [79] = 10, [80] = 11, [81] = 11, [82] = 12, [83] = 12,
        [493] = 9, [494] = 10, [495] = 11, [496] = 12, [497] = 12, [498] = 12, [499] = 12, [500] = 12, [501] = 12, [502] = 9,
    };

    /// <summary>All monsters of the Golden Invasion come, die and leave their boxes.</summary>
    /// <param name="isClassic">If set to <c>true</c>, it runs with the data of Classic, else with those of Season 6.3.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task GoldenMonstersComeAndLeaveTheirBoxesAsync(bool isClassic)
    {
        var errors = new Errors();
        await using var game = await CreateGameAsync(isClassic, errors).ConfigureAwait(false);
        var list = await StartAsync(new GoldenInvasionPlugIn(), InvasionConfigurationDefaults.Golden, game).ConfigureAwait(false);

        Assert.That(errors.Texts, Is.Empty);
        await AssertCompleteAsync(game, list).ConfigureAwait(false);
        await KillOneOfEachAsync(game, list.Select(spawn => spawn.MonsterId).Distinct(), GoldenBoxes, errors).ConfigureAwait(false);
    }

    /// <summary>The invasions on one map: the monsters without a map of their own come to the map of the others.</summary>
    /// <param name="name">The name of the invasion.</param>
    /// <returns>The task.</returns>
    [TestCase("Snowmen")]
    [TestCase("Rabbits")]
    [TestCase("WhiteWizard")]
    public async Task AllMonstersOfAnInvasionOnOneMapComeAsync(string name)
    {
        var (plugIn, settings) = name switch
        {
            "Snowmen" => ((BaseInvasionPlugIn<PeriodicInvasionConfiguration>)new SnowmanInvasionPlugIn(), InvasionConfigurationDefaults.Snowmen),
            "Rabbits" => (new RabbitInvasionPlugIn(), InvasionConfigurationDefaults.Rabbits),
            _ => (new WhiteWizardInvasionPlugIn(), InvasionConfigurationDefaults.WhiteWizard),
        };
        var log = new Errors();
        await using var game = await CreateGameAsync(false, log).ConfigureAwait(false);
        var list = await StartAsync(plugIn, settings, game).ConfigureAwait(false);

        Assert.That(log.Texts, Is.Empty);
        Assert.That(list, Has.Count.EqualTo(settings.Mobs.Count));
        await AssertCompleteAsync(game, list).ConfigureAwait(false);
        var maps = (await GetMonstersAsync(game).ConfigureAwait(false)).Select(monster => monster.CurrentMap.MapId).Distinct();
        Assert.That(maps.Count(), Is.EqualTo(1));
        await KillOneOfEachAsync(game, list.Select(spawn => spawn.MonsterId), [], log).ConfigureAwait(false);
    }

    /// <summary>Each monster of the invasion list of Season 9 comes on its maps and can be killed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MonstersOfTheSeasonNineListComeAsync()
    {
        var log = new Errors();
        await using var game = await CreateGameAsync(false, log, true).ConfigureAwait(false);
        var settings = new SeasonNineEventsConfiguration();
        var plugIn = new SeasonNineEventsPlugIn();

        // The Death King came with an update of its own.
        Assert.That(settings.Invasions.Select(entry => entry.MonsterNumber), Does.Contain(55));
        var list = settings.Invasions.ToList();
        foreach (var entry in list)
        {
            foreach (var number in entry.MapNumbers)
            {
                var map = await game.GetMapAsync((ushort)number).ConfigureAwait(false);
                Assert.That(map, Is.Not.Null, $"map {number} of {entry.Id}");
                await plugIn.SpawnEventMobsAsync(game, map!, entry.Id, entry.MonsterNumber, entry.MobCount, null, null).ConfigureAwait(false);
            }
        }

        Assert.That(log.Texts, Is.Empty);
        var present = (await GetMonstersAsync(game).ConfigureAwait(false)).CountBy(monster => (int)monster.Definition.Number).ToDictionary();
        Assert.Multiple(() =>
        {
            foreach (var entries in list.GroupBy(entry => entry.MonsterNumber))
            {
                Assert.That(present.GetValueOrDefault(entries.Key), Is.EqualTo(entries.Sum(entry => entry.MobCount * entry.MapNumbers.Count)), $"monster {entries.Key}");
            }
        });
        await KillOneOfEachAsync(game, list.Select(entry => (ushort)entry.MonsterNumber).Distinct(), [], log).ConfigureAwait(false);
    }

    /// <summary>The monsters of all waves of Loren Deep come and can be killed, the bosses 300 to 303 too.</summary>
    /// <param name="commonWeight">The weight of the common assault; the other assault is the special raid.</param>
    /// <returns>The task.</returns>
    [TestCase(1)]
    [TestCase(0)]
    public async Task MonstersOfLorenDeepComeAsync(int commonWeight)
    {
        var errors = new Errors();
        await using var game = await CreateGameAsync(false, errors).ConfigureAwait(false);
        var settings = new S6EventsConfiguration { Enabled = true, LorenDeepCommonAssaultWeight = commonWeight, LorenDeepSpecialRaidWeight = 1 - commonWeight };
        var plugIn = new S6EventsPlugIn { Configuration = settings };
        await plugIn.StartLorenDeepAsync(game, settings, DateTime.UtcNow).ConfigureAwait(false);
        await plugIn.SpawnLorenWaveAsync(game, settings, 2).ConfigureAwait(false);
        await plugIn.SpawnLorenWaveAsync(game, settings, 3).ConfigureAwait(false);

        var type = commonWeight == 1 ? LorenDeepEngine.AssaultType.CommonAssault : LorenDeepEngine.AssaultType.SpecialRaid;
        var expected = Enumerable.Range(1, 3).SelectMany(wave => LorenDeepEngine.GetWaveSpawns(type, wave)).Select(entry => (ushort)entry.MonsterNumber).Distinct().ToList();
        Assert.That(errors.Texts, Is.Empty);
        await KillOneOfEachAsync(game, expected, [], errors).ConfigureAwait(false);
    }

    /// <summary>A monster with wrong data is written to the log, and the rest of the list comes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AWrongMonsterDoesNotKeepTheOthersAwayAsync()
    {
        var errors = new Errors();
        await using var game = await CreateGameAsync(false, errors).ConfigureAwait(false);
        MakeWrong(game, 78);
        MakeWrong(game, 300);

        var list = await StartAsync(new GoldenInvasionPlugIn(), InvasionConfigurationDefaults.Golden, game).ConfigureAwait(false);
        await AssertCompleteAsync(game, list.Where(spawn => spawn.MonsterId != 78)).ConfigureAwait(false);
        Assert.That(errors.Texts, Has.Exactly(1).Contains("Monster 78 "));

        var settings = new S6EventsConfiguration { Enabled = true, LorenDeepCommonAssaultWeight = 0, LorenDeepSpecialRaidWeight = 1 };
        var plugIn = new S6EventsPlugIn { Configuration = settings };
        await plugIn.StartLorenDeepAsync(game, settings, DateTime.UtcNow).ConfigureAwait(false);
        Assert.That(errors.Texts, Has.Exactly(1).Contains("Monster 300 "));

        MakeWrong(game, 26);
        var map = (await game.GetMapAsync(0).ConfigureAwait(false))!;
        var before = Count(map);
        var seasonNine = new SeasonNineEventsPlugIn();
        await seasonNine.SpawnEventMobsAsync(game, map, "test", 26, 1, null, null).ConfigureAwait(false);
        await seasonNine.SpawnEventMobsAsync(game, map, "test", 53, 1, null, null).ConfigureAwait(false);
        before[53] = before.GetValueOrDefault(53) + 1;
        Assert.That(Count(map), Is.EquivalentTo(before), "only the right monster was added");
        Assert.That(errors.Texts, Has.Exactly(1).Contains("Monster 26 "));

        // A monster which walks to another part of the map meanwhile can be listed twice.
        static Dictionary<int, int> Count(GameMap map)
            => map.GetAttackablesInRange(new Point(128, 128), byte.MaxValue).OfType<Monster>().Distinct().CountBy(monster => (int)monster.Definition.Number).ToDictionary();

        static void MakeWrong(IGameContext game, short number)
            => game.Configuration.Monsters.Single(monster => monster.Number == number).Attributes.First().AttributeDefinition = null;
    }

    private static async Task<GameContext> CreateGameAsync(bool isClassic, Errors errors, bool isSeasonNine = false)
    {
        var provider = new InMemoryPersistenceContextProvider();
        IDataInitializationPlugIn initialization = isClassic
            ? new Persistence.Initialization.Version097d.DataInitialization(provider, new NullLoggerFactory())
            : new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await initialization.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        var configuration = (await provider.CreateNewContext().GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        if (isSeasonNine)
        {
            var context = provider.CreateNewContext();
            await new SeasonNineMonstersUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
            await new SeasonNineMapsAndGatesUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        }

        configuration.RecoveryInterval = int.MaxValue;
        foreach (var map in configuration.Maps)
        {
            // Only the monsters of the invasion are wanted here.
            map.MonsterSpawns.Clear();
        }

        var drops = new DefaultDropGenerator(configuration, Rand.GetRandomizer());
        var maps = new MapInitializer(configuration, new NullLogger<MapInitializer>(), drops, null);
        var game = new GameContext(configuration, provider, maps, errors, new PlugInManager(null, new NullLoggerFactory(), null, null), drops, new ConfigurationChangeMediator());
        maps.PlugInManager = game.PlugInManager;
        maps.PathFinderPool = game.PathFinderPool;
        return game;
    }

    private static async Task<IList<InvasionSpawnConfiguration>> StartAsync(BaseInvasionPlugIn<PeriodicInvasionConfiguration> plugIn, PeriodicInvasionConfiguration settings, GameContext game)
    {
        settings.PreStartMessageDelay = TimeSpan.Zero;
        plugIn.Configuration = settings;
        plugIn.ForceStart();
        await plugIn.ExecuteTaskAsync(game).ConfigureAwait(false);
        await plugIn.ExecuteTaskAsync(game).ConfigureAwait(false);
        return settings.Mobs.Where(spawn => game.Configuration.Monsters.Any(monster => monster.Number == spawn.MonsterId)).ToList();
    }

    private static async Task AssertCompleteAsync(IGameContext game, IEnumerable<InvasionSpawnConfiguration> list)
    {
        var present = (await GetMonstersAsync(game).ConfigureAwait(false)).CountBy(monster => (ushort)monster.Definition.Number).ToDictionary();
        Assert.Multiple(() =>
        {
            foreach (var spawns in list.GroupBy(spawn => spawn.MonsterId))
            {
                Assert.That(present.GetValueOrDefault(spawns.Key), Is.GreaterThanOrEqualTo(spawns.Sum(spawn => spawn.Count)), $"monster {spawns.Key}");
            }
        });
    }

    private static async Task<List<Monster>> GetMonstersAsync(IGameContext game)
    {
        var result = new List<Monster>();
        foreach (var definition in game.Configuration.Maps.Where(map => map.Discriminator == 0))
        {
            if (await game.GetMapAsync((ushort)definition.Number).ConfigureAwait(false) is { } map)
            {
                result.AddRange(map.GetAttackablesInRange(new Point(128, 128), byte.MaxValue).OfType<Monster>());
            }
        }

        return result;
    }

    private static async Task KillOneOfEachAsync(GameContext game, IEnumerable<ushort> numbers, Dictionary<ushort, byte> boxes, Errors log)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(game).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        var monsters = await GetMonstersAsync(game).ConfigureAwait(false);
        var victims = numbers.Select(number => (Number: number, Monster: monsters.FirstOrDefault(monster => monster.Definition.Number == number))).ToList();
        Assert.That(victims.Where(victim => victim.Monster is null).Select(victim => victim.Number), Is.Empty, "these didn't come");
        foreach (var (_, monster) in victims)
        {
            await monster!.ReflectDamageAsync(player, uint.MaxValue).ConfigureAwait(false);
        }

        Assert.That(victims.Where(victim => victim.Monster!.IsAlive).Select(victim => victim.Number), Is.Empty, "these can't be killed");
        foreach (var (number, monster) in victims.Where(victim => boxes.ContainsKey(victim.Number)))
        {
            // The drop comes a second after the death.
            Assert.That(
                () => monster!.CurrentMap.GetDropsInRange(monster.Position, 5).OfType<DroppedItem>().Any(drop => drop.Item is { Level: var level, Definition: { Group: 14, Number: 11 } } && level == boxes[number]),
                Is.True.After(10).Seconds.PollEvery(100).MilliSeconds,
                $"the box of monster {number}, log: {string.Join(Environment.NewLine, log.Texts)}");
        }
    }

    /// <summary>Keeps the errors of the log.</summary>
    private sealed class Errors : ILoggerFactory, ILogger
    {
        private readonly ConcurrentQueue<string> _texts = new();

        public IEnumerable<string> Texts => this._texts;

        public void AddProvider(ILoggerProvider provider)
        {
            // There's only this one.
        }

        public ILogger CreateLogger(string categoryName) => this;

        public void Dispose()
        {
            // Nothing to release.
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error || exception is not null)
            {
                this._texts.Enqueue(formatter(state, exception) + exception);
            }
        }
    }
}

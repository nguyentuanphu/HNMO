// <copyright file="EveryNpcAndMonsterTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Goes through every map of a new world: each NPC answers to a click, each monster can be hit, dies, gives experience
/// and comes back.
/// </summary>
[TestFixture]
[NonParallelizable]
public class EveryNpcAndMonsterTest
{
    /// <summary>Each NPC answers, also when the window of the one before was never closed.</summary>
    /// <param name="isClassic">If set to <c>true</c>, the world of Classic 0.97d.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task EveryNpcAnswersAsync(bool isClassic)
    {
        var log = new ErrorLog();
        await using var context = await CreateContextAsync(isClassic, log).ConfigureAwait(false);
        var silent = new ConcurrentBag<string>();
        var unknown = new ConcurrentBag<string>();
        var unreachable = new ConcurrentBag<string>();
        var count = 0;
        await Parallel.ForEachAsync(context.Configuration.Maps.Where(m => m.IsActive && ClassicRules.IsMapAllowed(m.Number, m.Discriminator)), new ParallelOptions { MaxDegreeOfParallelism = 16 }, async (definition, _) =>
        {
            foreach (var isEventNpc in new[] { false, true })
            {
                var spawns = definition.MonsterSpawns
                    .Where(s => s.MonsterDefinition is { IsActive: true, ObjectKind: NpcObjectKind.PassiveNpc } && isEventNpc == (s.SpawnTrigger != SpawnTrigger.Automatic))
                    .DistinctBy(s => (s.MonsterDefinition, s.X1, s.Y1)).ToList();
                if (spawns.Count == 0)
                {
                    continue;
                }

                var map = new GameMap(definition, TimeSpan.FromMinutes(1), 8);
                var player = await CreatePlayerAsync(context, definition).ConfigureAwait(false);
                player.CurrentMap = map;
                foreach (var spawn in spawns)
                {
                    Interlocked.Increment(ref count);
                    var name = $"map {definition.Number}.{definition.Discriminator} {definition.Name}: {spawn.MonsterDefinition!.Number} {spawn.MonsterDefinition.Designation} at {spawn.X1},{spawn.Y1}{(isEventNpc ? $" ({spawn.SpawnTrigger})" : string.Empty)}, window {spawn.MonsterDefinition.NpcWindow}";
                    if (!CanStandNextTo(map, spawn))
                    {
                        unreachable.Add(name);
                    }

                    var npc = new NonPlayerCharacter(spawn, spawn.MonsterDefinition, map) { Position = new Point(spawn.X1, spawn.Y1) };
                    player.Position = npc.Position;
                    player.Answers.Clear();
                    try
                    {
                        await new TalkNpcAction().TalkToNpcAsync(player, npc).AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        silent.Add($"{name}: {ex.GetType().Name} {ex.Message}\n{ex.StackTrace?.Split('\n').FirstOrDefault()}");
                        continue;
                    }

                    var answers = player.Answers.ToArray();
                    if (answers.Length == 0 && player.PlayerState.CurrentState == PlayerState.ChangingMap)
                    {
                        // It took the player to another map.
                        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
                        player.CurrentMap = map;
                    }
                    else if (answers.Length == 0 && spawn.MonsterDefinition.Number is (WerewolfQuarrelNpcPlugin.WerewolfQuarrelNumber or HNMO.GameLogic.Resets.GatekeeperNpcPlugin.GatekeeperNumber))
                    {
                        // The game itself opens the question whether to enter.
                        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened), name);
                    }
                    else if (answers.Length == 0)
                    {
                        silent.Add($"{name}: no answer, state {player.PlayerState.CurrentState}");
                    }
                    else if (answers.Any(a => a.Contains("not implemented", StringComparison.OrdinalIgnoreCase) || a.Contains("TalkingNotImplemented")))
                    {
                        unknown.Add($"{name}: {answers[0]}");
                    }
                }
            }
        }).ConfigureAwait(false);

        TestContext.Out.WriteLine($"{count} NPCs, {silent.Count} silent, {unknown.Count} without a function, {unreachable.Count} without a place next to them");
        Print("SILENT", silent);
        Print("NOFUNCTION", unknown);
        Print("UNREACHABLE", unreachable);
        Print("LOG", log.Messages());
        Assert.That(count, Is.GreaterThan(30), "test setup");
        Assert.That(silent, Is.Empty);
    }

    /// <summary>Each monster of each map loses health by hits, dies at 0, gives experience and drops, and comes back.</summary>
    /// <param name="isClassic">If set to <c>true</c>, the world of Classic 0.97d.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task EveryMonsterDiesAndComesBackAsync(bool isClassic)
    {
        var log = new ErrorLog();
        await using var context = await CreateContextAsync(isClassic, log).ConfigureAwait(false);
        var generator = new DefaultDropGenerator(context.Configuration, Rand.GetRandomizer());
        var faults = new ConcurrentBag<string>();
        var withoutDrop = new ConcurrentBag<string>();
        var kills = 0;
        var respawns = 0;
        var most = new ConcurrentBag<(int Hits, string Name)>();
        foreach (var monster in context.Configuration.Monsters)
        {
            monster.RespawnDelay = TimeSpan.FromMilliseconds(100);
        }

        await Parallel.ForEachAsync(context.Configuration.Maps.Where(m => m.IsActive && ClassicRules.IsMapAllowed(m.Number, m.Discriminator)), new ParallelOptions { MaxDegreeOfParallelism = 16 }, async (definition, _) =>
        {
            var spawns = definition.MonsterSpawns
                .Where(s => s.MonsterDefinition is { IsActive: true, ObjectKind: NpcObjectKind.Monster or NpcObjectKind.Destructible })
                .DistinctBy(s => (s.MonsterDefinition, IsAutomatic: s.SpawnTrigger == SpawnTrigger.Automatic)).ToList();
            if (spawns.Count == 0)
            {
                return;
            }

            var map = new GameMap(definition, TimeSpan.FromMinutes(1), 8);
            OpenTerrain(context.Configuration, map);
            var player = await CreatePlayerAsync(context, definition).ConfigureAwait(false);
            player.CurrentMap = map;
            foreach (var spawn in spawns)
            {
                var monsterDefinition = spawn.MonsterDefinition!;
                var name = $"map {definition.Number}.{definition.Discriminator} {definition.Name}: {monsterDefinition.Number} {monsterDefinition.Designation} ({monsterDefinition.ObjectKind}, {spawn.SpawnTrigger})";
                try
                {
                    AttackableNpcBase monster = monsterDefinition.ObjectKind == NpcObjectKind.Destructible
                        ? new Destructible(spawn, monsterDefinition, map, null, NullDropGenerator.Instance, context.PlugInManager)
                        : new Monster(spawn, monsterDefinition, map, NullDropGenerator.Instance, new NullMonsterIntelligence(), context.PlugInManager, context.PathFinderPool);
                    monster.Initialize();
                    await map.AddAsync(monster).ConfigureAwait(false);
                    monster.OnSpawn();
                    if (map.Terrain.SafezoneMap[monster.Position.X, monster.Position.Y])
                    {
                        faults.Add($"{name}: spawned in the safezone at {monster.Position}");
                        continue;
                    }

                    var full = monster.Health;
                    if (full <= 0)
                    {
                        faults.Add($"{name}: spawned with health {full}, alive {monster.IsAlive}");
                        continue;
                    }

                    // Standing next to it, outside of the safezone.
                    player.Position = monster.Position;
                    var died = 0;
                    monster.Died += (_, _) => Interlocked.Increment(ref died);
                    var hits = 0;
                    var experience = player.SelectedCharacter!.Experience;
                    while (monster.IsAlive && hits < 4000)
                    {
                        hits++;
                        await monster.AttackByAsync(player, null, false).ConfigureAwait(false);
                        if (hits == 200 && monster.Health == full)
                        {
                            break;
                        }
                    }

                    most.Add((hits, name));
                    if (monster.IsAlive)
                    {
                        faults.Add($"{name}: still alive after {hits} hits, health {monster.Health} of {full}");
                        continue;
                    }

                    Interlocked.Increment(ref kills);
                    if (monster.Health > 0 || died != 1)
                    {
                        faults.Add($"{name}: dead with health {monster.Health}, died {died} times");
                    }

                    if (monsterDefinition.ObjectKind == NpcObjectKind.Monster && player.SelectedCharacter.Experience <= experience)
                    {
                        faults.Add($"{name}: no experience");
                    }

                    if (monsterDefinition.ObjectKind == NpcObjectKind.Monster)
                    {
                        var hasDrop = false;
                        for (var i = 0; i < 40; i++)
                        {
                            var (items, money) = await generator.GenerateItemDropsAsync(monsterDefinition, 1000, player, definition).ConfigureAwait(false);
                            hasDrop |= items.ToList().Count > 0 || money > 0;
                        }

                        if (!hasDrop)
                        {
                            withoutDrop.Add(name);
                        }
                    }

                    if (spawn.SpawnTrigger == SpawnTrigger.Automatic)
                    {
                        for (var i = 0; i < 100 && !monster.IsAlive; i++)
                        {
                            await Task.Delay(50).ConfigureAwait(false);
                        }

                        if (!monster.IsAlive || monster.Health != full)
                        {
                            faults.Add($"{name}: didn't come back, alive {monster.IsAlive}, health {monster.Health} of {full}");
                        }
                        else
                        {
                            Interlocked.Increment(ref respawns);
                        }
                    }
                }
                catch (Exception ex)
                {
                    faults.Add($"{name}: {ex.GetType().Name} {ex.Message}\n{string.Join('\n', ex.StackTrace?.Split('\n').Take(3) ?? [])}");
                }
            }
        }).ConfigureAwait(false);

        TestContext.Out.WriteLine($"{kills} kinds of monsters on their maps died, {respawns} came back; most hits: {string.Join("; ", most.OrderByDescending(m => m.Hits).Take(3))}");
        Print("FAULT", faults);
        Print("NODROP", withoutDrop);
        Print("LOG", log.Messages());
        Assert.That(kills, Is.GreaterThan(50), "test setup");
        Assert.That(faults, Is.Empty);
    }

    private static void Print(string title, IEnumerable<string> lines)
    {
        foreach (var line in lines.Order().Take(150))
        {
            TestContext.Out.WriteLine($"{title} {line}");
        }
    }

    /// <summary>The bridges, gates and floors of an event map, as they are when the event is over.</summary>
    private static void OpenTerrain(GameConfiguration configuration, GameMap map)
    {
        foreach (var change in configuration.MiniGameDefinitions
                     .Where(game => game.Entrance?.Map == map.Definition)
                     .SelectMany(game => game.ChangeEvents)
                     .SelectMany(e => e.TerrainChanges)
                     .Where(change => !change.SetTerrainAttribute))
        {
            for (int x = change.StartX; x <= change.EndX; x++)
            {
                for (int y = change.StartY; y <= change.EndY; y++)
                {
                    if (change.TerrainAttribute == TerrainAttributeType.Safezone)
                    {
                        map.Terrain.SafezoneMap[x, y] = false;
                    }
                    else
                    {
                        map.Terrain.WalkMap[x, y] = true;
                    }
                }
            }
        }
    }

    private static bool CanStandNextTo(GameMap map, MonsterSpawnArea spawn)
    {
        for (var x = Math.Max(0, spawn.X1 - 3); x <= Math.Min(255, spawn.X1 + 3); x++)
        {
            for (var y = Math.Max(0, spawn.Y1 - 3); y <= Math.Min(255, spawn.Y1 + 3); y++)
            {
                if ((x, y) != (spawn.X1, spawn.Y1) && map.Terrain.WalkMap[x, y])
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static async Task<GameContext> CreateContextAsync(bool isClassic, ErrorLog log)
    {
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase data = isClassic
            ? new Persistence.Initialization.Version097d.DataInitialization(provider, new NullLoggerFactory())
            : new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await data.CreateInitialDataAsync(1, true).ConfigureAwait(false);
        var configuration = (await provider.CreateNewContext().GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        configuration.RecoveryInterval = int.MaxValue;
        var maps = new MapInitializer(configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var context = new GameContext(configuration, provider, maps, log, new PlugInManager([.. configuration.PlugInConfigurations], log, null, new ByDataSourceReferenceHandler(new GameConfigurationCopySource(configuration, provider))), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        maps.PlugInManager = context.PlugInManager;
        maps.PathFinderPool = context.PathFinderPool;
        return context;
    }

    private static async Task<AnsweredPlayer> CreatePlayerAsync(GameContext context, GameMapDefinition map)
    {
        var character = PlayerTestHelper.CreateCharacter(context);
        character.Name = $"M{map.Number}D{map.Discriminator}";
        var player = new AnsweredPlayer(context);
        await PlayerTestHelper.EnterWorldAsync(player, character).ConfigureAwait(false);
        var vault = new Mock<ItemStorage>();
        vault.Setup(v => v.Items).Returns(new List<Item>());
        Mock.Get(player.Account!).Setup(account => account.Vault).Returns(vault.Object);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        player.IsAlive = true;
        player.Attributes![Stats.Level] = Math.Min(380, context.Configuration.MaximumLevel - 1);
        player.Attributes.AddElement(new SimpleElement(100000, AggregateType.AddRaw), Stats.AttackRatePvm);
        player.Attributes.AddElement(new SimpleElement(100000, AggregateType.AddRaw), Stats.MinimumPhysBaseDmg);
        player.Attributes.AddElement(new SimpleElement(100000, AggregateType.AddRaw), Stats.MaximumPhysBaseDmg);
        return player;
    }

    private sealed class AnsweredPlayer(IGameContext gameContext) : Player(gameContext)
    {
        public ConcurrentQueue<string> Answers { get; } = new();

        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new Views(this);

        private sealed class Views(AnsweredPlayer player) : ICustomPlugInContainer<IViewPlugIn>
        {
            private readonly ConcurrentDictionary<Type, object?> _views = new();

            public T? GetPlugIn<T>()
                where T : class, IViewPlugIn
                => typeof(T) == typeof(IMapChangePlugIn) ? null : this._views.GetOrAdd(typeof(T), _ => Create<T>()) as T;

            private T Create<T>()
                where T : class, IViewPlugIn
            {
                var mock = new Mock<T> { DefaultValue = DefaultValue.Empty };
                return RecordingProxy<T>.Create(mock.Object, player.Answers);
            }
        }
    }

    private class RecordingProxy<T> : System.Reflection.DispatchProxy
        where T : class
    {
        private T _inner = null!;
        private ConcurrentQueue<string> _answers = null!;

        public static T Create(T inner, ConcurrentQueue<string> answers)
        {
            var proxy = Create<T, RecordingProxy<T>>();
            ((RecordingProxy<T>)(object)proxy)._inner = inner;
            ((RecordingProxy<T>)(object)proxy)._answers = answers;
            return proxy;
        }

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            this._answers.Enqueue($"{typeof(T).Name}.{targetMethod!.Name}({string.Join(", ", args ?? [])})");
            return targetMethod.Invoke(this._inner, args);
        }
    }

    private sealed class ErrorLog : ILoggerFactory, ILogger
    {
        private readonly ConcurrentDictionary<string, int> _messages = new();

        public IEnumerable<string> Messages() => this._messages.Select(m => $"{m.Value} x {m.Key}");

        public ILogger CreateLogger(string categoryName) => this;

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error)
            {
                this._messages.AddOrUpdate($"{formatter(state, exception)} {exception?.GetType().Name} {exception?.Message} {exception?.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}", 1, (_, n) => n + 1);
            }
        }
    }
}

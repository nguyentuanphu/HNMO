// <copyright file="PlayersDieInMonsterFightsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Trade;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Players fight the real monsters of a new world, which hit back by their own intelligence, while the players walk,
/// drink, teleport, talk to NPCs and get invitations. Whoever has no health left dies and comes back.
/// </summary>
[TestFixture]
[NonParallelizable]
public class PlayersDieInMonsterFightsTest
{
    /// <summary>No player stands there without health, and nobody stays dead.</summary>
    /// <param name="isClassic">If set to <c>true</c>, the world of Classic 0.97d.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task NobodyLivesWithoutHealthAsync(bool isClassic)
    {
        var isEverywhere = Environment.GetEnvironmentVariable("HNMO_FIGHT_MAPS") == "all";
        var playersPerSpawn = isEverywhere ? 1 : 2;
        var duration = TimeSpan.FromSeconds(int.TryParse(Environment.GetEnvironmentVariable("HNMO_FIGHT_SECONDS"), out var s) ? s : 5);
        var (context, maps) = await CreateWorldAsync(isClassic).ConfigureAwait(false);
        await using var ownedContext = context;
        var configuration = context.Configuration;
        var fighters = new List<Fighter>();
        foreach (var definition in configuration.Maps.Where(m => m.Discriminator == 0 && (isEverywhere || m.Number is 0 or 1 or 2 or 3 or 4 or 7 or 8 or 10)))
        {
            if (await context.GetMapAsync((ushort)definition.Number).ConfigureAwait(false) is not { } map)
            {
                continue;
            }

            if (isEverywhere)
            {
                // The monsters of the events and invasions come later, so that nobody would stand there yet.
                foreach (var spawn in definition.MonsterSpawns.Where(s => s.SpawnTrigger != SpawnTrigger.Automatic && s.MonsterDefinition is { ObjectKind: NpcObjectKind.Monster }).DistinctBy(s => s.MonsterDefinition).ToList())
                {
                    await maps.InitializeSpawnAsync(0, map, spawn).ConfigureAwait(false);
                }
            }

            var monsters = map.GetAttackablesInRange(new Point(128, 128), 200).OfType<Monster>()
                .Where(m => m.Definition.ObjectKind == NpcObjectKind.Monster).DistinctBy(m => m.Definition).ToList();
            foreach (var monster in monsters)
            {
                for (var i = 0; i < playersPerSpawn; i++)
                {
                    var character = PlayerTestHelper.CreateCharacter(context);
                    character.Name = $"F{fighters.Count}";
                    var player = new TestPlayer(context, fighters.Count % 4 == 0);
                    await PlayerTestHelper.EnterWorldAsync(player, character).ConfigureAwait(false);
                    player.RespawnDelay = TimeSpan.FromMilliseconds(150);
                    var vault = new Moq.Mock<ItemStorage>();
                    vault.Setup(v => v.Items).Returns(new List<Item>());
                    Moq.Mock.Get(player.Account!).Setup(account => account.Vault).Returns(vault.Object);
                    fighters.Add(new Fighter(player, monster, $"map {definition.Number}, {monster.Definition.Designation}"));
                }
            }
        }

        for (var i = 0; i < fighters.Count; i++)
        {
            fighters[i].Partner = fighters[(i ^ 1) < fighters.Count ? i ^ 1 : 0].Player;
        }

        var faults = new ConcurrentBag<string>();
        using var end = new CancellationTokenSource(duration);
        var watcher = new Thread(() =>
        {
            // A thread of its own sees when the shared threads don't get to their work.
            var sw = Stopwatch.StartNew();
            while (!end.IsCancellationRequested)
            {
                var asked = sw.ElapsedMilliseconds;
                using var ran = new ManualResetEventSlim();
                ThreadPool.UnsafeQueueUserWorkItem(_ => { try { ran.Set(); } catch (ObjectDisposedException) { } }, null);
                if (!ran.Wait(3000) && Environment.GetEnvironmentVariable("HNMO_STACK_TOOL") is { Length: > 0 } tool)
                {
                    using var dump = Process.Start(new ProcessStartInfo("/bin/sh", $"-c \"{tool} report -p {Environment.ProcessId} > {tool}-$(date +%s).txt 2>&1\""));
                    dump!.WaitForExit(20000);
                    ran.Wait();
                }

                var lag = sw.ElapsedMilliseconds - asked;
                if (lag > 500)
                {
                    TestContext.Progress.WriteLine($"LAG at {asked} ms: {lag} ms, threads {ThreadPool.ThreadCount}, waiting work {ThreadPool.PendingWorkItemCount}, gc {GC.CollectionCount(2)}, paused {GC.GetTotalPauseDuration().TotalMilliseconds:F0} ms");
                }

                Thread.Sleep(20);
            }
        });
        watcher.Start();
        await Task.WhenAll(fighters.Select(f => Task.Run(() => FightAsync(f, end.Token)))
            .Concat(fighters.Select(f => Task.Run(() => DisturbAsync(f, end.Token))))
            .Concat(fighters.Select(f => Task.Run(() => WatchAsync(f, faults, end.Token))))).ConfigureAwait(false);

        TestContext.Out.WriteLine($"{(isClassic ? "Classic" : HnmoSeasonInstanceName)}: {fighters.Count} players, {fighters.Sum(f => f.Hits)} hits, {fighters.Sum(f => f.Deaths)} deaths, {fighters.Sum(f => f.Trades)} trade requests, {fighters.Sum(f => f.Summons)} summons, {fighters.Sum(f => f.Dialogs)} NPC windows, {fighters.Sum(f => f.PlayerHits)} hits by players, {fighters.Count(f => f.Deaths == 0)} without a death, longest time without health and alive {fighters.Max(f => f.LongestMs)} ms");
        TestContext.Out.WriteLine("exceptions: " + string.Join("; ", Swallowed.OrderByDescending(e => e.Value).Take(6).Select(e => $"{e.Value} x {e.Key}")));
        Assert.That(fighters.Sum(f => f.Deaths), Is.GreaterThan(fighters.Count), "test setup");
        Assert.That(new[] { fighters.Sum(f => f.Trades), fighters.Sum(f => f.Summons), fighters.Sum(f => f.Dialogs) }, Is.All.GreaterThan(0), "test setup");
        Assert.That(faults, Is.Empty, string.Join('\n', faults.Take(30)));
    }

    /// <summary>
    /// A player who leaves in the middle of a fight, while it dies or just after it died, is alive and has health when it
    /// comes back, and it can fight and die again.
    /// </summary>
    /// <param name="isClassic">If set to <c>true</c>, the world of Classic 0.97d.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task WhoLeavesInAFightComesBackAliveAsync(bool isClassic)
    {
        const int playerCount = 40;
        var rounds = int.TryParse(Environment.GetEnvironmentVariable("HNMO_LEAVE_ROUNDS"), out var r) ? r : 6;
        var (context, _) = await CreateWorldAsync(isClassic).ConfigureAwait(false);
        await using var ownedContext = context;
        var map = (await context.GetMapAsync(0).ConfigureAwait(false))!;
        var monsters = map.GetAttackablesInRange(new Point(128, 128), 200).OfType<Monster>().Where(m => m.Definition.ObjectKind == NpcObjectKind.Monster).ToList();
        var faults = new ConcurrentBag<string>();
        int leftDead = 0, leftAlive = 0;
        await Task.WhenAll(Enumerable.Range(0, playerCount).Select(index => Task.Run(async () =>
        {
            var character = PlayerTestHelper.CreateCharacter(context);
            character.Name = $"L{index}";
            for (var round = 0; round < rounds; round++)
            {
                var player = new TestPlayer(context, index % 4 == 0);
                await PlayerTestHelper.EnterWorldAsync(player, character).ConfigureAwait(false);
                await WaitUntilOnMapAsync(player).ConfigureAwait(false);
                var health = player.Attributes![Stats.CurrentHealth];
                if (!player.IsAlive || !(health >= 1) || player.CurrentMap is null)
                {
                    faults.Add($"{character.Name}, round {round}: alive {player.IsAlive}, health {health}, map {player.CurrentMap?.Definition.Number}");
                }

                player.RespawnDelay = TimeSpan.FromMilliseconds(Rand.NextInt(1, 60));
                var died = 0;
                player.Died += (_, _) => Interlocked.Increment(ref died);
                var monster = monsters[Rand.NextInt(0, monsters.Count)];
                await player.WarpToAsync(new ExitGate { Map = map.Definition, X1 = monster.Position.X, X2 = monster.Position.X, Y1 = monster.Position.Y, Y2 = monster.Position.Y }).ConfigureAwait(false);
                await WaitUntilOnMapAsync(player).ConfigureAwait(false);
                var fight = Task.Run(async () =>
                {
                    for (var i = 0; i < 400 && player.PlayerState.CurrentState != PlayerState.Disconnected && player.IsAlive; i++)
                    {
                        // Poison doesn't ask for the safezone and misses nobody.
                        await player.ApplyPoisonDamageAsync(monster, 5).ConfigureAwait(false);
                        await player.AttackByAsync(monster, null, false).ConfigureAwait(false);
                        await Task.Yield();
                    }
                });
                if (round % 2 == 0)
                {
                    await fight.ConfigureAwait(false);
                }

                await Task.Delay(Rand.NextInt(0, round % 3 == 2 ? 80 : 3)).ConfigureAwait(false);
                await player.DisconnectAsync().ConfigureAwait(false);
                _ = died > 0 ? Interlocked.Increment(ref leftDead) : Interlocked.Increment(ref leftAlive);
                try
                {
                    await fight.ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is NullReferenceException or InvalidOperationException or ObjectDisposedException)
                {
                    // The player is gone in between.
                }

                await player.DisposeAsync().ConfigureAwait(false);
            }
        }))).WaitAsync(TimeSpan.FromMinutes(5)).ConfigureAwait(false);

        TestContext.Out.WriteLine($"{(isClassic ? "Classic" : HnmoSeasonInstanceName)}: left after a death {leftDead}, left without a death {leftAlive}");
        Assert.That(leftDead, Is.GreaterThan(playerCount), "test setup");
        Assert.That(faults, Is.Empty, string.Join('\n', faults.Take(30)));
        Assert.That(map.GetAttackablesInRange(new Point(128, 128), 200).OfType<Player>(), Is.Empty, "nobody who left is still on the map");
        Assert.That(monsters.Where(m => !m.IsAlive).Select(m => m.Definition.Designation), Is.Empty, "nobody hit the monsters");
    }

    private static readonly ConcurrentDictionary<string, int> Swallowed = new();

    private static string HnmoSeasonInstanceName => Environment.GetEnvironmentVariable("HNMO_SEASON") ?? "s6";

    private static async Task WaitUntilOnMapAsync(Player player)
    {
        for (var i = 0; i < 2000 && player is not { CurrentMap: not null, IsAlive: true }; i++)
        {
            await Task.Delay(5).ConfigureAwait(false);
        }
    }

    private static async Task<(GameContext Context, MapInitializer Maps)> CreateWorldAsync(bool isClassic)
    {
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase data = isClassic
            ? new Persistence.Initialization.Version097d.DataInitialization(provider, new NullLoggerFactory())
            : new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await data.CreateInitialDataAsync(1, true).ConfigureAwait(false);
        var configuration = (await provider.CreateNewContext().GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        configuration.RecoveryInterval = int.MaxValue;
        var maps = new MapInitializer(configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var context = new GameContext(configuration, provider, maps, new NullLoggerFactory(), new PlugInManager([.. configuration.PlugInConfigurations], new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        maps.PlugInManager = context.PlugInManager;
        maps.PathFinderPool = context.PathFinderPool;

        foreach (var monster in configuration.Monsters.Where(m => m.ObjectKind == NpcObjectKind.Monster))
        {
            monster.MoveDelay /= 10;
            monster.AttackDelay /= 10;
        }

        return (context, maps);
    }

    private static async Task FightAsync(Fighter fighter, CancellationToken end)
    {
        var player = fighter.Player;
        player.Died += (_, _) => Interlocked.Increment(ref fighter.Deaths);
        while (!end.IsCancellationRequested)
        {
            try
            {
                if (player is { IsAlive: true, CurrentMap: not null })
                {
                    if (player.CurrentMap != fighter.Monster.CurrentMap || player.IsAtSafezone() || player.GetDistanceTo(fighter.Monster) > 6)
                    {
                        var spot = fighter.Monster.Position;
                        await player.WarpToAsync(new ExitGate { Map = fighter.Monster.CurrentMap.Definition, X1 = spot.X, X2 = spot.X, Y1 = spot.Y, Y2 = spot.Y }).ConfigureAwait(false);
                    }
                    else
                    {
                        // The monster hits back by itself as well; here it hits with its real strength, but surely in reach.
                        var before = player.Attributes![Stats.CurrentHealth];
                        await player.AttackByAsync(fighter.Monster, null, false).ConfigureAwait(false);
                        await fighter.Monster.AttackByAsync(player, null, false).ConfigureAwait(false);
                        if (player.Attributes[Stats.CurrentHealth] < before)
                        {
                            Interlocked.Increment(ref fighter.Hits);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is NullReferenceException or InvalidOperationException)
            {
                // The player changes the map in between.
                Swallowed.AddOrUpdate($"{ex.GetType().Name} {(ex is NullReferenceException ? ex.StackTrace?.Split((char)10)[0].Trim().Split(" in ")[0] : ex.Message)}", 1, (_, count) => count + 1);
            }

            await Task.Delay(Rand.NextInt(1, 12), CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static async Task DisturbAsync(Fighter fighter, CancellationToken end)
    {
        var player = fighter.Player;
        var definitions = player.GameContext.Configuration.Monsters;
        var npcs = new[] { NpcWindow.VaultStorage, NpcWindow.ChaosMachine }.Select(window => definitions.FirstOrDefault(m => m.NpcWindow == window))
            .Append(definitions.First(m => m.MerchantStore is { Items.Count: > 0 }))
            .OfType<MonsterDefinition>()
            .Select(definition => new NonPlayerCharacter(null!, definition, null!)).ToList();
        var animal = definitions.First(m => m.ObjectKind == NpcObjectKind.Monster);
        while (!end.IsCancellationRequested)
        {
            try
            {
                switch (Rand.NextInt(0, 17))
                {
                    case 0:
                        await new TalkNpcAction().TalkToNpcAsync(player, npcs[Rand.NextInt(0, npcs.Count)]).ConfigureAwait(false);
                        if (player.PlayerState.CurrentState == PlayerState.NpcDialogOpened)
                        {
                            Interlocked.Increment(ref fighter.Dialogs);
                        }

                        break;
                    case 1:
                        await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);
                        break;
                    case 2:
                        await player.TryBeginPartyRequestAsync(player).ConfigureAwait(false);
                        break;
                    case 3:
                        await player.TryEndPartyRequestAsync().ConfigureAwait(false);
                        break;
                    case 4:
                        player.Attributes!.Restore(Stats.CurrentHealth, Stats.MaximumHealth, 30);
                        player.Attributes!.Restore(Stats.CurrentShield, Stats.MaximumShield, 30);
                        break;
                    case 5:
                        await player.RegenerateAsync().ConfigureAwait(false);
                        break;
                    case 6 when Environment.GetEnvironmentVariable("HNMO_FIGHT_READY") != "once":
                        // The client sends it after each map change and each teleport, also when nothing waits for it.
                        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
                        break;
                    case 7:
                        var to = new Point((byte)(player.Position.X + 1), player.Position.Y);
                        await player.WalkToAsync(to, new WalkingStep[] { new() { From = player.Position, To = to, Direction = Direction.East } }).ConfigureAwait(false);
                        break;
                    case 8:
                        if (await new TradeRequestAction().RequestTradeAsync(player, fighter.Partner!).ConfigureAwait(false))
                        {
                            Interlocked.Increment(ref fighter.Trades);
                        }

                        break;
                    case 9:
                        await new TradeAcceptAction().HandleTradeAcceptAsync(player, Rand.NextInt(0, 4) > 0).ConfigureAwait(false);
                        break;
                    case 10:
                        await new TradeCancelAction().CancelTradeAsync(player).ConfigureAwait(false);
                        break;
                    case 11:
                        if (player.Summon is null)
                        {
                            await player.CreateSummonedMonsterAsync(animal).ConfigureAwait(false);
                            Interlocked.Increment(ref fighter.Summons);
                        }

                        break;
                    case 12:
                        // Another player hits it, with and without its shield.
                        var health = fighter.Partner!.Attributes![Stats.CurrentHealth];
                        await fighter.Partner.AttackByAsync(player, null, false, 20).ConfigureAwait(false);
                        if (fighter.Partner.Attributes[Stats.CurrentHealth] < health)
                        {
                            Interlocked.Increment(ref fighter.PlayerHits);
                        }

                        break;
                    case 13:
                        await player.ReflectDamageAsync(fighter.Monster, 40).ConfigureAwait(false);
                        break;
                    case 14:
                        await player.ReflectDamageAsync(fighter.Partner!, 40).ConfigureAwait(false);
                        break;
                    case 15:
                        await player.ApplyBleedingDamageAsync(fighter.Monster, 15).ConfigureAwait(false);
                        break;
                    default:
                        await player.ApplyPoisonDamageAsync(fighter.Monster, 5).ConfigureAwait(false);
                        break;
                }
            }
            catch (Exception ex) when (ex is NullReferenceException or InvalidOperationException)
            {
                // The player changes the map in between.
                Swallowed.AddOrUpdate($"{ex.GetType().Name} {(ex is NullReferenceException ? ex.StackTrace?.Split((char)10)[0].Trim().Split(" in ")[0] : ex.Message)}", 1, (_, count) => count + 1);
            }

            await Task.Delay(Rand.NextInt(1, 25), CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static async Task WatchAsync(Fighter fighter, ConcurrentBag<string> faults, CancellationToken end)
    {
        const int limitMs = 3000;
        var player = fighter.Player;
        var withoutHealth = new Stopwatch();
        var dead = new Stopwatch();
        while (!end.IsCancellationRequested)
        {
            var isAliveWithoutHealth = player.IsAlive && player.CurrentMap is not null && !(player.Attributes![Stats.CurrentHealth] >= 1);
            Measure(withoutHealth, isAliveWithoutHealth);
            Measure(dead, !player.IsAlive);
            fighter.LongestMs = Math.Max(fighter.LongestMs, withoutHealth.ElapsedMilliseconds);
            if (withoutHealth.ElapsedMilliseconds > limitMs || dead.ElapsedMilliseconds > limitMs * 2)
            {
                faults.Add($"{fighter.Name}: health {player.Attributes![Stats.CurrentHealth]}, alive {player.IsAlive}, state {player.PlayerState.CurrentState.Name}, map {player.CurrentMap?.Definition.Number}, deaths {fighter.Deaths}");
                return;
            }

            await Task.Delay(3, CancellationToken.None).ConfigureAwait(false);
        }

        static void Measure(Stopwatch watch, bool isRunning)
        {
            if (!isRunning)
            {
                watch.Reset();
            }
            else if (!watch.IsRunning)
            {
                watch.Start();
            }
        }
    }

    private sealed class Fighter(Player player, Monster monster, string name)
    {
        public int Deaths;
        public int Hits;
        public int Trades;
        public int Summons;
        public int Dialogs;
        public int PlayerHits;

        public Player? Partner { get; set; }

        public Player Player { get; } = player;

        public Monster Monster { get; } = monster;

        public string Name { get; } = name;

        public long LongestMs { get; set; }
    }

    private sealed class TestPlayer(IGameContext gameContext, bool olderClient) : Player(gameContext)
    {
        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new ViewContainer(this, olderClient);

        private sealed class ViewContainer(Player player, bool olderClient) : ICustomPlugInContainer<IViewPlugIn>, IMapChangePlugIn, IShowTradeRequestPlugIn, IShowTradeRequestAnswerPlugIn
        {
            public T? GetPlugIn<T>()
                where T : class, IViewPlugIn
                => typeof(T) == typeof(IMapChangePlugIn) || typeof(T) == typeof(IShowTradeRequestPlugIn) || typeof(T) == typeof(IShowTradeRequestAnswerPlugIn) ? this as T
                    : olderClient && typeof(T) == typeof(IRespawnAfterDeathPlugIn) ? new Respawn() as T
                    : null;

            public ValueTask MapChangeAsync()
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(Rand.NextInt(0, 60)).ConfigureAwait(false);
                    await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
                });
                return ValueTask.CompletedTask;
            }

            public ValueTask MapChangeFailedAsync() => ValueTask.CompletedTask;

            public ValueTask ShowTradeRequestAsync(ITrader requester) => ValueTask.CompletedTask;

            public ValueTask ShowTradeRequestAnswerAsync(bool tradeAccepted) => ValueTask.CompletedTask;
        }

        private sealed class Respawn : IRespawnAfterDeathPlugIn
        {
            public ValueTask RespawnAsync() => ValueTask.CompletedTask;
        }
    }
}

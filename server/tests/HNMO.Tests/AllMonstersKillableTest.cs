// <copyright file="AllMonstersKillableTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Every monster of a new world can be hurt and killed, wherever it stands: no monster has values which make it immortal,
/// none gets onto a safe zone tile (where hits don't count), and none heals itself again and again while it's being fought.
/// </summary>
/// <remarks>The season of a server is read once per process: with <c>HNMO_SEASON=s9</c> the same tests check Season 9.</remarks>
[TestFixture]
[NonParallelizable]
public class AllMonstersKillableTest
{
    private const int MapSize = 256;

    /// <summary>The body of Maya only watches the fight in Kanturu; her hands are the monsters.</summary>
    private const short MayaBody = 364;

    /// <summary>The worlds: Season 6.3 (or Season 9, see the remarks) and Classic 0.97d.</summary>
    public enum World
    {
        /// <summary>The world of the season the tests run with.</summary>
        Main,

        /// <summary>The Classic 0.97d world.</summary>
        Classic,
    }

    /// <summary>The definitions of all monsters have usable values.</summary>
    /// <param name="world">The world.</param>
    /// <returns>The task.</returns>
    [TestCase(World.Main)]
    [TestCase(World.Classic)]
    public async Task EveryMonsterHasUsableValuesAsync(World world)
    {
        await using var game = await CreateGameAsync(world).ConfigureAwait(false);
        var spawns = game.Configuration.Maps.SelectMany(map => map.MonsterSpawns).ToLookup(spawn => spawn.MonsterDefinition);
        var faults = new List<string>();
        foreach (var monster in game.Configuration.Monsters)
        {
            var health = Value(monster, Stats.MaximumHealth);
            if (monster.ObjectKind != NpcObjectKind.Monster)
            {
                // Something which walks and hits like a monster but isn't one, so that nobody can fight it.
                if (health > 0 && monster.MoveRange > 0 && Value(monster, Stats.MaximumPhysBaseDmg) > 0 && monster.ObjectKind != NpcObjectKind.Guard && monster.Number != MayaBody)
                {
                    faults.Add($"{Name(monster)}: {monster.ObjectKind} with {health} life");
                }

                continue;
            }

            var defenseRate = Value(monster, Stats.DefenseRatePvm);
            var defense = Value(monster, Stats.DefenseBase);
            Check(health is >= 1 and < int.MaxValue, $"life {health}");
            Check(defense is >= 0 and < 100_000, $"defense {defense}");
            Check(defenseRate is >= 0 and < 100_000, $"defense rate {defenseRate}");
            Check(monster.MoveRange == 0 || monster.AttackRange > 0 || Value(monster, Stats.MaximumPhysBaseDmg) <= 0, "attacks without an attack range");
            Check(!spawns[monster].Any() || monster.AttackDelay > TimeSpan.Zero, "no attack delay, so its AI acts only once");
            Check(monster.MoveRange == 0 || monster.MoveDelay > TimeSpan.Zero, "moves without a delay");

            void Check(bool isFine, string fault)
            {
                if (!isFine)
                {
                    faults.Add($"{Name(monster)}: {fault}");
                }
            }
        }

        TestContext.Out.WriteLine($"{world}/{HnmoSeasonInstance.Current}: {game.Configuration.Monsters.Count(m => m.ObjectKind == NpcObjectKind.Monster)} monsters, {game.Configuration.Monsters.Count} definitions");
        Assert.That(faults, Is.Empty, string.Join('\n', faults));
    }

    /// <summary>
    /// Every monster, on every map it lives on, loses life by the hits of a beginner and dies by those of a strong player.
    /// Monsters which only exist without a spawn (invasions, events) are fought in the first town's fields.
    /// </summary>
    /// <param name="world">The world.</param>
    /// <returns>The task.</returns>
    [TestCase(World.Main)]
    [TestCase(World.Classic)]
    public async Task EveryMonsterTakesDamageAndDiesAsync(World world)
    {
        await using var game = await CreateGameAsync(world).ConfigureAwait(false);
        var faults = new List<string>();
        var fought = new HashSet<MonsterDefinition>();
        var fights = 0;
        var field = game.Configuration.Maps.First(map => map.Number == 0);
        var fieldMap = game.Maps.CreateGameMap(field);
        foreach (var definition in game.Configuration.Maps)
        {
            var spawns = game.Spawns[definition].Where(s => s.MonsterDefinition is { IsActive: true, ObjectKind: NpcObjectKind.Monster }).DistinctBy(s => s.MonsterDefinition).ToList();
            if (spawns.Count == 0)
            {
                continue;
            }

            var map = game.Maps.CreateGameMap(definition);
            foreach (var spawn in spawns)
            {
                fights++;
                fought.Add(spawn.MonsterDefinition!);
                await FightAsync(map, spawn).ConfigureAwait(false);
            }
        }

        foreach (var monster in game.Configuration.Monsters.Where(m => m is { IsActive: true, ObjectKind: NpcObjectKind.Monster } && !fought.Contains(m)).ToList())
        {
            fights++;
            await FightAsync(fieldMap, new MonsterSpawnArea { GameMap = field, MonsterDefinition = monster, X1 = 100, X2 = 200, Y1 = 60, Y2 = 200, Quantity = 1 }).ConfigureAwait(false);
        }

        TestContext.Out.WriteLine($"{world}/{HnmoSeasonInstance.Current}: {fights} fights, {fought.Count} monsters with a spawn");
        Assert.That(faults, Is.Empty, string.Join('\n', faults));

        async Task FightAsync(GameMap map, MonsterSpawnArea spawn)
        {
            var name = $"map {map.Definition.Number} {Name(spawn.MonsterDefinition!)}";
            try
            {
                if (await game.Maps.InitializeSpawnAsync(0, map, spawn).ConfigureAwait(false) is not Monster monster)
                {
                    if (map != fieldMap && spawn.SpawnTrigger != SpawnTrigger.Automatic)
                    {
                        // The event opens this area later: the monster is fought in the field.
                        fought.Remove(spawn.MonsterDefinition!);
                        return;
                    }

                    faults.Add($"{name}: no monster");
                    return;
                }

                var beginner = await CreatePlayerAsync(game, map, monster.Position, 1, 1).ConfigureAwait(false);
                var full = monster.Health;
                for (var i = 0; i < 1000 && monster.Health == full; i++)
                {
                    await monster.AttackByAsync(beginner, null, false).ConfigureAwait(false);
                }

                if (monster.Health == full)
                {
                    faults.Add($"{name}: 1000 hits of a beginner take no life");
                }

                // Some come back at once, so the death counts, not whether it's alive afterwards.
                var hasDied = false;
                monster.Died += (_, _) => hasDied = true;
                var strong = await CreatePlayerAsync(game, map, monster.Position, 1_000_000, 100_000_000).ConfigureAwait(false);
                for (var i = 0; i < 200 && !hasDied; i++)
                {
                    await monster.AttackByAsync(strong, null, false).ConfigureAwait(false);
                }

                if (!hasDied)
                {
                    faults.Add($"{name}: alive with {monster.Health} of {full} life");
                }

                await map.RemoveAsync(monster).ConfigureAwait(false);
                await monster.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                faults.Add($"{name}: {ex.GetType().Name} {ex.Message}");
            }
        }
    }

    /// <summary>No monster appears on, or walks onto, a safe zone tile, where every hit on it is ignored.</summary>
    /// <param name="world">The world.</param>
    /// <returns>The task.</returns>
    [TestCase(World.Main)]
    [TestCase(World.Classic)]
    public async Task NoMonsterGetsOntoASafeZoneAsync(World world)
    {
        await using var game = await CreateGameAsync(world).ConfigureAwait(false);
        var faults = new List<string>();
        var walks = 0;
        var close = 0;
        foreach (var definition in game.Configuration.Maps)
        {
            var map = game.Maps.CreateGameMap(definition);
            var safe = map.Terrain.SafezoneMap;
            foreach (var spawn in game.Spawns[definition].Where(s => s.MonsterDefinition is { IsActive: true, ObjectKind: NpcObjectKind.Monster }))
            {
                // Only spawns with a safe zone within their reach.
                var reach = spawn.MonsterDefinition!.MoveRange + spawn.MonsterDefinition.ViewRange + 3;
                var towns = Tiles(Math.Min(spawn.X1, spawn.X2) - reach, Math.Min(spawn.Y1, spawn.Y2) - reach, Math.Max(spawn.X1, spawn.X2) + reach, Math.Max(spawn.Y1, spawn.Y2) + reach)
                    .Where(p => safe[p.X, p.Y]).ToList();
                if (towns.Count == 0 || await game.Maps.InitializeSpawnAsync(0, map, spawn).ConfigureAwait(false) is not Monster monster)
                {
                    continue;
                }

                close++;
                for (var i = 0; i < 30; i++)
                {
                    monster.Initialize();
                    monster.OnSpawn();
                    if (monster.IsAtSafezone())
                    {
                        faults.Add($"map {definition.Number} {Name(monster.Definition)}: appears at {monster.Position}");
                        break;
                    }

                    // Towards somebody who stands on the safe zone or behind it, and around its home.
                    if (i % 2 == 0)
                    {
                        await monster.WalkToAsync(towns[Rand.NextInt(0, towns.Count)]).ConfigureAwait(false);
                    }
                    else
                    {
                        await monster.RandomMoveAsync().ConfigureAwait(false);
                    }

                    if (monster.IsWalking)
                    {
                        walks++;
                        var steps = new WalkingStep[16];
                        var count = await monster.GetStepsAsync(steps).ConfigureAwait(false);
                        if (safe[monster.WalkTarget.X, monster.WalkTarget.Y] || steps.Take(count).Any(step => safe[step.To.X, step.To.Y]))
                        {
                            faults.Add($"map {definition.Number} {Name(monster.Definition)}: walks onto the safe zone to {monster.WalkTarget}");
                            break;
                        }

                        await monster.StopWalkingAsync().ConfigureAwait(false);
                    }
                }

                await map.RemoveAsync(monster).ConfigureAwait(false);
                await monster.DisposeAsync().ConfigureAwait(false);
            }
        }

        TestContext.Out.WriteLine($"{world}/{HnmoSeasonInstance.Current}: {close} spawns near a safe zone, {walks} walks");
        Assert.That(walks, Is.GreaterThan(0));
        Assert.That(faults, Is.Empty, string.Join('\n', faults.Distinct()));
    }

    /// <summary>
    /// A player who shoots from seven tiles away kills each monster of the field maps: the fight needs 30 hits, one per second,
    /// so a monster which heals itself in between never dies. The time runs twenty times faster.
    /// </summary>
    /// <param name="world">The world.</param>
    /// <returns>The task.</returns>
    [TestCase(World.Main)]
    [TestCase(World.Classic)]
    public async Task AFightFromAfarEndsAsync(World world)
    {
        const int speed = 20;
        const int neededHits = 30;
        const int range = 7;
        await using var game = await CreateGameAsync(world).ConfigureAwait(false);
        var rules = MonsterAiPlugIn.For(game.Context.PlugInManager);
        Assert.That(rules is { ChaseAttacker: true, LeashToSpawnArea: true, HealToFullOnLeash: true }, Is.True, "The rules of a new server.");
        TestContext.Out.WriteLine($"chase {rules.ChaseAttacker}, leash {rules.LeashToSpawnArea} +{rules.LeashExtraRange}, heal {rules.HealToFullOnLeash}");
        var fights = new List<(string Name, Monster Monster, Player Player, GameMap Map)>();
        foreach (var definition in game.Configuration.Maps.Where(m => m.Discriminator == 0 && m.Number <= 10))
        {
            foreach (var spawn in game.Spawns[definition].Where(s => s.SpawnTrigger == SpawnTrigger.Automatic && s.MonsterDefinition is { IsActive: true, ObjectKind: NpcObjectKind.Monster, IntelligenceTypeName: null or "" }).DistinctBy(s => s.MonsterDefinition))
            {
                // A map of its own: nobody else is there.
                var map = game.Maps.CreateGameMap(definition);
                if (await game.Maps.InitializeSpawnAsync(0, map, spawn).ConfigureAwait(false) is not Monster monster)
                {
                    continue;
                }

                var spots = SpotsAround(monster);
                if (spots.Count == 0)
                {
                    continue;
                }

                var player = await CreatePlayerAsync(game, map, spots[Rand.NextInt(0, spots.Count)], 1, 1).ConfigureAwait(false);
                player.Attributes!.AddElement(new SimpleElement(1_000_000_000, AggregateType.AddRaw), Stats.DefenseBase);

                // The shooter stays alive: a dead one goes back to town and the fight has no end.
                player.Attributes.AddElement(new SimpleElement(1_000_000, AggregateType.AddRaw), Stats.MaximumHealth);
                player.Attributes[Stats.CurrentHealth] = player.Attributes[Stats.MaximumHealth];
                fights.Add(($"map {definition.Number} {Name(monster.Definition)} (move range {monster.Definition.MoveRange}, attack range {monster.Definition.AttackRange})", monster, player, map));
            }
        }

        foreach (var monster in fights.Select(f => f.Monster.Definition).Distinct())
        {
            monster.MoveDelay /= speed;
            monster.AttackDelay /= speed;
        }

        var results = await Task.WhenAll(fights.Select(fight => Task.Run(() => ShootAsync(fight.Name, fight.Monster, fight.Player)))).ConfigureAwait(false);
        var faults = results.OfType<string>().ToList();
        TestContext.Out.WriteLine($"{world}/{HnmoSeasonInstance.Current}: {fights.Count} fights, {faults.Count} without an end");
        Assert.That(faults, Is.Empty, string.Join('\n', faults));

        static List<Point> SpotsAround(Monster monster)
        {
            var center = monster.Position;
            var terrain = monster.CurrentMap.Terrain;
            return Tiles(center.X - range, center.Y - range, center.X + range, center.Y + range)
                .Where(p => (int)p.EuclideanDistanceTo(center) == range && terrain.AIgrid[p.X, p.Y] == 1 && terrain.HasLineOfSight(p, center)).ToList();
        }

        static async Task<string?> ShootAsync(string name, Monster monster, Player player)
        {
            await monster.CurrentMap.AddAsync(player).ConfigureAwait(false);
            await monster.AddObserverAsync(player).ConfigureAwait(false);
            var hit = (uint)Math.Max(1, (monster.Health + neededHits - 1) / neededHits);
            var heals = 0;
            var last = monster.Health;
            for (var second = 0; second < 180; second++)
            {
                if (monster.Health > last)
                {
                    heals++;
                }

                if (monster.Position.EuclideanDistanceTo(player.Position) < range + 1)
                {
                    monster.Health = (int)Math.Max(1, monster.Health - hit + 1);
                    await monster.ReflectDamageAsync(player, 1).ConfigureAwait(false);
                    if (!monster.IsAlive)
                    {
                        return null;
                    }
                }
                else if (SpotsAround(monster) is { Count: > 0 } spots)
                {
                    // The monster walked away, or it can't get to the player: the player goes after it.
                    await player.MoveAsync(spots[Rand.NextInt(0, spots.Count)]).ConfigureAwait(false);
                }

                last = monster.Health;
                await Task.Delay(1000 / speed).ConfigureAwait(false);
            }

            return $"{name}: alive after 180 s, healed {heals} times";
        }
    }

    private static string Name(MonsterDefinition monster) => $"{monster.Number} {monster.Designation}";

    private static float Value(MonsterDefinition monster, AttributeDefinition attribute) => monster.Attributes.FirstOrDefault(a => a.AttributeDefinition == attribute)?.Value ?? 0;

    private static IEnumerable<Point> Tiles(int x1, int y1, int x2, int y2)
    {
        for (var x = Math.Max(0, x1); x <= Math.Min(MapSize - 1, x2); x++)
        {
            for (var y = Math.Max(0, y1); y <= Math.Min(MapSize - 1, y2); y++)
            {
                yield return new Point((byte)x, (byte)y);
            }
        }
    }

    private static async Task<Player> CreatePlayerAsync(Game game, GameMap map, Point position, float attackRate, float damage)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync(game.Context).ConfigureAwait(false);
        player.Attributes!.AddElement(new SimpleElement(attackRate, AggregateType.AddRaw), Stats.AttackRatePvm);
        player.Attributes.AddElement(new SimpleElement(damage, AggregateType.AddRaw), Stats.BaseDamageBonusPvm);
        player.IsAlive = true;
        player.CurrentMap = map;
        player.Position = position;
        return player;
    }

    private static async Task<Game> CreateGameAsync(World world)
    {
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase data = world == World.Classic
            ? new Persistence.Initialization.Version097d.DataInitialization(provider, new NullLoggerFactory())
            : new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await data.CreateInitialDataAsync(1, true).ConfigureAwait(false);
        var configuration = (await provider.CreateNewContext().GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        configuration.RecoveryInterval = int.MaxValue;
        var spawns = configuration.Maps.ToDictionary(map => map, map => map.MonsterSpawns.ToList());

        var maps = new MapInitializer(configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var context = new GameContext(configuration, provider, maps, new NullLoggerFactory(), new PlugInManager([.. configuration.PlugInConfigurations], new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        maps.PlugInManager = context.PlugInManager;
        maps.PathFinderPool = context.PathFinderPool;
        return new Game(context, maps, spawns);
    }

    private sealed record Game(GameContext Context, MapInitializer Maps, Dictionary<GameMapDefinition, List<MonsterSpawnArea>> Spawns) : IAsyncDisposable
    {
        public GameConfiguration Configuration => this.Context.Configuration;

        public ValueTask DisposeAsync() => this.Context.DisposeAsync();
    }
}

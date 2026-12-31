// <copyright file="PartyBotsFollowTheirLeaderTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Bots;

using System.Reflection;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// A player leads real bots through the real maps in real time: they come along, hunt again there, and stay at their target.
/// </summary>
[TestFixture]
[Explicit("Takes minutes, because the bots play in real time.")]
public class PartyBotsFollowTheirLeaderTest
{
    private static readonly FieldInfo Intelligence = typeof(OfflinePlayer).GetField("_intelligence", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly FieldInfo Combat = typeof(OfflinePlayerMuHelper).GetField("_combatHandler", BindingFlags.Instance | BindingFlags.NonPublic)!;

    /// <summary>The bots of three parties of different levels follow over five maps.</summary>
    [Test]
    public async Task TheyFollowAndHuntAsync()
    {
        var seconds = int.TryParse(Environment.GetEnvironmentVariable("HNMO_PARTY_SECONDS"), out var s) ? s : 70;
        var provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        var original = (await provider.CreateNewContext().GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var configuration = await GameConfigurationCopy.CreateAsync(original).ConfigureAwait(false);
        await using var world = BotTestWorld.Create(configuration, new InMemoryPersistenceContextProvider(), 1);
        using var visit = world.Scope.Enter();
        var manager = new BotManager();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var classes = new[] { "Dark Knight", "Dark Wizard", "Fairy Elf" };
        var parties = new List<(Player Leader, int Level, List<BotPlayer> Bots)>();
        var index = 0;
        foreach (var level in new[] { 90, 160, 300 })
        {
            var leader = new Leader(world);
            var character = PlayerTestHelper.CreateCharacter(world);
            character.Name = $"Leader{level}";
            await PlayerTestHelper.EnterWorldAsync(leader, character).ConfigureAwait(false);
            leader.Attributes![Stats.Level] = level;
            leader.Attributes.AddElement(new SimpleElement(100000, AggregateType.AddRaw), Stats.MaximumHealth);
            var bots = new List<BotPlayer>();
            foreach (var name in classes)
            {
                var characterClass = configuration.CharacterClasses.First(c => c.Name.ToString() == name);
                var (login, _) = await BotGenerator.CreateForTestAsync(world, characterClass, level, configuration.Maps.First(m => m.Number == 0), ++index, names, false, true, CancellationToken.None).ConfigureAwait(false);
                Assert.That(await manager.SpawnBotAsync(world, login).ConfigureAwait(false), Is.True, "test setup");
                bots.Add(manager.Bots.First(b => b.Account!.LoginName == login));
            }

            var party = world.PartyManager.CreateParty();
            await party.AddAsync(leader).ConfigureAwait(false);
            foreach (var bot in bots)
            {
                await party.AddAsync(bot).ConfigureAwait(false);
            }

            parties.Add((leader, level, bots));
        }

        var faults = new List<string>();
        await Task.WhenAll(parties.Select(p => Task.Run(async () =>
        {
            foreach (var mapNumber in new short[] { 0, 2, 1, 4, 7 })
            {
                await this.StayAsync(world, p.Leader, p.Level, p.Bots, mapNumber, TimeSpan.FromSeconds(seconds), faults).ConfigureAwait(false);
            }
        }))).ConfigureAwait(false);

        foreach (var problem in world.Problems.Problems.Take(12))
        {
            TestContext.Out.WriteLine($"PROBLEM {(problem.IsError ? "error" : "warning")} {problem.Source} x{problem.Count}: {problem.Text}");
        }

        await manager.StopAllAsync().ConfigureAwait(false);
        Assert.That(faults, Is.Empty, string.Join('\n', faults));
    }

    private static IAttackable? GetTarget(BotPlayer bot)
        => Intelligence.GetValue(bot) is { } intelligence ? ((CombatHandler)Combat.GetValue(intelligence)!).CurrentTarget : null;

    private static Point FindStart(GameMap map, ExitGate gate)
    {
        for (var x = Math.Min(gate.X1, gate.X2); x <= Math.Max(gate.X1, gate.X2); x++)
        {
            for (var y = Math.Min(gate.Y1, gate.Y2); y <= Math.Max(gate.Y1, gate.Y2); y++)
            {
                if (map.Terrain.WalkMap[x, y])
                {
                    return new Point(x, y);
                }
            }
        }

        throw new InvalidOperationException("Nobody can stand at the gate.");
    }

    private static List<Point> FindHuntingPlaces(GameMap map, Point start)
    {
        var distances = new Dictionary<Point, int> { [start] = 0 };
        var queue = new Queue<Point>([start]);
        while (queue.TryDequeue(out var point))
        {
            for (var x = -1; x <= 1; x++)
            {
                for (var y = -1; y <= 1; y++)
                {
                    var (nx, ny) = (point.X + x, point.Y + y);
                    if (nx is >= 0 and <= 255 && ny is >= 0 and <= 255 && map.Terrain.WalkMap[nx, ny] && distances.TryAdd(new Point((byte)nx, (byte)ny), distances[point] + 1))
                    {
                        queue.Enqueue(new Point((byte)nx, (byte)ny));
                    }
                }
            }
        }

        var monsters = map.GetAttackablesInRange(new Point(128, 128), 200).OfType<Monster>()
            .Where(m => m.Definition.ObjectKind == NpcObjectKind.Monster && !m.IsAtSafezone() && distances.ContainsKey(m.Position)).ToList();
        return monsters.Where(m => monsters.Count(o => o.GetDistanceTo(m) <= 6) >= 2).Select(m => m.Position)
            .Where(p => distances[p] >= 15).OrderBy(p => distances[p]).ToList();
    }

    private async Task StayAsync(BotTestWorld world, Player leader, int level, List<BotPlayer> bots, short mapNumber, TimeSpan duration, List<string> faults)
    {
        var map = (await world.GetMapAsync((ushort)mapNumber).ConfigureAwait(false))!;
        var gate = world.Configuration.WarpList.Where(w => w.Gate?.Map?.Number == mapNumber).OrderBy(w => w.LevelRequirement).First().Gate!;
        var places = FindHuntingPlaces(map, FindStart(map, gate));
        Assert.That(places, Is.Not.Empty, $"test setup, map {mapNumber}");
        var place = places[Math.Min(places.Count - 1, level / 40)];
        await leader.WarpToAsync(new ExitGate { Map = map.Definition, X1 = place.X, X2 = place.X, Y1 = place.Y, Y2 = place.Y }).ConfigureAwait(false);
        var name = $"level {level}, map {mapNumber} {map.Definition.Name}, leader at {place}";
        var start = DateTime.UtcNow;
        var traceLevel = int.TryParse(Environment.GetEnvironmentVariable("HNMO_PARTY_TRACE"), out var traced) ? traced : 0;
        var step = 0;
        var watches = bots.Select(b => new Watch(b, world.Kills.GetKills(b.Name))).ToList();
        while (DateTime.UtcNow - start < duration)
        {
            leader.Attributes![Stats.CurrentHealth] = leader.Attributes[Stats.MaximumHealth];
            if (map.GetAttackablesInRange(leader.Position, 5).OfType<Monster>().Where(m => m.IsAlive && !m.IsAtSafezone()).MinBy(m => m.GetDistanceTo(leader)) is { } victim)
            {
                await victim.AttackByAsync(leader, null, false).ConfigureAwait(false);
            }

            foreach (var watch in watches)
            {
                watch.Look(leader, map, DateTime.UtcNow - start);
            }

            if (traceLevel == level && (int)((DateTime.UtcNow - start).TotalSeconds / 4) != step)
            {
                step++;
                TestContext.Out.WriteLine($"TRACE {step * 4} s {name}, {map.GetAttackablesInRange(leader.Position, 7).OfType<Monster>().Count(m => m.IsAlive)} monsters there: " + string.Join(" | ", bots.Select(b => $"{b.SelectedCharacter!.CharacterClass!.Name} {b.CurrentMap?.Definition.Name} {b.Position} {b.GetDistanceTo(leader):0} away, {(b.IsAlive ? "alive" : "dead")} {b.Attributes![Stats.CurrentHealth] / b.Attributes[Stats.MaximumHealth]:P0} {(b.IsWalking ? "walks" : "stands")}{(b.IsOnShoppingTrip ? " shops" : string.Empty)}{(b.Caution.IsRetreating ? " retreats" : string.Empty)}{(b.IsAtSafezone() ? " safe" : string.Empty)}, zen {b.Money}, target {(GetTarget(b) as Monster)?.Definition.Designation.ToString() ?? "-"} {(GetTarget(b) is { } t ? b.GetDistanceTo(t) : 0):0}, attack {Math.Min(999, (DateTime.UtcNow - b.LastAttackUtc).TotalSeconds):0} s ago")));
            }

            await Task.Delay(100).ConfigureAwait(false);
        }

        foreach (var watch in watches)
        {
            var kills = world.Kills.GetKills(watch.Bot.Name) - watch.FirstKills;
            var line = $"{name}: {watch.Bot.SelectedCharacter!.CharacterClass!.Name}: same map after {watch.OnMap?.TotalSeconds:0} s, near after {watch.Near?.TotalSeconds:0} s, first target {watch.FirstTarget?.TotalSeconds:0} s, {watch.Targets} targets, {watch.Left} left while hurt and near [{string.Join(", ", watch.Reasons.Take(4))}], {kills} kills, {watch.Deaths} deaths, in party {watch.Bot.Party is not null}, now at {watch.Bot.CurrentMap?.Definition.Name} {watch.Bot.Position}, attack {(DateTime.UtcNow - watch.Bot.LastAttackUtc).TotalSeconds:0} s ago";
            TestContext.Out.WriteLine("BOT " + line);
            if (watch.OnMap is null || watch.Near is null || (watch.FirstTarget is null && kills == 0))
            {
                lock (faults)
                {
                    faults.Add(line);
                }
            }

            watch.End();
        }
    }

    private sealed class Watch
    {
        private readonly EventHandler<DeathInformation> _died;
        private IAttackable? _target;

        public Watch(BotPlayer bot, int kills)
        {
            (this.Bot, this.FirstKills) = (bot, kills);
            this._died = (_, _) => this.Deaths++;
            bot.Died += this._died;
        }

        public BotPlayer Bot { get; }

        public int FirstKills { get; }

        public int Deaths { get; private set; }

        public int Targets { get; private set; }

        public int Left { get; private set; }

        public List<string> Reasons { get; } = [];

        public TimeSpan? OnMap { get; private set; }

        public TimeSpan? Near { get; private set; }

        public TimeSpan? FirstTarget { get; private set; }

        public void End() => this.Bot.Died -= this._died;

        public void Look(Player leader, GameMap map, TimeSpan elapsed)
        {
            if (!ReferenceEquals(this.Bot.CurrentMap, map))
            {
                return;
            }

            this.OnMap ??= elapsed;
            if (this.Bot.GetDistanceTo(leader) <= 10)
            {
                this.Near ??= elapsed;
            }

            var target = GetTarget(this.Bot);
            if (ReferenceEquals(target, this._target))
            {
                return;
            }

            if (this._target is Monster { IsAlive: true } old && old.Attributes is { } attributes && this.Bot.IsAlive
                && attributes[Stats.CurrentHealth] < attributes[Stats.MaximumHealth] * 0.7
                && this.Bot.GetDistanceTo(old) <= 7)
            {
                this.Left++;
                this.Reasons.Add($"{old.Definition.Designation} {attributes[Stats.CurrentHealth] / attributes[Stats.MaximumHealth]:P0} at {this.Bot.GetDistanceTo(old):0.0}, now {(target as Monster)?.Definition.Designation.ToString() ?? "nothing"} at {(target is null ? 0 : this.Bot.GetDistanceTo(target)):0.0}");
            }

            this._target = target;
            if (target is not null)
            {
                this.Targets++;
                this.FirstTarget ??= elapsed;
            }
        }
    }

    private sealed class Leader(IGameContext gameContext) : Player(gameContext)
    {
        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() => new Views(this);

        private sealed class Views(Player player) : ICustomPlugInContainer<IViewPlugIn>, IMapChangePlugIn
        {
            public T? GetPlugIn<T>()
                where T : class, IViewPlugIn
                => this as T;

            public ValueTask MapChangeAsync()
            {
                _ = Task.Run(async () => await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false));
                return ValueTask.CompletedTask;
            }

            public ValueTask MapChangeFailedAsync() => ValueTask.CompletedTask;
        }
    }
}

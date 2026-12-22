// <copyright file="MonsterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.NPC;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Tests.Map;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests of how monsters, guards and traps behave.</summary>
[TestFixture]
internal class MonsterTests
{
    private const int HeaderLength = 3;

    private static readonly HitResult SmallHit = new(new HitInfo(1, 0, DamageAttributes.Undefined));

    private readonly List<IDisposable> _disposables = [];

    private ManualClock _clock = null!;

    private TestLogger _logger = null!;

    private byte[] _terrain = null!;

    [SetUp]
    public void SetUp()
    {
        this._clock = new();
        this._logger = new();
        this._terrain = new byte[HeaderLength + (256 * 256)];
    }

    [TearDown]
    public void TearDown()
    {
        this._disposables.ForEach(x => x.Dispose());
        this._disposables.Clear();
        Assert.That(this._logger.Errors, Is.Empty);
    }

    /// <summary>A monster walks to somebody in its view and attacks next to them, each at its own pace.</summary>
    [Test]
    public async Task HuntsAsync()
    {
        var map = this.CreateMap();
        var player = await AddAsync(map, new TestTarget(14, 10)).ConfigureAwait(false);
        var monster = await this.SpawnAsync(map).ConfigureAwait(false);
        await this.PassAsync(399).ConfigureAwait(false);
        Assert.That(monster.Position, Is.EqualTo(new Point(10, 10)));
        await this.PassAsync(1).ConfigureAwait(false);
        Assert.That(monster.Position, Is.EqualTo(new Point(11, 10)));
        await this.PassAsync(400).ConfigureAwait(false);
        await this.PassAsync(400).ConfigureAwait(false);
        Assert.That((monster.Position, player.Hits.Count), Is.EqualTo((new Point(13, 10), 0)));
        await this.PassAsync(400).ConfigureAwait(false);
        Assert.That((monster.Position, player.Hits.Count), Is.EqualTo((new Point(13, 10), 1)));
        await this.PassAsync(1599).ConfigureAwait(false);
        Assert.That(player.Hits, Has.Count.EqualTo(1));
        await this.PassAsync(1).ConfigureAwait(false);
        Assert.That(player.Hits, Has.Count.EqualTo(2));
        Assert.That(player.Hits.All(x => x.Attacker == monster && x.Hit.Hit.HealthDamage is >= 10 and <= 20), Is.True);
        var direction = new Point(13, 10).GetDirectionTo(new Point(14, 10));
        Assert.That(player.Log, Is.EqualTo(new[] { "Walk 11/10", "Walk 12/10", "Walk 13/10", $"attack me {direction}", $"attack me {direction}" }));
        Assert.That(monster.Rotation, Is.EqualTo(direction));
    }

    /// <summary>A target next to it on the diagonal counts as distance 1.</summary>
    [Test]
    public async Task AttacksDiagonallyAsync()
    {
        var map = this.CreateMap();
        var player = await AddAsync(map, new TestTarget(11, 11)).ConfigureAwait(false);
        await this.SpawnAsync(map).ConfigureAwait(false);
        await this.PassAsync(400).ConfigureAwait(false);
        Assert.That(player.Hits, Has.Count.EqualTo(1));
    }

    /// <summary>Who can't be attacked is left alone.</summary>
    [TestCase("dead")]
    [TestCase("invisible")]
    [TestCase("teleporting")]
    [TestCase("safezone")]
    [TestCase("far")]
    [TestCase("monster")]
    public async Task LeavesAloneAsync(string reason)
    {
        var map = this.CreateMap();
        var player = await AddAsync(map, new TestTarget(reason == "far" ? (byte)16 : (byte)11, 10, reason == "monster" ? CombatantKind.Monster : CombatantKind.Player)
        {
            IsAlive = reason != "dead",
            IsInvisible = reason == "invisible",
            IsTeleporting = reason == "teleporting",
            IsInSafezone = reason == "safezone",
        }).ConfigureAwait(false);
        var monster = await this.SpawnAsync(map).ConfigureAwait(false);
        await this.PassAsync(400).ConfigureAwait(false);
        Assert.That((monster.Position, player.Hits.Count), Is.EqualTo((new Point(10, 10), 0)));
    }

    /// <summary>The nearest one is attacked, and it stays with that one.</summary>
    [Test]
    public async Task StaysWithItsTargetAsync()
    {
        var map = this.CreateMap();
        var far = await AddAsync(map, new TestTarget(12, 10)).ConfigureAwait(false);
        var near = await AddAsync(map, new TestTarget(10, 11)).ConfigureAwait(false);
        await this.SpawnAsync(map, x => x.AttackRange = 4).ConfigureAwait(false);
        await this.PassAsync(400).ConfigureAwait(false);
        await map.MoveAsync(near, new Point(13, 11), MoveType.Instant).ConfigureAwait(false);
        await this.PassAsync(1600).ConfigureAwait(false);
        Assert.That((near.Hits.Count, far.Hits.Count), Is.EqualTo((2, 0)));
        near.IsAlive = false;
        await this.PassAsync(1600).ConfigureAwait(false);
        Assert.That((near.Hits.Count, far.Hits.Count), Is.EqualTo((2, 1)));
    }

    /// <summary>Between two at the same distance chance decides, with one number.</summary>
    [TestCase(0)]
    [TestCase(1)]
    public async Task EqualDistanceAsync(int choice)
    {
        var map = this.CreateMap();
        TestTarget[] players =
        [
            await AddAsync(map, new TestTarget(11, 10)).ConfigureAwait(false),
            await AddAsync(map, new TestTarget(9, 10)).ConfigureAwait(false),
        ];
        await this.SpawnAsync(map, random: new ScriptedRandomSource(choice, 0.0, 10, 0.0, 10)).ConfigureAwait(false);
        await this.PassAsync(400).ConfigureAwait(false);
        Assert.That(players.Select(x => x.Hits.Count), Is.EqualTo(new[] { 1 - choice, choice }));
    }

    /// <summary>It follows two tiles further than it sees, and then gives up.</summary>
    [TestCase(17, 11)]
    [TestCase(18, 10)]
    public async Task GivesUpAsync(byte x, byte expected)
    {
        var map = this.CreateMap();
        var player = await AddAsync(map, new TestTarget(11, 10)).ConfigureAwait(false);
        var monster = await this.SpawnAsync(map).ConfigureAwait(false);
        await this.PassAsync(400).ConfigureAwait(false);
        await map.MoveAsync(player, new Point(x, 10), MoveType.Instant).ConfigureAwait(false);
        await this.PassAsync(1600).ConfigureAwait(false);
        Assert.That(monster.Position.X, Is.EqualTo(expected));
    }

    /// <summary>Who hits it from far away becomes its target, if it has none.</summary>
    [Test]
    public async Task DefendsItselfAsync()
    {
        var map = this.CreateMap();
        var player = await AddAsync(map, new TestTarget(17, 10)).ConfigureAwait(false);
        var monster = await this.SpawnAsync(map).ConfigureAwait(false);
        await monster.TakeHitAsync(SmallHit, player).ConfigureAwait(false);
        await this.PassAsync(400).ConfigureAwait(false);
        Assert.That(monster.Position.X, Is.EqualTo(11));
    }

    /// <summary>It also defends itself against somebody whom it wouldn't attack on its own, such as a summoned monster.</summary>
    [Test]
    public async Task DefendsItselfAgainstSummonedMonsterAsync()
    {
        var map = this.CreateMap();
        var summoned = await AddAsync(map, new TestTarget(11, 10, CombatantKind.SummonedMonster)).ConfigureAwait(false);
        var monster = await this.SpawnAsync(map).ConfigureAwait(false);
        await this.PassAsync(400).ConfigureAwait(false);
        Assert.That(summoned.Hits, Is.Empty);
        await monster.TakeHitAsync(SmallHit, summoned).ConfigureAwait(false);
        await this.PassAsync(400).ConfigureAwait(false);
        Assert.That(summoned.Hits, Has.Count.EqualTo(1));
    }

    /// <summary>The way leads around a wall.</summary>
    [Test]
    public async Task WalksAroundAWallAsync()
    {
        for (var y = 0; y <= 11; y++)
        {
            this.SetTile(11, y, 4);
        }

        var map = this.CreateMap();
        var player = await AddAsync(map, new TestTarget(13, 10)).ConfigureAwait(false);
        var monster = await this.SpawnAsync(map).ConfigureAwait(false);
        for (var i = 0; i < 8 && player.Hits.IsEmpty; i++)
        {
            await this.PassAsync(1000).ConfigureAwait(false);
            Assert.That(map.Terrain.WalkMap[monster.Position.X, monster.Position.Y], Is.True);
        }

        Assert.That(player.Hits, Is.Not.Empty);
    }

    /// <summary>Without a target it sometimes takes a step, but only within its range around the place where it appeared.</summary>
    [Test]
    public async Task WandersAsync()
    {
        this.SetTile(11, 10, 4);
        this.SetTile(9, 10, 1);
        var map = this.CreateMap();
        var monster = await this.SpawnAsync(map, x => x.MoveRange = 2, new RecordingRandomSource(3)).ConfigureAwait(false);
        var places = new HashSet<Point>();
        for (var i = 0; i < 400; i++)
        {
            await this.PassAsync(600, 1).ConfigureAwait(false);
            places.Add(monster.Position);
        }

        Assert.That(places, Has.Count.GreaterThan(10));
        Assert.That(places.All(p => Math.Abs(p.X - 10) <= 2 && Math.Abs(p.Y - 10) <= 2 && p != new Point(11, 10) && p != new Point(9, 10)), Is.True);
    }

    /// <summary>The first number decides whether it goes, the next two where.</summary>
    [Test]
    public async Task WanderDrawsAsync()
    {
        var map = this.CreateMap();
        var monster = await this.SpawnAsync(map, x => x.MoveRange = 2, new ScriptedRandomSource(1, 0, 1, -1)).ConfigureAwait(false);
        await this.PassAsync(400).ConfigureAwait(false);
        Assert.That(monster.Position, Is.EqualTo(new Point(10, 10)));
        await this.PassAsync(400).ConfigureAwait(false);
        Assert.That(monster.Position, Is.EqualTo(new Point(11, 9)));
    }

    /// <summary>Frozen it stays, stunned or asleep it does nothing at all.</summary>
    [Test]
    public async Task CrowdControlAsync()
    {
        var map = this.CreateMap();
        var near = await AddAsync(map, new TestTarget(11, 10)).ConfigureAwait(false);
        var monster = await this.SpawnAsync(map).ConfigureAwait(false);
        foreach (var (attribute, hits) in new[] { (Stats.IsStunned, 0), (Stats.IsAsleep, 0), (Stats.IsFrozen, 1) })
        {
            var element = new SimpleElement(1, AggregateType.AddRaw);
            monster.Attributes.AddElement(element, attribute);
            await this.PassAsync(400).ConfigureAwait(false);
            Assert.That(near.Hits, Has.Count.EqualTo(hits), attribute.Designation);
            if (hits == 0)
            {
                monster.Attributes.RemoveElement(element, attribute);
            }
        }

        await map.MoveAsync(near, new Point(14, 10), MoveType.Instant).ConfigureAwait(false);
        await this.PassAsync(1600).ConfigureAwait(false);
        Assert.That(monster.Position, Is.EqualTo(new Point(10, 10)));
    }

    /// <summary>Ice makes its steps slower.</summary>
    [Test]
    public async Task SlowStepsAsync()
    {
        var map = this.CreateMap();
        await AddAsync(map, new TestTarget(15, 10)).ConfigureAwait(false);
        var monster = await this.SpawnAsync(map).ConfigureAwait(false);
        monster.Attributes.AddElement(new SimpleElement(0.5f, AggregateType.AddRaw), Stats.MovementSpeedFactor);
        await this.PassAsync(400).ConfigureAwait(false);
        await this.PassAsync(799).ConfigureAwait(false);
        Assert.That(monster.Position, Is.EqualTo(new Point(11, 10)));
        await this.PassAsync(1).ConfigureAwait(false);
        Assert.That(monster.Position, Is.EqualTo(new Point(12, 10)));
    }

    /// <summary>A dead monster does nothing. After its return it has forgotten its target.</summary>
    [Test]
    public async Task DeathAsync()
    {
        var map = this.CreateMap();
        var player = await AddAsync(map, new TestTarget(11, 10)).ConfigureAwait(false);
        var monster = await this.SpawnAsync(map).ConfigureAwait(false);
        await monster.TakeHitAsync(new(new HitInfo(1000, 0, DamageAttributes.Undefined)), player).ConfigureAwait(false);
        await this.PassAsync(1600).ConfigureAwait(false);
        await map.MoveAsync(player, new Point(17, 10), MoveType.Instant).ConfigureAwait(false);
        await this.PassAsync(3400).ConfigureAwait(false);
        Assert.That((monster.IsAlive, player.Hits.Count), Is.EqualTo((true, 0)));
        await this.PassAsync(1000).ConfigureAwait(false);
        Assert.That(monster.Position, Is.EqualTo(new Point(10, 10)));
    }

    /// <summary>Whatever is disposed or has left the map stops for good, and nothing waits anymore.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task EndsAsync(bool isDisposed)
    {
        var map = this.CreateMap();
        var monster = await this.SpawnAsync(map).ConfigureAwait(false);
        await map.RemoveAsync(monster).ConfigureAwait(false);
        if (isDisposed)
        {
            monster.Dispose();
        }
        else
        {
            await this.PassAsync(400).ConfigureAwait(false);
        }

        Assert.That(() => this._clock.RunningDelays, Is.Zero.After(3000, 5));
    }

    /// <summary>An error of its behaviour is logged, and it goes on.</summary>
    [Test]
    public async Task ErrorAsync()
    {
        var map = this.CreateMap();
        var intelligence = new FailingIntelligence();
        var monster = this.Create(map, _ => intelligence);
        await monster.SpawnAsync().ConfigureAwait(false);
        await this.PassAsync(1000).ConfigureAwait(false);
        await this.PassAsync(1000).ConfigureAwait(false);
        await this.PassAsync(1000).ConfigureAwait(false);
        Assert.That(intelligence.Calls, Is.GreaterThan(1));
        Assert.That(this._logger.Errors, Has.Some.InstanceOf<NotSupportedException>());
        this._logger.Errors.Clear();
    }

    /// <summary>An error of a plug-in at its arrival doesn't paralyze it.</summary>
    [Test]
    public async Task ErrorAtItsArrivalAsync()
    {
        var map = this.CreateMap();
        var player = await AddAsync(map, new TestTarget(11, 10)).ConfigureAwait(false);
        map.ObjectAdded += _ => throw new NotSupportedException();
        var monster = this.Create(map);
        Assert.That(async () => await monster.SpawnAsync().ConfigureAwait(false), Throws.InstanceOf<NotSupportedException>());
        await this.PassAsync(400).ConfigureAwait(false);
        Assert.That(player.Hits, Has.Count.EqualTo(1));
        Assert.That(this._logger.Errors, Has.One.InstanceOf<NotSupportedException>());
        this._logger.Errors.Clear();
    }

    /// <summary>A client which hangs doesn't stop the monsters around it.</summary>
    [Test]
    public async Task HangingClientAsync()
    {
        var map = this.CreateMap();
        var player = await AddAsync(map, new TestTarget(11, 10)).ConfigureAwait(false);
        var hanging = await AddAsync(map, new TestTarget(9, 9) { IsInvisible = true }).ConfigureAwait(false);
        var end = new TaskCompletionSource();
        _ = hanging.InvokeViewPlugInAsync<IObjectMovedPlugIn>(async _ => await end.Task.ConfigureAwait(false)).AsTask();
        await this.SpawnAsync(map).ConfigureAwait(false);
        await this.PassAsync(400).ConfigureAwait(false);
        await this.PassAsync(1600).ConfigureAwait(false);
        Assert.That(player.Hits, Has.Count.EqualTo(2));
        end.SetResult();
    }

    /// <summary>A pushed monster ends its walk and is shown at its new place.</summary>
    [Test]
    public async Task IsPushedAsync()
    {
        var map = this.CreateMap();
        var player = await AddAsync(map, new TestTarget(20, 10)).ConfigureAwait(false);
        var monster = await this.SpawnAsync(map).ConfigureAwait(false);
        await monster.WalkToAsync(new Point(12, 10), new[] { Step(10, 11), Step(11, 12) }).ConfigureAwait(false);
        Assert.That((monster.IsWalking, monster.WalkTarget, monster.Position), Is.EqualTo((true, new Point(12, 10), new Point(11, 10))));
        await monster.MoveAsync(new Point(11, 14)).ConfigureAwait(false);
        await this.PassAsync(400).ConfigureAwait(false);
        Assert.That((monster.IsWalking, monster.Position), Is.EqualTo((false, new Point(11, 14))));
        Assert.That(player.Log, Is.EqualTo(new[] { "Walk 11/10", "Instant 11/14" }));

    }

    /// <summary>A step which begins somewhere else, because something moved it meanwhile, isn't taken.</summary>
    [Test]
    public async Task StepFromElsewhereAsync()
    {
        var monster = await this.SpawnAsync(this.CreateMap()).ConfigureAwait(false);
        await monster.WalkToAsync(new Point(13, 10), new[] { Step(12, 13) }).ConfigureAwait(false);
        Assert.That(monster.Position, Is.EqualTo(new Point(10, 10)));
    }

    /// <summary>A frozen monster doesn't begin a walk, whoever wants it.</summary>
    [Test]
    public async Task FrozenWalkAsync()
    {
        var monster = await this.SpawnAsync(this.CreateMap()).ConfigureAwait(false);
        monster.Attributes.AddElement(new SimpleElement(1, AggregateType.AddRaw), Stats.IsFrozen);
        await monster.WalkToAsync(new Point(11, 10), new[] { Step(10, 11) }).ConfigureAwait(false);
        Assert.That((monster.Position, monster.IsWalking), Is.EqualTo((new Point(10, 10), false)));
    }

    /// <summary>One which was led away comes nearer to its place step by step.</summary>
    [Test]
    public async Task WandersBackAsync()
    {
        var map = this.CreateMap();
        var monster = await this.SpawnAsync(map, x => x.MoveRange = 2, new RecordingRandomSource(3)).ConfigureAwait(false);
        await monster.MoveAsync(new Point(20, 10)).ConfigureAwait(false);
        for (var i = 0; i < 400 && monster.Position.X > 12; i++)
        {
            await this.PassAsync(600, 1).ConfigureAwait(false);
        }

        Assert.That(monster.Position.X, Is.LessThanOrEqualTo(12));
    }

    /// <summary>It forgets a target which went to another map, even at a near position.</summary>
    [Test]
    public async Task TargetLeavesTheMapAsync()
    {
        var map = this.CreateMap();
        var player = await AddAsync(map, new TestTarget(11, 10)).ConfigureAwait(false);
        await this.SpawnAsync(map).ConfigureAwait(false);
        await this.PassAsync(400).ConfigureAwait(false);
        await map.RemoveAsync(player).ConfigureAwait(false);
        await AddAsync(this.CreateMap(), player).ConfigureAwait(false);
        await this.PassAsync(1600).ConfigureAwait(false);
        Assert.That(player.Hits, Has.Count.EqualTo(1));
    }

    /// <summary>Guards don't attack each other.</summary>
    [Test]
    public async Task GuardsKeepThePeaceAsync()
    {
        var map = this.CreateMap();
        var guards = Enumerable.Range(0, 2).Select(_ => this.Create(map, x => new GuardIntelligence(x), x => x.ObjectKind = NpcObjectKind.Guard)).ToList();
        foreach (var guard in guards)
        {
            await guard.SpawnAsync().ConfigureAwait(false);
        }

        await this.PassAsync(400).ConfigureAwait(false);
        Assert.That(guards.Select(x => x.CurrentHealth), Is.All.EqualTo(100));
    }

    /// <summary>The time which an act takes belongs to its interval. An interval has at least 100 ms.</summary>
    [TestCase(1000, 300, 700)]
    [TestCase(1000, 5000, 100)]
    [TestCase(0, 0, 100)]
    public async Task IntervalAsync(int interval, int duration, int expected)
    {
        var map = this.CreateMap();
        var monster = this.Create(map, _ => new SlowIntelligence(() => this._clock.Advance(duration), TimeSpan.FromMilliseconds(interval)));
        await monster.SpawnAsync().ConfigureAwait(false);
        await this.PassAsync(400).ConfigureAwait(false);
        Assert.That(this._clock.Delays, Is.EqualTo(new[] { 400.0, expected }));
    }

    /// <summary>A guard attacks outlaws and monsters, but nobody else.</summary>
    [Test]
    public async Task GuardAsync()
    {
        var map = this.CreateMap();
        var honest = await AddAsync(map, new TestTarget(11, 10)).ConfigureAwait(false);
        var outlaw = await AddAsync(map, new TestTarget(10, 12) { IsOutlaw = true }).ConfigureAwait(false);
        var monster = await AddAsync(map, new TestTarget(10, 13, CombatantKind.Monster)).ConfigureAwait(false);
        var summoned = await AddAsync(map, new TestTarget(9, 10, CombatantKind.SummonedMonster)).ConfigureAwait(false);
        var guard = this.Create(map, x => new GuardIntelligence(x), x =>
        {
            x.AttackRange = 4;
            x.ObjectKind = NpcObjectKind.Guard;
        });
        await guard.SpawnAsync().ConfigureAwait(false);
        await this.PassAsync(400).ConfigureAwait(false);
        Assert.That(outlaw.Hits, Has.Count.EqualTo(1));
        outlaw.IsOutlaw = false;
        await this.PassAsync(1600).ConfigureAwait(false);
        Assert.That((honest.Hits.Count, outlaw.Hits.Count, monster.Hits.Count, summoned.Hits.Count), Is.EqualTo((0, 1, 1, 0)));
    }

    /// <summary>A trap hits all players in its range who aren't in a safezone, again and again.</summary>
    [Test]
    public async Task TrapAsync()
    {
        var map = this.CreateMap();
        TestTarget[] targets =
        [
            await AddAsync(map, new TestTarget(10, 10)).ConfigureAwait(false),
            await AddAsync(map, new TestTarget(12, 12)).ConfigureAwait(false),
            await AddAsync(map, new TestTarget(9, 10) { IsInSafezone = true }).ConfigureAwait(false),
            await AddAsync(map, new TestTarget(13, 10)).ConfigureAwait(false),
            await AddAsync(map, new TestTarget(9, 9, CombatantKind.Monster)).ConfigureAwait(false),
            await AddAsync(map, new TestTarget(10, 11) { IsAlive = false }).ConfigureAwait(false),
            await AddAsync(map, new TestTarget(11, 10) { IsTeleporting = true }).ConfigureAwait(false),
        ];
        var trap = new Trap(CreateArea(), CreateDefinition(x => x.AttackRange = 2), map, RealmKind.SeasonSix, clock: this._clock, randomizer: new RecordingRandomSource(1));
        this._disposables.Add(trap);
        await trap.SpawnAsync().ConfigureAwait(false);
        await this.PassAsync(1599).ConfigureAwait(false);
        Assert.That(targets[0].Hits, Is.Empty);
        await this.PassAsync(1).ConfigureAwait(false);
        await this.PassAsync(1600).ConfigureAwait(false);
        Assert.That(targets.Select(x => x.Hits.Count), Is.EqualTo(new[] { 2, 2, 0, 0, 0, 0, 0 }));
        Assert.That((trap.Position, targets[0].Hits.First().Attacker.Kind), Is.EqualTo((new Point(10, 10), CombatantKind.Trap)));
    }

    private static WalkingStep Step(byte from, byte to) => new(new Point(from, 10), new Point(to, 10), new Point(from, 10).GetDirectionTo(new Point(to, 10)));

    private static async Task<TestTarget> AddAsync(GameMap map, TestTarget target)
    {
        target.CurrentMap = map;
        await map.AddAsync(target).ConfigureAwait(false);
        return target;
    }

    private static Model.MonsterSpawnArea CreateArea() => new() { X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 };

    private static MonsterDefinition CreateDefinition(Action<MonsterDefinition>? change = null)
    {
        var result = MonsterAttributeTests.CreateDefinition(
            (Stats.MaximumHealth, 100),
            (Stats.MinimumPhysBaseDmg, 10),
            (Stats.MaximumPhysBaseDmg, 20),
            (Stats.AttackRatePvm, 1000));
        result.ViewRange = 5;
        result.AttackRange = 1;
        result.MoveDelay = TimeSpan.FromMilliseconds(400);
        result.AttackDelay = TimeSpan.FromMilliseconds(1600);
        result.RespawnDelay = TimeSpan.FromSeconds(5);
        change?.Invoke(result);
        return result;
    }

    private void SetTile(int x, int y, byte value) => this._terrain[HeaderLength + (y * 256) + x] = value;

    private GameMap CreateMap() => new(new Model.GameMapDefinition { Id = Guid.NewGuid(), TerrainData = this._terrain }, logger: this._logger);

    private Monster Create(GameMap map, Func<Monster, INpcIntelligence>? intelligence = null, Action<MonsterDefinition>? change = null, IRandomizer? random = null)
    {
        var result = new Monster(CreateArea(), CreateDefinition(change), map, RealmKind.SeasonSix, intelligence, this._clock, random ?? new RecordingRandomSource(1));
        this._disposables.Add(result);
        return result;
    }

    private async Task<Monster> SpawnAsync(GameMap map, Action<MonsterDefinition>? change = null, IRandomizer? random = null)
    {
        var result = this.Create(map, null, change, random);
        await result.SpawnAsync().ConfigureAwait(false);
        return result;
    }

    /// <summary>Lets time pass, and what happens then end.</summary>
    private async Task PassAsync(int milliseconds, int pause = 25)
    {
        this._clock.Advance(milliseconds);
        await Task.Delay(pause).ConfigureAwait(false);
    }

    private sealed class SlowIntelligence(Action work, TimeSpan interval) : INpcIntelligence
    {
        public ValueTask<TimeSpan> ActAsync()
        {
            work();
            return new(interval);
        }

        public void RegisterHit(ICombatant attacker)
        {
        }

        public void Forget()
        {
        }
    }

    private sealed class FailingIntelligence : INpcIntelligence
    {
        public int Calls { get; private set; }

        public ValueTask<TimeSpan> ActAsync()
        {
            this.Calls++;
            throw new NotSupportedException();
        }

        public void RegisterHit(ICombatant attacker)
        {
        }

        public void Forget()
        {
        }
    }
}

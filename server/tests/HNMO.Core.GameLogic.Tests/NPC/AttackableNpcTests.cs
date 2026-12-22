// <copyright file="AttackableNpcTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.NPC;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Tests.Map;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests of the life of a monster: hits, death and return (gamelogic-plugins 4.2 point 1).</summary>
[TestFixture]
internal class AttackableNpcTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);

    private readonly TestCombatant _player = TestCombatant.Player();

    private ManualClock _clock = null!;

    private RecordingRandomSource _random = null!;

    private TestLogger _logger = null!;

    private GameMap _map = null!;

    [SetUp]
    public void SetUp()
    {
        this._clock = new();
        this._random = new(1);
        this._logger = new();
        this._map = new(new Model.GameMapDefinition { Id = Guid.NewGuid(), TerrainData = CreateTerrain() }, logger: this._logger);
    }

    /// <summary>It appears with full health on a random walkable tile of its area. Each appearance costs one random number.</summary>
    [Test]
    public async Task AppearsInItsAreaAsync()
    {
        var places = new HashSet<Point>();
        for (var i = 0; i < 100; i++)
        {
            using var npc = this.CreateNpc();
            await npc.SpawnAsync().ConfigureAwait(false);
            places.Add(npc.Position);
            Assert.That((npc.CurrentHealth, npc.IsAlive, npc.Rotation), Is.EqualTo((100, true, Direction.South)));
        }

        // The tile 11/10 is a wall.
        Assert.That(places, Is.EquivalentTo(new[] { new Point(10, 10), new Point(12, 10) }));
        Assert.That(this._random.Draws, Has.Count.EqualTo(100));
    }

    /// <summary>A fixed place is taken as it is, even if nobody could walk there. It costs no random number.</summary>
    [Test]
    public async Task FixedPlaceAsync()
    {
        using var npc = this.CreateNpc(area => (area.X1, area.X2) = (11, 11));
        await npc.SpawnAsync().ConfigureAwait(false);
        Assert.That((npc.Position, this._random.Draws.Count), Is.EqualTo((new Point(11, 10), 0)));
    }

    /// <summary>A walkable fixed place costs no random number either.</summary>
    [Test]
    public async Task WalkableFixedPlaceAsync()
    {
        using var npc = await this.SpawnAsync(area => area.X2 = 10).ConfigureAwait(false);
        Assert.That((npc.Position, this._random.Draws.Count), Is.EqualTo((new Point(10, 10), 0)));
    }

    /// <summary>It's time for the drops one second after the death, once for each death.</summary>
    [Test]
    public async Task DropsAfterASecondAsync()
    {
        using var npc = await this.KillAsync().ConfigureAwait(false);
        this._clock.Advance(999);
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(npc.Drops, Is.Empty);
        this._clock.Advance(1);
        Assert.That(() => npc.Drops.ToArray(), Is.EqualTo(npc.Deaths).After(3000, 5));
    }

    /// <summary>Hits take health; who dealt how much is known in the order of the first hit. Pets count for their owner.</summary>
    [Test]
    public async Task DamageCountsForPlayersAsync()
    {
        using var npc = await this.SpawnAsync().ConfigureAwait(false);
        var other = TestCombatant.Player();
        await npc.TakeHitAsync(Hit(10), new TestCombatant(CombatantKind.Pet) { Owner = other }).ConfigureAwait(false);
        await npc.TakeHitAsync(Hit(20), this._player).ConfigureAwait(false);
        await npc.TakeHitAsync(Hit(0), TestCombatant.Player()).ConfigureAwait(false);
        await npc.TakeHitAsync(Hit(5), TestCombatant.Monster()).ConfigureAwait(false);
        await npc.TakeHitAsync(Hit(7), new TestCombatant(CombatantKind.SummonedMonster) { Owner = other }).ConfigureAwait(false);
        Assert.That(npc.CurrentHealth, Is.EqualTo(58));
        Assert.That(npc.Damages, Is.EqualTo(new[] { new DamageDealt<ICombatant>(other, null, 17), new DamageDealt<ICombatant>(this._player, null, 20) }));
    }

    /// <summary>It dies once, no matter how many hits arrive at the same time, and no damage gets lost or counts twice.</summary>
    [Test]
    public async Task DiesOnceAsync()
    {
        using var npc = await this.SpawnAsync().ConfigureAwait(false);
        var players = Enumerable.Range(0, 30).Select(_ => TestCombatant.Player()).ToList();
        await Task.WhenAll(players.Select(x => Task.Run(async () => await npc.TakeHitAsync(Hit(7), x).ConfigureAwait(false)))).WaitAsync(Limit).ConfigureAwait(false);
        Assert.That((npc.IsAlive, npc.CurrentHealth, npc.Deaths.Count), Is.EqualTo((false, 0, 1)));
        Assert.That(npc.Deaths[0].Damages.Sum(x => x.Damage), Is.EqualTo(100));
        Assert.That(npc.Deaths[0].Damages.Select(x => x.Attacker), Has.Member(npc.Deaths[0].Killer));
    }

    /// <summary>A dead one takes no hits and can't be healed.</summary>
    [Test]
    public async Task DeadStaysDeadAsync()
    {
        using var npc = await this.KillAsync().ConfigureAwait(false);
        npc.Heal(50);
        await npc.TakeHitAsync(Hit(5), this._player).ConfigureAwait(false);
        Assert.That((npc.IsAlive, npc.CurrentHealth, npc.Deaths.Count), Is.EqualTo((false, 0, 1)));
    }

    /// <summary>Healing stops at the maximum.</summary>
    [Test]
    public async Task HealsUpToTheMaximumAsync()
    {
        using var npc = await this.SpawnAsync().ConfigureAwait(false);
        await npc.TakeHitAsync(Hit(30), this._player).ConfigureAwait(false);
        npc.Heal(10);
        Assert.That(npc.CurrentHealth, Is.EqualTo(80));
        npc.Heal(uint.MaxValue);
        Assert.That(npc.CurrentHealth, Is.EqualTo(100));
    }

    /// <summary>After its delay it comes back with the same number, full health and without old damage.</summary>
    [Test]
    public async Task ComesBackAsync()
    {
        using var npc = await this.KillAsync().ConfigureAwait(false);
        var id = npc.Id;
        this._clock.Advance(4999);
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(npc.IsAlive, Is.False);
        this._clock.Advance(1);
        Assert.That(() => npc.IsAlive, Is.True.After(3000, 5));
        Assert.That((npc.Id, npc.CurrentHealth, npc.Damages.Count, this._map.GetObject(id)), Is.EqualTo((id, 100, 0, npc)));
        await npc.TakeHitAsync(Hit(100), this._player).ConfigureAwait(false);
        Assert.That(npc.Deaths, Has.Count.EqualTo(2));
    }

    /// <summary>Whoever is near sees it again as new on the map.</summary>
    [Test]
    public async Task ReturnIsShownAsync()
    {
        var observer = new TestObserver { Position = new Point(10, 10) };
        await this._map.AddAsync(observer).ConfigureAwait(false);
        using var npc = await this.SpawnAsync().ConfigureAwait(false);
        observer.TakeLog();
        await npc.TakeHitAsync(Hit(100), this._player).ConfigureAwait(false);
        Assert.That(observer.TakeLog(), Is.EqualTo(new[] { $"hit {npc.Id} 100", $"killed {npc.Id}" }));
        var late = new TestObserver { Position = new Point(10, 10) };
        await this._map.AddAsync(late).ConfigureAwait(false);
        Assert.That(late.TakeLog(), Is.Empty, "Whoever comes later doesn't see the dead monster.");
        this._clock.Advance(5000);
        var log = new List<string>();
        Assert.That(() => { log.AddRange(observer.TakeLog()); return log.Contains($"npc {npc.Id} new"); }, Is.True.After(3000, 5));
    }

    /// <summary>Only what appears automatically comes back. Everything else leaves the map.</summary>
    [Test]
    public async Task DoesNotComeBackAsync()
    {
        using var npc = await this.KillAsync(area => area.SpawnTrigger = SpawnTrigger.OnceAtEventStart).ConfigureAwait(false);
        this._clock.Advance(60_000);
        Assert.That(() => this._map.GetObject(MapObjectNumbers.FirstObjectNumber), Is.Null.After(3000, 5));
        Assert.That(npc.IsAlive, Is.False);
    }

    /// <summary>What was taken off the map while it was dead stays away.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task RemovedWhileDeadAsync(bool dispose)
    {
        using var npc = await this.KillAsync().ConfigureAwait(false);
        await this._map.RemoveAsync(npc).ConfigureAwait(false);
        if (dispose)
        {
            npc.Dispose();
            Assert.That(this._clock.RunningDelays, Is.Zero);
        }

        this._clock.Advance(60_000);
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That((npc.IsAlive, this._map.GetObject(MapObjectNumbers.FirstObjectNumber)), Is.EqualTo((false, (ILocateable?)null)));
    }

    /// <summary>An error of somebody who learns about the death is logged, and it still comes back.</summary>
    [Test]
    public async Task ErrorAtTheDeathAsync()
    {
        using var npc = await this.SpawnAsync().ConfigureAwait(false);
        npc.OnDeath = () => throw new NotSupportedException();
        await npc.TakeHitAsync(Hit(100), this._player).ConfigureAwait(false);
        Assert.That(this._logger.Errors, Has.One.InstanceOf<NotSupportedException>());
        this._clock.Advance(5000);
        Assert.That(() => npc.IsAlive, Is.True.After(3000, 5));
    }

    /// <summary>The maximum of health of the area counts.</summary>
    [Test]
    public async Task HealthOfTheAreaAsync()
    {
        using var npc = await this.SpawnAsync(area => area.MaximumHealthOverride = 7).ConfigureAwait(false);
        Assert.That(npc.CurrentHealth, Is.EqualTo(7));
    }

    private static HitResult Hit(uint damage) => new(new HitInfo(damage, 0, DamageAttributes.Undefined));

    private static byte[] CreateTerrain()
    {
        // Three bytes of header, then a byte for each tile, row by row. 4 is a wall.
        var result = new byte[3 + (256 * 256)];
        result[3 + (10 * 256) + 11] = 4;
        return result;
    }

    private async Task<TestNpc> KillAsync(Action<Model.MonsterSpawnArea>? change = null)
    {
        var npc = await this.SpawnAsync(change).ConfigureAwait(false);
        await npc.TakeHitAsync(Hit(1000), this._player).ConfigureAwait(false);
        return npc;
    }

    private async Task<TestNpc> SpawnAsync(Action<Model.MonsterSpawnArea>? change = null)
    {
        var npc = this.CreateNpc(change);
        await npc.SpawnAsync().ConfigureAwait(false);
        return npc;
    }

    private TestNpc CreateNpc(Action<Model.MonsterSpawnArea>? change = null)
    {
        var area = new Model.MonsterSpawnArea { X1 = 10, X2 = 12, Y1 = 10, Y2 = 10, Direction = Direction.South };
        change?.Invoke(area);
        var definition = MonsterAttributeTests.CreateDefinition((Stats.MaximumHealth, 100));
        definition.RespawnDelay = TimeSpan.FromSeconds(5);
        return new TestNpc(area, definition, this._map, this._clock, this._random);
    }

    /// <summary>Something which can be attacked and remembers its deaths.</summary>
    private sealed class TestNpc(MonsterSpawnArea area, MonsterDefinition definition, GameMap map, IClock clock, IRandomizer randomizer)
        : AttackableNpcBase(area, definition, map, clock, randomizer)
    {
        public List<DeathInformation> Deaths { get; } = [];

        public List<DeathInformation> Drops { get; } = [];

        public Action? OnDeath { get; set; }

        protected override ValueTask OnKilledAsync(DeathInformation death)
        {
            this.Deaths.Add(death);
            this.OnDeath?.Invoke();
            return default;
        }

        protected override ValueTask OnDropAsync(DeathInformation death)
        {
            this.Drops.Add(death);
            return default;
        }
    }
}

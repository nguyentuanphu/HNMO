// <copyright file="AttackableNpcTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.NPC;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Tests.Map;
using HNMO.GameLogic.Views.World;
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
        Assert.That(npc.DropDeaths, Is.Empty);
        this._clock.Advance(1);
        Assert.That(() => npc.DropDeaths.ToArray(), Is.EqualTo(npc.Deaths).After(3000, 5));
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
        Assert.That(observer.TakeLog(), Is.EqualTo(new[] { $"hit {npc.Id} 100", $"killed {npc.Id}" }), "The killer isn't on the map.");
        var late = new TestObserver { Position = new Point(10, 10) };
        await this._map.AddAsync(late).ConfigureAwait(false);
        Assert.That(late.TakeLog(), Is.Empty, "Whoever comes later doesn't see the dead monster.");
        this._clock.Advance(5000);
        await WaitForReturnAsync(npc).ConfigureAwait(false);
        await FlushAsync(observer, late).ConfigureAwait(false);
        Assert.That(observer.TakeLog(), Is.EqualTo(new[] { $"out {npc.Id}", $"npc {npc.Id} new" }));
        Assert.That(late.TakeLog(), Is.EqualTo(new[] { $"npc {npc.Id} new" }));
        Assert.That(observer.Mistakes.Concat(late.Mistakes), Is.Empty);
    }

    /// <summary>Only what appears automatically comes back. Everything else leaves the map.</summary>
    [Test]
    public async Task DoesNotComeBackAsync()
    {
        using var npc = await this.KillAsync(area => area.SpawnTrigger = SpawnTrigger.OnceAtEventStart).ConfigureAwait(false);
        this._clock.Advance(60_000);
        Assert.That(() => this._map.GetObject(MapObjectNumbers.FirstObjectNumber), Is.Null.After(3000, 5));
        Assert.That((npc.IsAlive, npc.DropDeaths.Count), Is.EqualTo((false, 1)));
    }

    /// <summary>What doesn't come back lies on the map for a second. An error with its drops changes nothing.</summary>
    [TestCase(SpawnTrigger.AutomaticDuringEvent)]
    [TestCase(SpawnTrigger.AutomaticDuringWave)]
    [TestCase(SpawnTrigger.ManuallyForEvent)]
    public async Task LeavesAfterASecondAsync(SpawnTrigger trigger)
    {
        using var npc = await this.SpawnAsync(area => area.SpawnTrigger = trigger).ConfigureAwait(false);
        npc.OnDrop = () => throw new NotSupportedException();
        await npc.TakeHitAsync(Hit(100), this._player).ConfigureAwait(false);
        this._clock.Advance(999);
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(this._map.GetObject(npc.Id), Is.SameAs(npc));
        this._clock.Advance(1);
        Assert.That(() => this._map.GetObject(MapObjectNumbers.FirstObjectNumber), Is.Null.After(3000, 5));
        Assert.That(this._logger.Errors, Has.One.InstanceOf<NotSupportedException>());
    }

    /// <summary>It also leaves the map if it's disposed before.</summary>
    [Test]
    public async Task DisposedWhileDeadAsync()
    {
        using var npc = await this.KillAsync(area => area.SpawnTrigger = SpawnTrigger.OnceAtEventStart).ConfigureAwait(false);
        npc.Dispose();
        Assert.That(() => this._map.GetObject(MapObjectNumbers.FirstObjectNumber), Is.Null.After(3000, 5));
        Assert.That(npc.DropDeaths, Is.Empty);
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

    /// <summary>What isn't on the map or was disposed takes no hits, for example of a poison which still works.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task GoneTakesNoHitsAsync(bool dispose)
    {
        using var npc = await this.SpawnAsync().ConfigureAwait(false);
        if (dispose)
        {
            npc.Dispose();
        }
        else
        {
            await this._map.RemoveAsync(npc).ConfigureAwait(false);
        }

        await npc.TakeHitAsync(Hit(100), this._player).ConfigureAwait(false);
        Assert.That((npc.IsAlive, npc.Deaths.Count, npc.LastDeath), Is.EqualTo((false, 0, (DeathInformation?)null)));
    }

    /// <summary>Poison takes a share of the current health (gamelogic-core 5.5.3).</summary>
    [Test]
    public async Task PoisonHurtsAsync()
    {
        using var npc = await this.SpawnAsync().ConfigureAwait(false);
        var attacker = TestCombatant.Player(new() { { CombatAttribute.PoisonDamageMultiplier, 0.03f } });
        _ = new LateDamage(this._clock, this._random).PoisonAsync(npc, attacker, TimeSpan.FromSeconds(4));
        this._clock.Advance(3000);
        Assert.That(() => npc.CurrentHealth, Is.EqualTo(97).After(3000, 5));
    }

    /// <summary>The attributes of a fight know the current health.</summary>
    [Test]
    public async Task FightKnowsTheHealthAsync()
    {
        using var npc = await this.SpawnAsync().ConfigureAwait(false);
        await npc.TakeHitAsync(Hit(30), this._player).ConfigureAwait(false);
        var attributes = ((ICombatant)npc).Attributes;
        Assert.That((attributes[CombatAttribute.CurrentHealth], attributes[CombatAttribute.MaximumHealth]), Is.EqualTo((70f, 100f)));
    }

    /// <summary>Hits at the same time are shown in the order in which they took health, and the death comes last.</summary>
    [Test]
    public async Task HitsAreShownInOrderAsync()
    {
        var observer = await this.AddObserverAsync().ConfigureAwait(false);
        for (var i = 0; i < 300; i++)
        {
            using var npc = await this.SpawnAsync().ConfigureAwait(false);
            var id = npc.Id;
            observer.TakeLog();
            await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Task.Run(async () => await npc.TakeHitAsync(Hit(30), this._player).ConfigureAwait(false)))).WaitAsync(Limit).ConfigureAwait(false);
            await FlushAsync(observer).ConfigureAwait(false);
            Assert.That(observer.TakeLog(), Is.EqualTo(new[] { $"hit {id} 30", $"hit {id} 30", $"hit {id} 30", $"hit {id} 30", $"killed {id}" }));
            await this._map.RemoveAsync(npc).ConfigureAwait(false);
        }
    }

    /// <summary>A slow client sees everything in its order, also what died meanwhile.</summary>
    [Test]
    public async Task SlowClientAsync()
    {
        var observer = await this.AddObserverAsync().ConfigureAwait(false);
        var goOn = new TaskCompletionSource();
        observer.BeforeView = async () => await goOn.Task.ConfigureAwait(false);
        using var npc = await this.KillAsync().ConfigureAwait(false);
        this._clock.Advance(5000);
        await WaitForReturnAsync(npc).ConfigureAwait(false);
        goOn.SetResult();
        await FlushAsync(observer).ConfigureAwait(false);
        Assert.That(observer.TakeLog(), Is.EqualTo(new[] { $"npc {npc.Id} new", $"hit {npc.Id} 1000", $"killed {npc.Id}", $"out {npc.Id}", $"npc {npc.Id} new" }));
        Assert.That(observer.Mistakes, Is.Empty);
    }

    /// <summary>Whoever comes to a dead monster and goes again hears nothing about it.</summary>
    [Test]
    public async Task VisitorOfADeadOneAsync()
    {
        using var npc = await this.KillAsync().ConfigureAwait(false);
        var visitor = await this.AddObserverAsync().ConfigureAwait(false);
        await this._map.MoveAsync(visitor, new Point(200, 200), MoveType.Walk).ConfigureAwait(false);
        await FlushAsync(visitor).ConfigureAwait(false);
        Assert.That(visitor.TakeLog().Where(x => !x.StartsWith("moved", StringComparison.Ordinal)), Is.Empty);
    }

    /// <summary>Observers who come and go while monsters return and leave see each of them once, and none stays which is gone.</summary>
    [Test]
    public async Task ManyReturnsAtTheSameTimeAsync()
    {
        var observers = new List<TestObserver>();
        for (var i = 0; i < 4; i++)
        {
            observers.Add(await this.AddObserverAsync().ConfigureAwait(false));
        }

        for (var i = 0; i < 300; i++)
        {
            using var npc = await this.KillAsync(area => (area.X1, area.X2) = (10, 60)).ConfigureAwait(false);
            await Task.WhenAll(
                Task.Run(() => this._clock.Advance(5000)),
                Task.Run(async () => await this._map.MoveAsync(observers[0], new Point(200, 200), MoveType.Teleport).ConfigureAwait(false)),
                Task.Run(async () => await this._map.MoveAsync(observers[1], new Point(40, 10), MoveType.Teleport).ConfigureAwait(false)),
                Task.Run(async () => await (i % 2 == 0 ? this._map.RemoveAsync(npc) : default).ConfigureAwait(false))).WaitAsync(Limit).ConfigureAwait(false);
            await this._map.RemoveAsync(npc).ConfigureAwait(false);
            await this._map.MoveAsync(observers[0], new Point(10, 10), MoveType.Teleport).ConfigureAwait(false);
            await this._map.MoveAsync(observers[1], new Point(10, 10), MoveType.Teleport).ConfigureAwait(false);
            await FlushAsync([.. observers]).ConfigureAwait(false);
            Assert.That(observers.SelectMany(x => x.Mistakes).Concat(observers.SelectMany(x => x.Visible).Select(x => $"{x} stays")), Is.Empty, $"Round {i}");
        }
    }

    /// <summary>It returns to another place of its area and looks in the direction of the area again.</summary>
    [Test]
    public async Task ReturnsToARandomPlaceAsync()
    {
        using var npc = await this.SpawnAsync().ConfigureAwait(false);
        var places = new HashSet<Point>();
        for (var i = 0; i < 40; i++)
        {
            npc.Rotation = Direction.North;
            await npc.TakeHitAsync(Hit(100), this._player).ConfigureAwait(false);
            this._clock.Advance(5000);
            await WaitForReturnAsync(npc).ConfigureAwait(false);
            places.Add(npc.Position);
            Assert.That(npc.Rotation, Is.EqualTo(Direction.South));
        }

        Assert.That(places, Has.Count.EqualTo(2));
    }

    /// <summary>What is known about a death: the player behind it, and where it was, also if it returns before its drops.</summary>
    [Test]
    public async Task DeathInformationAsync()
    {
        using var npc = await this.SpawnAsync().ConfigureAwait(false);
        npc.Definition.RespawnDelay = TimeSpan.Zero;
        var place = npc.Position;
        npc.OnDeath = () => Assert.That((npc.IsAlive, npc.LastDeath), Is.EqualTo((false, npc.Deaths[^1])));
        await npc.TakeHitAsync(Hit(100), new TestCombatant(CombatantKind.Pet) { Owner = this._player }).ConfigureAwait(false);
        this._clock.Advance(1000);
        Assert.That(() => npc.DropDeaths.Count, Is.EqualTo(1).After(3000, 5));
        Assert.That((npc.DropDeaths[0].Killer, npc.DropDeaths[0].Position), Is.EqualTo((this._player, place)));
        await WaitForReturnAsync(npc).ConfigureAwait(false);
        Assert.That(npc.LastDeath, Is.Null, "It doesn't keep the players in memory.");
        Assert.That(this._logger.Errors, Is.Empty);
    }

    /// <summary>For the kill of a pet, its owner is shown.</summary>
    [Test]
    public async Task OwnerIsShownAsKillerAsync()
    {
        var observer = await this.AddObserverAsync().ConfigureAwait(false);
        using var owner = await this.SpawnAsync().ConfigureAwait(false);
        using var npc = await this.SpawnAsync().ConfigureAwait(false);
        await npc.TakeHitAsync(Hit(100), new TestCombatant(CombatantKind.Pet) { Owner = owner }).ConfigureAwait(false);
        await FlushAsync(observer).ConfigureAwait(false);
        Assert.That(observer.TakeLog(), Has.Member($"killed {npc.Id} by {owner.Id}"));
    }

    /// <summary>A player who left the game isn't kept in memory by the damage which they dealt.</summary>
    [Test]
    public async Task DamageDoesNotKeepPlayersAsync()
    {
        using var npc = await this.SpawnAsync().ConfigureAwait(false);
        await HitAsync().ConfigureAwait(false);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.That((npc.Damages.Count, npc.CurrentHealth), Is.EqualTo((0, 90)));

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        Task HitAsync() => Task.Run(async () => await npc.TakeHitAsync(Hit(10), TestCombatant.Player()).ConfigureAwait(false));
    }

    /// <summary>A plug-in which raises the maximum when it comes to the map raises its health, too.</summary>
    [Test]
    public async Task PlugInRaisesTheHealthAsync()
    {
        this._map.ObjectAdded += x =>
        {
            ((TestNpc)x.Item).Attributes.AddElement(new AttributeSystem.SimpleElement(1.25f, AttributeSystem.AggregateType.Multiplicate), Stats.MaximumHealth);
            return default;
        };
        using var npc = await this.SpawnAsync().ConfigureAwait(false);
        Assert.That(npc.CurrentHealth, Is.EqualTo(125));
    }

    /// <summary>It can't come to the map a second time, and trying it changes nothing.</summary>
    [Test]
    public async Task SecondSpawnAsync()
    {
        using var npc = await this.SpawnAsync().ConfigureAwait(false);
        await npc.TakeHitAsync(Hit(60), this._player).ConfigureAwait(false);
        Assert.That(async () => await npc.SpawnAsync().ConfigureAwait(false), Throws.InvalidOperationException);
        Assert.That((npc.CurrentHealth, this._random.Draws.Count), Is.EqualTo((40, 1)));
    }

    /// <summary>Without a walkable tile it appears in the first corner, and without a maximum of health it has 1.</summary>
    [Test]
    public async Task IncompleteConfigurationAsync()
    {
        using var npc = await this.SpawnAsync(area => (area.X1, area.X2, area.Y2, area.Y1, area.MaximumHealthOverride) = (20, 21, 9, 9, 0)).ConfigureAwait(false);
        Assert.That((npc.Position, npc.CurrentHealth), Is.EqualTo((new Point(20, 9), 1)));
    }

    /// <summary>A walkable tile of the safezone belongs to the area, too.</summary>
    [Test]
    public async Task SafezoneAsync()
    {
        using var npc = await this.SpawnAsync(area => (area.X1, area.X2, area.Y1, area.Y2) = (29, 31, 9, 9)).ConfigureAwait(false);
        Assert.That((npc.Position, npc.IsInSafezone), Is.EqualTo((new Point(30, 9), true)));
        using var other = await this.SpawnAsync().ConfigureAwait(false);
        Assert.That(other.IsInSafezone, Is.False);
    }

    /// <summary>A return delay which isn't possible is logged. The death goes on, and the monster leaves the map.</summary>
    [Test]
    public async Task ImpossibleReturnDelayAsync()
    {
        using var npc = await this.SpawnAsync(clock: SystemClock.Instance).ConfigureAwait(false);
        npc.Definition.RespawnDelay = TimeSpan.FromDays(60);
        await npc.TakeHitAsync(Hit(100), this._player).ConfigureAwait(false);
        Assert.That(npc.Deaths, Has.Count.EqualTo(1));
        Assert.That(this._logger.Errors, Has.One.InstanceOf<ArgumentOutOfRangeException>());
        Assert.That(() => this._map.GetObject(MapObjectNumbers.FirstObjectNumber), Is.Null.After(5000, 10));
        Assert.That(npc.DropDeaths, Has.Count.EqualTo(1));
    }

    /// <summary>What would come back leaves the map, too, if it's disposed while it's dead.</summary>
    [Test]
    public async Task DisposedBeforeItsReturnAsync()
    {
        using var npc = await this.KillAsync().ConfigureAwait(false);
        npc.Dispose();
        Assert.That(() => this._map.GetObject(MapObjectNumbers.FirstObjectNumber), Is.Null.After(3000, 5));
    }

    /// <summary>What was disposed can't come to the map.</summary>
    [Test]
    public void SpawnAfterDispose()
    {
        var npc = this.CreateNpc();
        npc.Dispose();
        Assert.That(async () => await npc.SpawnAsync().ConfigureAwait(false), Throws.InstanceOf<ObjectDisposedException>());
        Assert.That(this._map.GetObject(MapObjectNumbers.FirstObjectNumber), Is.Null);
    }

    /// <summary>What is disposed while it comes to the map stays without health.</summary>
    [Test]
    public async Task DisposedDuringSpawnAsync()
    {
        this._map.ObjectAdded += x =>
        {
            ((TestNpc)x.Item).Dispose();
            return default;
        };
        using var npc = await this.SpawnAsync().ConfigureAwait(false);
        Assert.That(npc.CurrentHealth, Is.Zero);
    }

    /// <summary>A plug-in which fails after another one has raised the maximum doesn't take the additional health away.</summary>
    [Test]
    public void PlugInFailsAfterRaisingTheHealth()
    {
        this._map.ObjectAdded += x =>
        {
            ((TestNpc)x.Item).Attributes.AddElement(new AttributeSystem.SimpleElement(1.25f, AttributeSystem.AggregateType.Multiplicate), Stats.MaximumHealth);
            throw new NotSupportedException();
        };
        using var npc = this.CreateNpc();
        Assert.That(async () => await npc.SpawnAsync().ConfigureAwait(false), Throws.InstanceOf<NotSupportedException>());
        Assert.That((npc.IsAlive, npc.CurrentHealth), Is.EqualTo((true, 125)));
    }

    /// <summary>A hit which arrives while it comes to the map isn't forgotten.</summary>
    [Test]
    public async Task HitDuringSpawnAsync()
    {
        this._map.ObjectAdded += async x => await ((TestNpc)x.Item).TakeHitAsync(Hit(30), this._player).ConfigureAwait(false);
        using var npc = await this.SpawnAsync().ConfigureAwait(false);
        Assert.That(npc.CurrentHealth, Is.EqualTo(70));
    }

    /// <summary>What was removed while it was dead gets no health at the time of its return.</summary>
    [Test]
    public async Task RemovedStaysWithoutHealthAsync()
    {
        using var npc = await this.KillAsync().ConfigureAwait(false);
        await this._map.RemoveAsync(npc).ConfigureAwait(false);
        this._clock.Advance(60_000);
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That(npc.CurrentHealth, Is.Zero);
    }

    /// <summary>The times count from the death, even if somebody who learns about it takes long. The drops wait for them.</summary>
    [Test]
    public async Task SlowEndOfTheDeathAsync()
    {
        var goOn = new TaskCompletionSource();
        using var npc = await this.SpawnAsync().ConfigureAwait(false);
        npc.OnDeathAsync = async () => await goOn.Task.ConfigureAwait(false);
        var hit = Task.Run(async () => await npc.TakeHitAsync(Hit(100), this._player).ConfigureAwait(false));
        Assert.That(() => npc.Deaths.Count, Is.EqualTo(1).After(3000, 5));
        this._clock.Advance(5000);
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That((npc.IsAlive, npc.DropDeaths.Count), Is.EqualTo((false, 0)));
        goOn.SetResult();
        await hit.WaitAsync(Limit).ConfigureAwait(false);
        Assert.That(() => npc.IsAlive && npc.DropDeaths.Count == 1, Is.True.After(3000, 5));
    }

    /// <summary>A slow client who came while it was dead doesn't see that one, but sees it once after its return.</summary>
    [Test]
    public async Task SlowVisitorOfADeadOneAsync()
    {
        using var npc = await this.KillAsync().ConfigureAwait(false);
        var goOn = new TaskCompletionSource();
        var visitor = new TestObserver { Position = new Point(10, 10), BeforeView = async () => await goOn.Task.ConfigureAwait(false) };
        _ = visitor.InvokeViewPlugInAsync<IObjectMovedPlugIn>(async _ => await goOn.Task.ConfigureAwait(false)).AsTask();
        await this._map.AddAsync(visitor).ConfigureAwait(false);
        this._clock.Advance(5000);
        await WaitForReturnAsync(npc).ConfigureAwait(false);
        goOn.SetResult();
        await FlushAsync(visitor).ConfigureAwait(false);
        Assert.That(visitor.TakeLog(), Is.EqualTo(new[] { $"npc {npc.Id} new" }));
    }

    /// <summary>The place of a death isn't always the first corner of the area.</summary>
    [Test]
    public async Task PlaceOfTheDeathAsync()
    {
        var places = new HashSet<Point>();
        for (var i = 0; i < 20; i++)
        {
            using var npc = await this.KillAsync().ConfigureAwait(false);
            Assert.That(npc.Deaths[0].Position, Is.EqualTo(npc.Position));
            places.Add(npc.Position);
        }

        Assert.That(places, Has.Count.EqualTo(2));
    }

    /// <summary>Hits at the moment of a return, a removal or an arrival are only shown to those who see it, and nobody misses a death.</summary>
    [Test]
    public async Task HitsDuringChangesAsync()
    {
        var observer = await this.AddObserverAsync().ConfigureAwait(false);
        for (var i = 0; i < 1500; i++)
        {
            using var npc = await (i % 2 == 0 ? this.KillAsync() : this.SpawnAsync()).ConfigureAwait(false);
            var visitor = new TestObserver { Position = new Point(10, 10) };
            using var start = new System.Threading.Barrier(3);
            await Task.WhenAll(
                Task.Run(async () =>
                {
                    start.SignalAndWait();
                    if (i % 2 == 0)
                    {
                        this._clock.Advance(5000);
                    }
                    else if (i % 4 == 1)
                    {
                        await this._map.RemoveAsync(npc).ConfigureAwait(false);
                    }
                }),
                Task.Run(async () =>
                {
                    start.SignalAndWait();
                    await this._map.AddAsync(visitor).ConfigureAwait(false);
                }),
                Task.Run(async () =>
                {
                    start.SignalAndWait();
                    var deaths = npc.Deaths.Count;
                    for (var j = 0; j < 2000 && npc.Deaths.Count == deaths; j++)
                    {
                        await npc.TakeHitAsync(Hit(60), this._player).ConfigureAwait(false);
                    }
                })).WaitAsync(Limit).ConfigureAwait(false);
            await FlushAsync(observer, visitor).ConfigureAwait(false);
            Assert.That(observer.Mistakes.Concat(visitor.Mistakes), Is.Empty, $"Round {i}");
            if (!npc.IsAlive && visitor.Visible.Contains(npc.Id))
            {
                Assert.That(visitor.TakeLog(), Has.Some.StartsWith("killed"), $"Round {i}");
            }

            await this._map.RemoveAsync(npc).ConfigureAwait(false);
            await this._map.RemoveAsync(visitor).ConfigureAwait(false);
            await FlushAsync(observer).ConfigureAwait(false);
            observer.TakeLog();
        }
    }

    /// <summary>Who never saw a dead monster doesn't see it move either.</summary>
    [Test]
    public async Task DeadOneIsPushedAsync()
    {
        var witness = await this.AddObserverAsync().ConfigureAwait(false);
        using var npc = await this.KillAsync().ConfigureAwait(false);
        var visitor = await this.AddObserverAsync().ConfigureAwait(false);
        await this._map.MoveAsync(npc, new Point(12, 10), MoveType.Instant).ConfigureAwait(false);
        await FlushAsync(witness, visitor).ConfigureAwait(false);
        Assert.That((witness.TakeLog().Count(x => x.StartsWith("moved")), visitor.TakeLog().Count(x => x.StartsWith("moved"))), Is.EqualTo((1, 0)));
    }

    /// <summary>Nobody sees a hit on something which has already gone.</summary>
    [Test]
    public async Task HitWhileLeavingAsync()
    {
        var observer = await this.AddObserverAsync().ConfigureAwait(false);
        using var npc = await this.SpawnAsync().ConfigureAwait(false);
        for (var round = 0; round < 2000; round++)
        {
            await Task.WhenAll(
                Task.Run(() => npc.TakeHitAsync(Hit(1), this._player).AsTask()),
                Task.Run(() => this._map.RemoveAsync(npc).AsTask())).ConfigureAwait(false);
            await FlushAsync(observer).ConfigureAwait(false);
            Assert.That(observer.TakeLog()[^1], Does.StartWith("out"));
            await npc.SpawnAsync().ConfigureAwait(false);
        }
    }

    private static async Task FlushAsync(params TestObserver[] observers)
    {
        foreach (var observer in observers)
        {
            await observer.InvokeViewPlugInAsync<IObjectMovedPlugIn>(_ => default).AsTask().WaitAsync(Limit).ConfigureAwait(false);
        }
    }

    private static async Task WaitForReturnAsync(TestNpc npc)
    {
        for (var i = 0; i < 3000 && !npc.IsAlive; i++)
        {
            await Task.Delay(1).ConfigureAwait(false);
        }

        // The views are queued in the same step in which it comes back to life.
        Assert.That(npc.IsAlive, Is.True);
        await npc.CurrentMap.MoveAsync(npc, npc.Position, MoveType.Walk, MoveNotice.Nobody).ConfigureAwait(false);
        await Task.Delay(5).ConfigureAwait(false);
    }

    private static HitResult Hit(uint damage) => new(new HitInfo(damage, 0, DamageAttributes.Undefined));

    private static byte[] CreateTerrain()
    {
        // Three bytes of header, then a byte for each tile, row by row. 4 is a wall.
        var result = new byte[3 + (256 * 256)];
        result[3 + (10 * 256) + 11] = 4;

        // Row 9 has walls at 20 and 21, a tile of the safezone at 30 and walls at 29 and 31.
        result[3 + (9 * 256) + 20] = 4;
        result[3 + (9 * 256) + 21] = 4;
        result[3 + (9 * 256) + 29] = 4;
        result[3 + (9 * 256) + 30] = 1;
        result[3 + (9 * 256) + 31] = 4;
        return result;
    }

    private async Task<TestObserver> AddObserverAsync()
    {
        var result = new TestObserver { Position = new Point(10, 10) };
        await this._map.AddAsync(result).ConfigureAwait(false);
        return result;
    }

    private async Task<TestNpc> KillAsync(Action<Model.MonsterSpawnArea>? change = null)
    {
        var npc = await this.SpawnAsync(change).ConfigureAwait(false);
        await npc.TakeHitAsync(Hit(1000), this._player).ConfigureAwait(false);
        return npc;
    }

    private async Task<TestNpc> SpawnAsync(Action<Model.MonsterSpawnArea>? change = null, IClock? clock = null)
    {
        var npc = this.CreateNpc(change, clock);
        await npc.SpawnAsync().ConfigureAwait(false);
        return npc;
    }

    private TestNpc CreateNpc(Action<Model.MonsterSpawnArea>? change = null, IClock? clock = null)
    {
        var area = new Model.MonsterSpawnArea { X1 = 10, X2 = 12, Y1 = 10, Y2 = 10, Direction = Direction.South };
        change?.Invoke(area);
        var definition = MonsterAttributeTests.CreateDefinition((Stats.MaximumHealth, 100));
        definition.RespawnDelay = TimeSpan.FromSeconds(5);
        return new TestNpc(area, definition, this._map, clock ?? this._clock, this._random);
    }

    /// <summary>Something which can be attacked and remembers its deaths.</summary>
    private sealed class TestNpc(MonsterSpawnArea area, MonsterDefinition definition, GameMap map, IClock clock, IRandomizer randomizer)
        : AttackableNpcBase(area, definition, map, clock, randomizer), IAttacker
    {
        public List<DeathInformation> Deaths { get; } = [];

        public List<DeathInformation> DropDeaths { get; } = [];

        public Action? OnDeath { get; set; }

        public Func<ValueTask>? OnDeathAsync { get; set; }

        public Action? OnDrop { get; set; }

        protected override ValueTask OnKilledAsync(DeathInformation death)
        {
            this.Deaths.Add(death);
            this.OnDeath?.Invoke();
            return this.OnDeathAsync?.Invoke() ?? default;
        }

        protected override ValueTask OnDropAsync(DeathInformation death)
        {
            this.DropDeaths.Add(death);
            this.OnDrop?.Invoke();
            return default;
        }
    }
}

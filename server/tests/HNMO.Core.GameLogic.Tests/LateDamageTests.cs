// <copyright file="LateDamageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Threading;

/// <summary>
/// Tests the damage which arrives some time after its cause.
/// </summary>
[TestFixture]
internal class LateDamageTests
{
    private ManualClock _clock = null!;

    [SetUp]
    public void SetUp() => this._clock = new ManualClock();

    /// <summary>GL-COMBAT-027.</summary>
    [Test]
    public async Task ReflectionArrivesAfterHalfASecondAsync()
    {
        var attacker = TestCombatant.Monster();
        var defender = TestCombatant.Player(new() { { CombatAttribute.DamageReflection, 0.15f } });

        var reflection = this.Create().ReflectAsync(new(350, 650, default), attacker, defender);
        this._clock.Advance(499);
        Assert.That(attacker.Hits, Is.Empty);
        this._clock.Advance(1);
        await reflection.ConfigureAwait(false);

        Assert.That(attacker.Hits, Is.EqualTo(new[] { (new HitResult(new(150, 0, DamageAttributes.Reflected)), (ICombatant)defender) }));
    }

    /// <summary>GL-COMBAT-035: both reflections of a hit are independent, and one without a whole point isn't scheduled.</summary>
    [Test]
    public void FullReflectionHasItsOwnRoll()
    {
        var random = new ScriptedRandomSource(0.2);
        var attacker = TestCombatant.Player();
        var defender = TestCombatant.Player(new()
        {
            { CombatAttribute.DamageReflection, 0.15f },
            { CombatAttribute.FullyReflectDamageAfterHitChance, 0.25f },
        });

        _ = this.Create(random).ReflectAsync(new(3, 0, default), attacker, defender);
        Assert.That(random.Draws, Is.EqualTo(new[] { "double" }));
        Assert.That(this._clock.Delays, Is.EqualTo(new[] { 500.0 }));
        this._clock.Advance(500);

        Assert.That(attacker.Hits.Select(hit => hit.Hit.Hit), Is.EqualTo(new[] { new HitInfo(3, 0, DamageAttributes.Reflected) }));
    }

    [Test]
    public void BothReflectionsArrive()
    {
        var attacker = TestCombatant.Player();
        var defender = TestCombatant.Player(new() { { CombatAttribute.DamageReflection, 0.1f }, { CombatAttribute.FullyReflectDamageAfterHitChance, 1 } });

        _ = this.Create().ReflectAsync(new(1000, 0, default), attacker, defender);
        this._clock.Advance(500);

        Assert.That(attacker.Hits.Select(hit => hit.Hit.Hit.HealthDamage), Is.EquivalentTo(new[] { 100u, 1000u }));
    }

    /// <summary>A trap has no health which a reflection could take.</summary>
    [Test]
    public void NothingIsReflectedToATrap()
    {
        var defender = TestCombatant.Player(new() { { CombatAttribute.DamageReflection, 1 }, { CombatAttribute.FullyReflectDamageAfterHitChance, 1 } });

        var reflection = this.Create().ReflectAsync(new(1000, 0, default), new Trap(), defender);

        Assert.That(reflection.IsCompletedSuccessfully, Is.True);
        Assert.That(this._clock.Delays, Is.Empty);
    }

    [TestCase(0.2499, true)]
    [TestCase(0.25, false)]
    [TestCase(0.26, false)]
    public void FullReflectionOfAMonsterUsesItsOwnDamage(double roll, bool isReflected)
    {
        var attacker = TestCombatant.Monster(new() { { CombatAttribute.MaximumPhysBaseDmg, 777.9f } });
        var defender = TestCombatant.Player(new() { { CombatAttribute.FullyReflectDamageAfterHitChance, 0.25f } });

        _ = this.Create(new ScriptedRandomSource(roll)).ReflectAsync(new(10, 0, default), attacker, defender);
        this._clock.Advance(500);

        Assert.That(attacker.Hits.Select(hit => hit.Hit.Hit.HealthDamage), Is.EqualTo(isReflected ? new[] { 777u } : []));
    }

    /// <summary>The owner is hurt instead of the pet, and only by the standard reflection.</summary>
    [Test]
    public void HitOfAPetIsReflectedToItsOwner()
    {
        var owner = TestCombatant.Player();
        var pet = TestCombatant.Pet(owner);
        var defender = TestCombatant.Player(new()
        {
            { CombatAttribute.DamageReflection, 0.5f },
            { CombatAttribute.FullyReflectDamageAfterHitChance, 1 },
        });
        var random = new ScriptedRandomSource();

        _ = this.Create(random).ReflectAsync(new(100, 0, default), pet, defender);
        this._clock.Advance(500);

        Assert.That(pet.Hits, Is.Empty);
        Assert.That(owner.Hits.Single().Hit.Hit.HealthDamage, Is.EqualTo(50));
        Assert.That(random.Draws, Is.Empty);
    }

    [TestCase(DamageAttributes.Poison)]
    [TestCase(DamageAttributes.Reflected)]
    [TestCase(DamageAttributes.Reflected | DamageAttributes.Critical)]
    public void SomeHitsAreNeverReflected(DamageAttributes attributes)
    {
        var random = new ScriptedRandomSource();
        var defender = TestCombatant.Player(new()
        {
            { CombatAttribute.DamageReflection, 1 },
            { CombatAttribute.FullyReflectDamageAfterHitChance, 1 },
        });

        _ = this.Create(random).ReflectAsync(new(100, 0, attributes), TestCombatant.Player(), defender);

        Assert.That(this._clock.Delays, Is.Empty);
        Assert.That(random.Draws, Is.Empty);
    }

    /// <summary>The product is a <c>float</c>.</summary>
    [Test]
    public void ReflectedShareIsAFloat()
    {
        var defender = new TestAttributes { { CombatAttribute.DamageReflection, 0.9f } };

        Assert.That(Reflection.GetStandard(new(4, 6, default), defender), Is.EqualTo(9));
        Assert.That(Reflection.GetStandard(new(4, 6, default), new TestAttributes { { CombatAttribute.DamageReflection, -1 } }), Is.Zero);
    }

    /// <summary>The reflected damage is split by the state at its arrival, with the draws of any hit.</summary>
    [Test]
    public void ReflectedDamageHitsTheShieldWhichIsThereOnArrival()
    {
        var random = new ScriptedRandomSource(0.1, 0.9);
        var attacker = TestCombatant.Player(new() { { CombatAttribute.ShieldRatio, 0.9f }, { CombatAttribute.HitShockChance, 0.25f } });
        var defender = TestCombatant.Player(new() { { CombatAttribute.DamageReflection, 1 }, { CombatAttribute.ShieldBypassChance, 0.5f } });

        _ = this.Create(random).ReflectAsync(new(1000, 0, default), attacker, defender);
        Assert.That(random.Draws, Is.Empty);
        attacker.Values[CombatAttribute.CurrentShield] = 100;
        this._clock.Advance(500);

        Assert.That(attacker.Hits.Single().Hit, Is.EqualTo(new HitResult(new(100, 900, DamageAttributes.Reflected), true)));
        Assert.That(random.Draws, Is.EqualTo(new[] { "double", "double" }));
    }

    /// <summary>The state at the arrival counts, not the one at the hit.</summary>
    [TestCase(true, true, 0)]
    [TestCase(false, true, 1)]
    [TestCase(false, false, 0)]
    public void ReflectionLooksAtTheTargetWhenItArrives(bool isSafe, bool isAlive, int hits)
    {
        var attacker = TestCombatant.Player();
        attacker.IsInSafezone = !isSafe;
        attacker.IsAlive = !isAlive;
        var defender = TestCombatant.Player(new() { { CombatAttribute.DamageReflection, 1 } });

        _ = this.Create().ReflectAsync(new(100, 0, default), attacker, defender);
        attacker.IsInSafezone = isSafe;
        attacker.IsAlive = isAlive;
        this._clock.Advance(500);

        Assert.That(attacker.Hits, Has.Count.EqualTo(hits));
    }

    /// <summary>A summoned monster takes reflected damage itself, also when it knows its owner.</summary>
    [Test]
    public void HitOfASummonedMonsterIsReflectedToItself()
    {
        var owner = TestCombatant.Player();
        var summoned = new TestCombatant(CombatantKind.SummonedMonster, new() { { CombatAttribute.MaximumPhysBaseDmg, 777 } }) { Owner = owner };
        var defender = TestCombatant.Player(new()
        {
            { CombatAttribute.DamageReflection, 0.5f },
            { CombatAttribute.FullyReflectDamageAfterHitChance, 1 },
        });

        _ = this.Create(new ScriptedRandomSource(0)).ReflectAsync(new(100, 0, default), summoned, defender);
        this._clock.Advance(500);

        Assert.That(owner.Hits, Is.Empty);
        Assert.That(summoned.Hits.Select(hit => hit.Hit.Hit.HealthDamage), Is.EquivalentTo(new[] { 50u, 777u }));
    }

    /// <summary>GL-COMBAT-036: a safezone protects players from every kind of late damage, except from their own.</summary>
    [TestCase(CombatantKind.Player, false, 0)]
    [TestCase(CombatantKind.Player, true, 3)]
    [TestCase(CombatantKind.Monster, false, 3)]
    public void SafezoneProtectsPlayersFromOthers(CombatantKind kind, bool isOwnDamage, int hits)
    {
        var target = new TestCombatant(kind, new() { { CombatAttribute.CurrentHealth, 1000 } }) { IsInSafezone = true };
        var other = isOwnDamage ? target : TestCombatant.Player();
        other.Values[CombatAttribute.DamageReflection] = 1;
        other.Values[CombatAttribute.PoisonDamageMultiplier] = 0.03f;
        var random = new ScriptedRandomSource();
        var damage = this.Create(random);

        _ = damage.ReflectAsync(new(100, 0, default), target, other);
        _ = damage.PoisonAsync(target, other, TimeSpan.FromSeconds(3.5));
        _ = damage.BleedAsync(target, other, 5, TimeSpan.FromSeconds(1.5));
        this._clock.Advance(500);
        this._clock.Advance(500);
        this._clock.Advance(2000);

        Assert.That(target.Hits, Has.Count.EqualTo(hits));
    }

    /// <summary>GL-COMBAT-028: each tick takes 3 % of the health which is left then.</summary>
    [Test]
    public void PoisonTakesAShareOfTheHealthWhichIsLeft()
    {
        var target = CreatePlayerWithHealth(5000);
        target.Values[CombatAttribute.CurrentShield] = 1000;
        target.OnHit = hit => target.Values[CombatAttribute.CurrentHealth] -= hit.Hit.HealthDamage;
        var attacker = TestCombatant.Monster(new() { { CombatAttribute.PoisonDamageMultiplier, 0.03f }, { CombatAttribute.ShieldBypassChance, 1 } });

        var poison = this.Create().PoisonAsync(target, attacker, TimeSpan.FromSeconds(10));
        this._clock.Advance(2999);
        Assert.That(target.Hits, Is.Empty);
        this._clock.Advance(1);
        for (var second = 3; second < 30; second++)
        {
            this._clock.Advance(1000);
        }

        Assert.That(target.Hits.Select(hit => hit.Hit), Is.EqualTo(new uint[] { 150, 145, 141 }.Select(damage => new HitResult(new(damage, 0, DamageAttributes.Poison)))));
        Assert.That(this._clock.Delays.Distinct(), Is.EqualTo(new[] { 3000.0 }));
        Assert.That(poison.IsCompletedSuccessfully, Is.True);
    }

    /// <summary>GL-COMBAT-028: each second takes the same, split like any other hit.</summary>
    [Test]
    public void BleedingTakesTheSameEachSecond()
    {
        var target = CreatePlayerWithHealth(5000);
        target.Values[CombatAttribute.CurrentShield] = 5000;
        target.Values[CombatAttribute.ShieldRatio] = 0.9f;
        var hit = new HitInfo(400, 600, DamageAttributes.Critical);
        var attacker = TestCombatant.Player(new() { { CombatAttribute.BleedingDamageMultiplier, 0.9f } });

        Assert.That(Bleeding.GetDamage(hit, 1, attacker.Attributes), Is.EqualTo(600f));
        Assert.That(Bleeding.GetDamage(new(10, 0, default), 75, attacker.Attributes), Is.EqualTo(9f));
        Assert.That(Bleeding.GetDamage(new(0, 0, default), 1, attacker.Attributes), Is.Zero);

        _ = this.Create().BleedAsync(target, attacker, Bleeding.GetDamage(hit, 1, attacker.Attributes), TimeSpan.FromSeconds(3.5));
        for (var tick = 0; tick < 10; tick++)
        {
            this._clock.Advance(1000);
        }

        Assert.That(target.Hits.Select(late => late.Hit), Is.EqualTo(Enumerable.Repeat(new HitResult(new(60, 540, DamageAttributes.Undefined)), 3)));
        Assert.That(this._clock.Delays.Distinct(), Is.EqualTo(new[] { 1000.0 }));
    }

    /// <summary>An effect is over at its end, so that no tick falls on that moment.</summary>
    [TestCase(1000, 0)]
    [TestCase(3000, 2)]
    [TestCase(3001, 3)]
    public void NoTickAtTheVeryEnd(int milliseconds, int ticks)
    {
        var target = CreatePlayerWithHealth(5000);
        _ = this.Create().BleedAsync(target, TestCombatant.Player(), 10, TimeSpan.FromMilliseconds(milliseconds));
        for (var tick = 0; tick < 5; tick++)
        {
            this._clock.Advance(1000);
        }

        Assert.That(target.Hits, Has.Count.EqualTo(ticks));
    }

    [TestCase(0f)]
    [TestCase(-5f)]
    public void WithoutDamageNobodyBleeds(float damage)
    {
        _ = this.Create().BleedAsync(CreatePlayerWithHealth(1), TestCombatant.Player(), damage, TimeSpan.FromSeconds(5));

        Assert.That(this._clock.Delays, Is.Empty);
    }

    /// <summary>GL-COMBAT-036: the bleeding of master skills doesn't stack.</summary>
    [Test]
    public void MasterBleedingIsNotAppliedTwice()
    {
        var target = TestCombatant.Monster();
        var attacker = new TestAttributes { { CombatAttribute.TotalStrength, 1001 } };

        Assert.That(Bleeding.GetMasterDamage(new(0, 1, default), target, attacker, 20, 0.5f), Is.EqualTo(520.5f));
        Assert.That(Bleeding.GetMasterDamage(new(0, 0, default), target, attacker, 20, 0.5f), Is.Zero);
        target.Effects.Add(75);
        Assert.That(Bleeding.GetMasterDamage(new(0, 1, default), target, attacker, 20, 0.5f), Is.Zero);
    }

    /// <summary>The drainer gets the whole points of each tick as health, up to the maximum and only while alive.</summary>
    [Test]
    public void DrainerIsHealedByEachTick()
    {
        var target = new TestCombatant(CombatantKind.Monster, new() { { CombatAttribute.CurrentHealth, 1000 } });
        target.OnHit = hit => target.Values[CombatAttribute.CurrentHealth] -= hit.Hit.HealthDamage;
        var drainer = CreatePlayerWithHealth(100);
        drainer.Values[CombatAttribute.MaximumHealth] = 130;

        _ = this.Create().BleedAsync(target, drainer, 20.9f, TimeSpan.FromSeconds(10), drainer);
        this._clock.Advance(1000);
        Assert.That(drainer.Values[CombatAttribute.CurrentHealth], Is.EqualTo(120));
        this._clock.Advance(1000);
        Assert.That(drainer.Values[CombatAttribute.CurrentHealth], Is.EqualTo(130));

        drainer.IsAlive = false;
        drainer.Values[CombatAttribute.CurrentHealth] = 0;
        this._clock.Advance(1000);
        Assert.That(drainer.Values[CombatAttribute.CurrentHealth], Is.Zero);
        Assert.That(drainer.Heals, Is.EqualTo(new uint[] { 20, 20, 20 }));
        Assert.That(target.Hits.Select(hit => hit.Hit.Hit.HealthDamage), Is.EqualTo(new uint[] { 20, 20, 20 }));
    }

    /// <summary>Each tick hurts the target first and heals the drainer after that.</summary>
    [Test]
    public void TheDamageComesBeforeTheHealing()
    {
        var target = CreatePlayerWithHealth(1000);
        var drainer = CreatePlayerWithHealth(100);
        var healsAtHit = new List<int>();
        target.OnHit = hit =>
        {
            healsAtHit.Add(drainer.Heals.Count);
            target.Values[CombatAttribute.CurrentHealth] -= hit.Hit.HealthDamage;
        };

        _ = this.Create().BleedAsync(target, drainer, 20, TimeSpan.FromSeconds(10), drainer);
        this._clock.Advance(1000);
        this._clock.Advance(1000);

        Assert.That(healsAtHit, Is.EqualTo(new[] { 0, 1 }));
        Assert.That(drainer.Heals, Has.Count.EqualTo(2));
    }

    /// <summary>Unconfirmed: where a safezone prevents the damage, there is nothing to drain.</summary>
    [Test]
    public void NothingIsDrainedInASafezone()
    {
        var target = CreatePlayerWithHealth(1000);
        target.IsInSafezone = true;
        var drainer = CreatePlayerWithHealth(100);

        _ = this.Create().BleedAsync(target, drainer, 20, TimeSpan.FromSeconds(10), drainer);
        this._clock.Advance(1000);

        Assert.That(drainer.Heals, Is.Empty);
    }

    /// <summary>When bleeding lands on a target that takes zero damage (for example invulnerable), the drainer heals by zero.</summary>
    [Test]
    public void BleedingAgainstInvulnerableTargetHealsDrainerByZero()
    {
        var target = CreatePlayerWithHealth(1000);
        target.OnHit = _ => { };
        var drainer = CreatePlayerWithHealth(100);

        _ = this.Create().BleedAsync(target, drainer, 20, TimeSpan.FromSeconds(10), drainer);
        this._clock.Advance(1000);

        Assert.Multiple(() =>
        {
            Assert.That(target.Hits, Has.Count.EqualTo(1));
            Assert.That(drainer.Heals, Is.Empty);
        });
    }

    /// <summary>Reflected damage does not land when both players move to the same new map before the delay finishes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReflectionDoesNotLandWhenBothPlayersMoveToSameNewMapAsync()
    {
        var world = new Players.PlayerWorld();
        var (attacker, _) = await world.EnterAsync(world.Character(100, 100)).ConfigureAwait(false);
        var (defender, _) = await world.EnterAsync(world.Character(101, 100)).ConfigureAwait(false);
        try
        {
            defender.Attributes!.AddElement(new HNMO.AttributeSystem.SimpleElement(1f), Attributes.Stats.DamageReflection);
            var healthBefore = attacker.Attributes![Attributes.Stats.CurrentHealth];

            var reflection = new LateDamage(world.Clock, new RecordingRandomSource(1)).ReflectAsync(new(200, 0, default), attacker, defender);

            var secondGate = new HNMO.Persistence.BasicModel.ExitGate { Id = Guid.NewGuid(), Map = world.SecondMap.Definition, X1 = 60, X2 = 60, Y1 = 60, Y2 = 60 };
            Assert.That(await attacker.WarpToAsync(secondGate).ConfigureAwait(false), Is.True);
            await attacker.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            Assert.That(await defender.WarpToAsync(secondGate).ConfigureAwait(false), Is.True);
            await defender.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            Assert.That(attacker.CurrentMap, Is.SameAs(defender.CurrentMap).And.SameAs(world.SecondMap));

            world.Clock.Advance(500);
            await reflection.ConfigureAwait(false);

            Assert.That(attacker.Attributes[Attributes.Stats.CurrentHealth], Is.EqualTo(healthBefore));
        }
        finally
        {
            await attacker.DisposeAsync().ConfigureAwait(false);
            await defender.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>The ticks keep their rhythm, also when a hit takes some time.</summary>
    [Test]
    public void TicksDoNotDrift()
    {
        var target = CreatePlayerWithHealth(5000);
        target.OnHit = _ => this._clock.Advance(100);
        _ = this.Create().BleedAsync(target, TestCombatant.Player(), 10, TimeSpan.FromMilliseconds(3500));
        this._clock.Advance(1000);
        this._clock.Advance(900);
        this._clock.Advance(900);

        Assert.That(target.Hits, Has.Count.EqualTo(3));
        Assert.That(this._clock.Delays, Is.EqualTo(new[] { 1000.0, 900.0, 900.0, 900.0 }));
    }

    /// <summary>Unconfirmed: a tick waits for the one before, and follows at once if it is late.</summary>
    [Test]
    public void TicksDoNotOverlap()
    {
        var hit = new TaskCompletionSource();
        var target = CreatePlayerWithHealth(5000);
        target.HitEnd = hit.Task;
        _ = this.Create().BleedAsync(target, TestCombatant.Player(), 10, TimeSpan.FromSeconds(10));
        this._clock.Advance(1000);
        this._clock.Advance(1500);
        Assert.That(this._clock.Delays, Is.EqualTo(new[] { 1000.0 }));

        hit.SetResult();
        this._clock.Advance(0);
        Assert.That(target.Hits, Has.Count.EqualTo(2));
        Assert.That(this._clock.Delays, Is.EqualTo(new[] { 1000.0, 0.0, 500.0 }));
    }

    /// <summary>The timer of a system can end a little early. That gives no tick at the end of the effect.</summary>
    [Test]
    public void EarlyTimersGiveNoFurtherTick()
    {
        var target = CreatePlayerWithHealth(5000);
        var damage = new LateDamage(new ImpreciseClock(this._clock, TimeSpan.FromMilliseconds(1)), new RecordingRandomSource(1));
        _ = damage.BleedAsync(target, TestCombatant.Player(), 10, TimeSpan.FromSeconds(2));
        this._clock.Advance(999);
        this._clock.Advance(1000);
        this._clock.Advance(1000);

        Assert.That(target.Hits, Has.Count.EqualTo(1));
    }

    /// <summary>An effect can end after the timer, but before its tick.</summary>
    [Test]
    public void CancelledEffectsDoNotTick()
    {
        using var cancellation = new CancellationTokenSource();
        var target = CreatePlayerWithHealth(5000);
        var damage = new LateDamage(new ImpreciseClock(this._clock, TimeSpan.Zero), new RecordingRandomSource(1));
        var bleeding = damage.BleedAsync(target, TestCombatant.Player(), 10, TimeSpan.FromSeconds(2), null, cancellation.Token);
        cancellation.Cancel();
        this._clock.Advance(1000);

        Assert.That(target.Hits, Is.Empty);
        Assert.That(bleeding.IsCompletedSuccessfully, Is.True);
    }

    /// <summary>A failed hit ends the effect, and the task tells it.</summary>
    [Test]
    public void ErrorsEndTheEffect()
    {
        var target = CreatePlayerWithHealth(5000);
        target.HitEnd = Task.FromException(new InvalidOperationException());
        var bleeding = this.Create().BleedAsync(target, TestCombatant.Player(), 10, TimeSpan.FromSeconds(9));
        this._clock.Advance(1000);

        Assert.That(bleeding.Exception?.InnerException, Is.InstanceOf<InvalidOperationException>());
        Assert.That(this._clock.RunningDelays, Is.Zero);
    }

    /// <summary>A dead target ends the effect for good, even if it lives again.</summary>
    [Test]
    public void EffectsEndWithTheTarget()
    {
        var target = CreatePlayerWithHealth(1000);
        var attacker = TestCombatant.Monster(new() { { CombatAttribute.PoisonDamageMultiplier, 0.5f } });
        var damage = this.Create();
        var poison = damage.PoisonAsync(target, attacker, TimeSpan.FromMinutes(1));
        var bleeding = damage.BleedAsync(target, attacker, 10, TimeSpan.FromMinutes(1));

        target.IsAlive = false;
        this._clock.Advance(3000);
        target.IsAlive = true;

        Assert.That(target.Hits, Is.Empty);
        Assert.That((poison.IsCompletedSuccessfully, bleeding.IsCompletedSuccessfully), Is.EqualTo((true, true)));
    }

    [Test]
    public void EffectsCanEndEarly()
    {
        using var cancellation = new CancellationTokenSource();
        var target = CreatePlayerWithHealth(1000);
        var bleeding = this.Create().BleedAsync(target, TestCombatant.Player(), 10, TimeSpan.FromMinutes(1), null, cancellation.Token);
        this._clock.Advance(1000);
        cancellation.Cancel();
        this._clock.Advance(1000);

        Assert.That(target.Hits, Has.Count.EqualTo(1));
        Assert.That(bleeding.IsCompletedSuccessfully, Is.True);
    }

    private static TestCombatant CreatePlayerWithHealth(float health) => TestCombatant.Player(new() { { CombatAttribute.CurrentHealth, health } });

    private LateDamage Create(IRandomizer? random = null) => new(this._clock, random ?? new RecordingRandomSource(1));

    /// <summary>A clock whose delays end early, and which doesn't notice a cancellation in time.</summary>
    private sealed class ImpreciseClock(ManualClock clock, TimeSpan error) : IClock
    {
        public DateTime UtcNow => clock.UtcNow;

        public long GetTimestamp() => clock.GetTimestamp();

        public Task Delay(TimeSpan delay, CancellationToken cancellationToken = default) => clock.Delay(delay - error, CancellationToken.None);
    }

    private sealed class Trap : ICombatant
    {
        public CombatantKind Kind => CombatantKind.Trap;

        public ICombatAttributes Attributes { get; } = new TestAttributes { { CombatAttribute.MaximumPhysBaseDmg, 500 } };

        public ICombatant? Owner => null;

        public bool HasEffect(short number) => false;
    }
}

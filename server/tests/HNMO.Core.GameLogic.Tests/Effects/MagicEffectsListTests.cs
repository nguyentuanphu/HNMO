// <copyright file="MagicEffectsListTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Effects;

using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Tests.Map;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests of the magic effects of somebody, here of a monster.</summary>
[TestFixture]
internal class MagicEffectsListTests
{
    private static readonly HitResult DeadlyHit = new(new HitInfo(1000, 0, DamageAttributes.Undefined));

    private ManualClock _clock = null!;

    private TestLogger _logger = null!;

    private TestObserver _observer = null!;

    private GameMap _map = null!;

    private TestNpc _npc = null!;

    private float Defense => this._npc.Attributes[Stats.DefenseBase];

    [SetUp]
    public async Task SetUpAsync()
    {
        this._clock = new();
        this._logger = new();
        this._map = new(new Model.GameMapDefinition { Id = Guid.NewGuid() }, logger: this._logger);
        this._observer = new() { Position = new Point(10, 10) };
        await this._map.AddAsync(this._observer).ConfigureAwait(false);
        var definition = MonsterAttributeTests.CreateDefinition((Stats.MaximumHealth, 100), (Stats.DefenseBase, 100));
        definition.RespawnDelay = TimeSpan.FromSeconds(5);
        this._npc = new(new Model.MonsterSpawnArea { X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 }, definition, this._map, this._clock);
        await this._npc.SpawnAsync().ConfigureAwait(false);
        await this.TakeLogAsync().ConfigureAwait(false);
    }

    [TearDown]
    public void TearDown() => this._npc.Dispose();

    /// <summary>An effect changes attributes until its time is over. Observers see both.</summary>
    [Test]
    public async Task EndsAfterItsTimeAsync()
    {
        await this._npc.MagicEffectList.AddEffectAsync(Create(55, -20)).ConfigureAwait(false);
        Assert.That((this.Defense, this._npc.HasEffect(55), this._npc.HasEffect(56)), Is.EqualTo((80f, true, false)));
        this._clock.Advance(9999);
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(this.Defense, Is.EqualTo(80));
        this._clock.Advance(1);
        Assert.That(() => this._npc.HasEffect(55), Is.False.After(3000, 5));
        Assert.That(this.Defense, Is.EqualTo(100));
        Assert.That(await this.TakeLogAsync().ConfigureAwait(false), Is.EqualTo(new[] { $"effect 55 on {this._npc.Id}", $"effect 55 off {this._npc.Id}" }));
    }

    /// <summary>The same effect again replaces the first one. It doesn't add up, and its time starts anew.</summary>
    [Test]
    public async Task ReplacesTheSameEffectAsync()
    {
        await this._npc.MagicEffectList.AddEffectAsync(Create(55, -20)).ConfigureAwait(false);
        this._clock.Advance(6000);
        await this._npc.MagicEffectList.AddEffectAsync(Create(55, -30)).ConfigureAwait(false);
        Assert.That((this.Defense, this._npc.MagicEffectList.ActiveEffects.Count), Is.EqualTo((70f, 1)));
        Assert.That(() => this._clock.RunningDelays, Is.EqualTo(1).After(3000, 5));
        this._clock.Advance(9999);
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(this.Defense, Is.EqualTo(70));
        this._clock.Advance(1);
        Assert.That(() => this.Defense, Is.EqualTo(100).After(3000, 5));
        Assert.That(await this.TakeLogAsync().ConfigureAwait(false), Has.Length.EqualTo(3), "The replaced effect isn't shown as ended.");
    }

    /// <summary>Different effects add up, and one can be ended early.</summary>
    [Test]
    public async Task EndsEarlyAsync()
    {
        await this._npc.MagicEffectList.AddEffectAsync(Create(55, -20)).ConfigureAwait(false);
        await this._npc.MagicEffectList.AddEffectAsync(Create(56, -5)).ConfigureAwait(false);
        Assert.That(this.Defense, Is.EqualTo(75));
        Assert.That(await this._npc.MagicEffectList.RemoveEffectAsync(55).ConfigureAwait(false), Is.True);
        Assert.That(await this._npc.MagicEffectList.RemoveEffectAsync(55).ConfigureAwait(false), Is.False);
        Assert.That(this.Defense, Is.EqualTo(95));
        Assert.That(() => this._clock.RunningDelays, Is.EqualTo(1).After(3000, 5));
    }

    /// <summary>An effect which observers don't get to know isn't shown to them.</summary>
    [Test]
    public async Task SecretEffectAsync()
    {
        var effect = Create(55, -20);
        effect.Definition.InformObservers = false;
        await this._npc.MagicEffectList.AddEffectAsync(effect).ConfigureAwait(false);
        await this._npc.MagicEffectList.AddEffectAsync(Create(56, 0)).ConfigureAwait(false);
        await this._npc.MagicEffectList.RemoveEffectAsync(55).ConfigureAwait(false);
        Assert.That(this._npc.MagicEffectList.VisibleEffects.Select(x => x.Id), Is.EqualTo(new[] { 56 }));
        Assert.That(await this.TakeLogAsync().ConfigureAwait(false), Is.EqualTo(new[] { $"effect 56 on {this._npc.Id}" }));
    }

    /// <summary>A death ends the effects which say so; a monster comes back without any.</summary>
    [Test]
    public async Task DeathAsync()
    {
        var staying = Create(56, -5);
        staying.Definition.StopByDeath = false;
        await this._npc.MagicEffectList.AddEffectAsync(Create(55, -20)).ConfigureAwait(false);
        await this._npc.MagicEffectList.AddEffectAsync(staying).ConfigureAwait(false);
        await this._npc.TakeHitAsync(DeadlyHit, TestCombatant.Player()).ConfigureAwait(false);
        Assert.That(this._npc.MagicEffectList.ActiveEffects, Is.EqualTo(new[] { staying }));
        this._clock.Advance(5000);
        Assert.That(() => this._npc.IsAlive, Is.True.After(3000, 5));
        Assert.That((this._npc.MagicEffectList.ActiveEffects.Count, this.Defense), Is.EqualTo((0, 100f)));
    }

    /// <summary>Only numbers from 0 to 255 are possible (gamelogic-core 6, quirk 7).</summary>
    [TestCase(-1)]
    [TestCase(256)]
    public void NumberOutOfRange(short number)
    {
        Assert.That(async () => await this._npc.MagicEffectList.AddEffectAsync(Create(number, -20)).ConfigureAwait(false), Throws.InstanceOf<ArgumentOutOfRangeException>());
        Assert.That((this.Defense, this._npc.HasEffect(number)), Is.EqualTo((100f, false)));
    }

    /// <summary>Poison hurts every three seconds, but not in the moment in which it ends.</summary>
    [TestCase(6, 90)]
    [TestCase(7, 81)]
    public async Task PoisonAsync(int seconds, int health)
    {
        var attacker = TestCombatant.Player(new() { { CombatAttribute.PoisonDamageMultiplier, 0.1f } });
        var poison = new PoisonMagicEffect(CreateDefinition(55), TimeSpan.FromSeconds(seconds), [], new LateDamage(this._clock), this._npc, attacker);
        await this._npc.MagicEffectList.AddEffectAsync(poison).ConfigureAwait(false);
        this._clock.Advance(3000);
        Assert.That(() => this._npc.CurrentHealth, Is.EqualTo(90).After(3000, 5));
        for (var i = 0; i < 6; i++)
        {
            await Task.Delay(10).ConfigureAwait(false);
            this._clock.Advance(1000);
        }

        Assert.That(() => this._npc.HasEffect(55), Is.False.After(3000, 5));
        Assert.That(this._npc.CurrentHealth, Is.EqualTo(health));
    }

    /// <summary>Poison which was healed doesn't hurt anymore.</summary>
    [Test]
    public async Task HealedPoisonAsync()
    {
        var attacker = TestCombatant.Player(new() { { CombatAttribute.PoisonDamageMultiplier, 0.1f } });
        await this._npc.MagicEffectList.AddEffectAsync(new PoisonMagicEffect(CreateDefinition(55), TimeSpan.FromSeconds(9), [], new LateDamage(this._clock), this._npc, attacker)).ConfigureAwait(false);
        await this._npc.MagicEffectList.RemoveEffectAsync(55).ConfigureAwait(false);
        Assert.That(() => this._clock.RunningDelays, Is.Zero.After(3000, 5));
        this._clock.Advance(3000);
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(this._npc.CurrentHealth, Is.EqualTo(100));
    }

    /// <summary>Bleeding hurts every second.</summary>
    [Test]
    public async Task BleedingAsync()
    {
        var bleeding = new BleedingMagicEffect(CreateDefinition(75), TimeSpan.FromSeconds(10), [], new LateDamage(this._clock), this._npc, TestCombatant.Player(), 7);
        await this._npc.MagicEffectList.AddEffectAsync(bleeding).ConfigureAwait(false);
        this._clock.Advance(1000);
        Assert.That(() => this._npc.CurrentHealth, Is.EqualTo(93).After(3000, 5));
    }

    /// <summary>An error of the work of an effect is logged. The effect stays until its time is over.</summary>
    [Test]
    public async Task ErrorAsync()
    {
        await this._npc.MagicEffectList.AddEffectAsync(new FailingEffect()).ConfigureAwait(false);
        Assert.That(() => this._logger.Errors.ToArray(), Has.One.InstanceOf<NotSupportedException>().After(3000, 5));
        Assert.That(this._npc.HasEffect(55), Is.True);
    }

    /// <summary>What was disposed takes no effects anymore, and nothing waits.</summary>
    [Test]
    public async Task DisposedAsync()
    {
        await this._npc.MagicEffectList.AddEffectAsync(Create(55, -20)).ConfigureAwait(false);
        this._npc.Dispose();
        await this._npc.MagicEffectList.AddEffectAsync(Create(56, -20)).ConfigureAwait(false);
        Assert.That(this._npc.MagicEffectList.ActiveEffects, Is.Empty);
        Assert.That(() => this._clock.RunningDelays, Is.Zero.After(3000, 5));
    }

    /// <summary>An effect without an end waits for nothing, and stays when the ones with an end are cleared.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EndlessAsync()
    {
        await this._npc.MagicEffectList.AddEffectAsync(Create(55, -20)).ConfigureAwait(false);
        var waiting = this._clock.RunningDelays;
        await this._npc.MagicEffectList.AddEffectAsync(new MagicEffect(CreateDefinition(56), System.Threading.Timeout.InfiniteTimeSpan, Create(56, -20).PowerUps)).ConfigureAwait(false);
        Assert.That(this._clock.RunningDelays, Is.EqualTo(waiting));
        await this._npc.MagicEffectList.ClearTimedEffectsAsync().ConfigureAwait(false);
        Assert.That((this._npc.MagicEffectList.ActiveEffects.Single().Id, this.Defense), Is.EqualTo(((short)56, 80f)));
        await this._npc.MagicEffectList.ClearAllEffectsAsync().ConfigureAwait(false);
        Assert.That((this._npc.MagicEffectList.ActiveEffects.Count, this.Defense), Is.EqualTo((0, 100f)));
    }

    /// <summary>A duration for which nobody can wait is refused, and nothing of the effect stays.</summary>
    /// <param name="milliseconds">The duration.</param>
    [TestCase(-2)]
    [TestCase(-5)]
    [TestCase(60L * 24 * 60 * 60 * 1000)]
    public void ImpossibleDuration(long milliseconds)
    {
        using var list = new MagicEffectsList(this._npc, this._npc.Attributes, SystemClock.Instance, this._logger);
        Assert.That(
            async () => await list.AddEffectAsync(new MagicEffect(CreateDefinition(55), TimeSpan.FromMilliseconds(milliseconds), Create(55, -20).PowerUps)).ConfigureAwait(false),
            Throws.InstanceOf<ArgumentOutOfRangeException>());
        Assert.That((this.Defense, list.ActiveEffects.Count, this._logger.Errors.Count), Is.EqualTo((100f, 0, 0)));
    }

    /// <summary>The dead take no effects. What outlasts the death ends at the return, unseen by those who never saw the monster.</summary>
    [Test]
    public async Task DeadTakesNoEffectsAsync()
    {
        var staying = Create(56, -5);
        staying.Definition.StopByDeath = false;
        await this._npc.MagicEffectList.AddEffectAsync(staying).ConfigureAwait(false);
        await this._npc.TakeHitAsync(DeadlyHit, TestCombatant.Player()).ConfigureAwait(false);
        await this._npc.MagicEffectList.AddEffectAsync(Create(55, -20)).ConfigureAwait(false);
        Assert.That(this._npc.HasEffect(55), Is.False);
        var visitor = new TestObserver { Position = new Point(10, 10) };
        await this._map.AddAsync(visitor).ConfigureAwait(false);
        await FlushAsync(visitor).ConfigureAwait(false);
        visitor.TakeLog();
        this._clock.Advance(5000);
        Assert.That(() => this._npc.IsAlive, Is.True.After(3000, 5));
        await Task.Delay(20).ConfigureAwait(false);
        await FlushAsync(visitor).ConfigureAwait(false);
        Assert.That(visitor.TakeLog(), Has.None.Contains("effect"));
        await this._npc.MagicEffectList.AddEffectAsync(Create(55, -20)).ConfigureAwait(false);
        Assert.That(this._npc.HasEffect(55), Is.True);
    }

    /// <summary>Nobody sees an effect on something which has already gone.</summary>
    [Test]
    public async Task EffectWhileLeavingAsync()
    {
        for (var round = 0; round < 1000; round++)
        {
            var id = this._npc.Id;
            await Task.WhenAll(
                Task.Run(() => this._npc.MagicEffectList.AddEffectAsync(Create(55, -1)).AsTask()),
                Task.Run(() => this._map.RemoveAsync(this._npc).AsTask())).ConfigureAwait(false);
            var log = await this.TakeLogAsync().ConfigureAwait(false);
            Assert.That(log[^1], Does.StartWith("out"), string.Join(" | ", log) + $" ({id})");
            await this._npc.MagicEffectList.ClearAllEffectsAsync().ConfigureAwait(false);
            await this._npc.SpawnAsync().ConfigureAwait(false);
            await this.TakeLogAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Whoever has an effect sees it, also a secret one.</summary>
    /// <param name="isSecret">Whether others don't get to know it.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task OwnerSeesItsEffectsAsync(bool isSecret)
    {
        var owner = new ObservingNpc(this._npc.SpawnArea, this._npc.Definition, this._map, this._clock);
        await owner.SpawnAsync().ConfigureAwait(false);
        await this.TakeLogAsync().ConfigureAwait(false);
        var effect = Create(55, -1);
        effect.Definition.InformObservers = !isSecret;
        await owner.MagicEffectList.AddEffectAsync(effect).ConfigureAwait(false);
        await FlushAsync(owner.Views).ConfigureAwait(false);
        Assert.That(() => owner.Views.TakeLog(), Is.EqualTo(new[] { $"effect 55 on {owner.Id}" }).After(1000, 100));
        Assert.That(await this.TakeLogAsync().ConfigureAwait(false), Has.Length.EqualTo(isSecret ? 0 : 1));
        owner.Dispose();
    }

    /// <summary>The number 255 is possible.</summary>
    [Test]
    public async Task HighestNumberAsync()
    {
        await this._npc.MagicEffectList.AddEffectAsync(Create(255, -20)).ConfigureAwait(false);
        Assert.That(this._npc.HasEffect(255), Is.True);
    }

    /// <summary>Whatever happens at the same time, in the end each value is as it was, and observers know the truth.</summary>
    [Test]
    public async Task ManyChangesAtTheSameTimeAsync()
    {
        for (var round = 0; round < 200; round++)
        {
            await Task.WhenAll(Enumerable.Range(0, 12).Select(i => Task.Run(async () =>
            {
                await this._npc.MagicEffectList.AddEffectAsync(Create((short)(i % 3), -1 - i)).ConfigureAwait(false);
                if (i % 4 == 0)
                {
                    await this._npc.MagicEffectList.RemoveEffectAsync((short)(i % 3)).ConfigureAwait(false);
                }
            }))).ConfigureAwait(false);
            var log = await this.TakeLogAsync().ConfigureAwait(false);
            var active = this._npc.MagicEffectList.ActiveEffects;
            Assert.That(this.Defense, Is.EqualTo(100 + active.Sum(x => ((TestEffect)x).Change)));
            for (var number = 0; number < 3; number++)
            {
                var last = log.Last(x => x.StartsWith($"effect {number} ", StringComparison.Ordinal));
                Assert.That(last.Contains(" on ", StringComparison.Ordinal), Is.EqualTo(this._npc.HasEffect((short)number)));
            }

            await this._npc.MagicEffectList.ClearAllEffectsAsync().ConfigureAwait(false);
            await this.TakeLogAsync().ConfigureAwait(false);
            Assert.That(this.Defense, Is.EqualTo(100));
            Assert.That(() => this._clock.RunningDelays, Is.Zero.After(3000, 1));
        }
    }

    private static Model.MagicEffectDefinition CreateDefinition(short number)
        => new() { Id = Guid.NewGuid(), Number = number, InformObservers = true, StopByDeath = true };

    private static TestEffect Create(short number, float defense) => new(CreateDefinition(number), defense);

    private static async Task FlushAsync(TestObserver observer) => await observer.InvokeViewPlugInAsync<IObjectMovedPlugIn>(_ => default).ConfigureAwait(false);

    private async Task<string[]> TakeLogAsync()
    {
        await this._observer.InvokeViewPlugInAsync<IObjectMovedPlugIn>(_ => default).ConfigureAwait(false);
        return this._observer.TakeLog();
    }

    /// <summary>An effect of ten seconds which changes the defense.</summary>
    private sealed class TestEffect(DataModel.Configuration.MagicEffectDefinition definition, float change)
        : MagicEffect(definition, TimeSpan.FromSeconds(10), [new(Stats.DefenseBase, new SimpleElement(change, AggregateType.AddRaw))])
    {
        public float Change { get; } = change;
    }

    private sealed class FailingEffect() : MagicEffect(CreateDefinition(55), TimeSpan.FromSeconds(10), [])
    {
        protected override Task WorkAsync(System.Threading.CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class TestNpc(DataModel.Configuration.MonsterSpawnArea area, DataModel.Configuration.MonsterDefinition definition, GameMap map, IClock clock)
        : AttackableNpcBase(area, definition, map, clock);

    private sealed class ObservingNpc(DataModel.Configuration.MonsterSpawnArea area, DataModel.Configuration.MonsterDefinition definition, GameMap map, IClock clock)
        : AttackableNpcBase(area, definition, map, clock), IWorldObserver
    {
        public TestObserver Views { get; } = new();

        public HNMO.Core.PlugIns.ICustomPlugInContainer<HNMO.Core.PlugIns.IViewPlugIn> ViewPlugIns => this.Views;
    }
}

// <copyright file="PlayerFightTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using System.Runtime.InteropServices;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.NPC;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests of hits on a player, its death, its return and its recovery.</summary>
[TestFixture]
internal class PlayerFightTests
{
    private PlayerWorld _world = null!;
    private Player _player = null!;
    private PlayerViews _views = null!;

    [SetUp]
    public void SetUp() => this._world = new();

    [TearDown]
    public async Task TearDownAsync()
    {
        if (this._player is not null)
        {
            await this._player.DisposeAsync().ConfigureAwait(false);
        }

        Assert.That(this._world.Logger.Errors, Is.Empty);
    }

    /// <summary>A hit takes health and shield. Both the player and the others see it.</summary>
    [Test]
    public async Task HitAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        var (_, others) = await this._world.EnterAsync(this._world.Character(103)).ConfigureAwait(false);
        this._views.TakeLog();
        await this._player.TakeHitAsync(Hit(20, 30), Attacker()).ConfigureAwait(false);
        Assert.That((this.Health, this.Shield), Is.EqualTo((80f, 20f)));
        Assert.That(() => this._views.TakeLog(), Is.EqualTo(new[] { "me hit 20+30" }).After(2000, 5));
        Assert.That(others.TakeLog(), Is.EqualTo(new[] { "other hit 20+30" }));
    }

    /// <summary>The views learn that a hit causes a hit shock.</summary>
    [Test]
    public async Task HitShockAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        this._views.TakeLog();
        await this._player.TakeHitAsync(Hit(20, 0) with { CausesHitShock = true }, Attacker()).ConfigureAwait(false);
        Assert.That(() => this._views.TakeLog(), Is.EqualTo(new[] { "me hit 20+0 shock" }).After(2000, 5));
    }

    /// <summary>What the shield can't take costs health. If that's much, the shield bursts.</summary>
    /// <param name="shieldDamage">The damage to a shield of 50.</param>
    /// <param name="health">The health which is left of 100.</param>
    /// <param name="bursts">Whether the burst is shown.</param>
    [TestCase(70u, 80f, false)]
    [TestCase(71u, 79f, true)]
    public async Task BrokenShieldAsync(uint shieldDamage, float health, bool bursts)
    {
        await this.EnterAsync().ConfigureAwait(false);
        await this._player.TakeHitAsync(Hit(0, shieldDamage), Attacker()).ConfigureAwait(false);
        Assert.That((this.Health, this.Shield), Is.EqualTo((health, 0f)));
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(this._views.TakeLog(), bursts ? Has.One.EqualTo("me ShieldBurst") : Has.None.EqualTo("me ShieldBurst"));
    }

    /// <summary>The soul barrier takes mana, which the client is told.</summary>
    [Test]
    public async Task ManaTollAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        await this._player.TakeHitAsync(new(new HitInfo(1, 0, DamageAttributes.Undefined, 15)), Attacker()).ConfigureAwait(false);
        Assert.That(this._player.Attributes![Stats.CurrentMana], Is.EqualTo(25));
        Assert.That(() => this._views.TakeLog(), Has.One.EqualTo("Current Mana 25").After(2000, 5));
    }

    /// <summary>None of many hits at the same time gets lost.</summary>
    [Test]
    public async Task ManyHitsAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        await Task.WhenAll(Enumerable.Range(0, 90).Select(_ => Task.Run(async () => await this._player.TakeHitAsync(Hit(1), Attacker()).ConfigureAwait(false)))).ConfigureAwait(false);
        Assert.That(this.Health, Is.EqualTo(10));
    }

    /// <summary>Whoever isn't on a map can't be hit.</summary>
    [Test]
    public async Task NotOnAMapAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        await this._player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20)).ConfigureAwait(false);
        await this._player.TakeHitAsync(Hit(20), Attacker()).ConfigureAwait(false);
        Assert.That(this.Health, Is.EqualTo(100));
    }

    /// <summary>A part of the damage comes back to the attacker, after half a second.</summary>
    [Test]
    public async Task ReflectsAsync()
    {
        this.SetBaseValue(Stats.DamageReflection, 0.5f);
        await this.EnterAsync().ConfigureAwait(false);
        var attacker = Attacker();
        await this._player.TakeHitAsync(Hit(20), attacker).ConfigureAwait(false);
        this._world.Clock.Advance(499);
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(attacker.Hits, Is.Empty);
        this._world.Clock.Advance(1);
        Assert.That(() => attacker.Hits, Has.Count.EqualTo(1).After(2000, 5));
        Assert.That((attacker.Hits[0].Hit.Hit.HealthDamage, attacker.Hits[0].Attacker), Is.EqualTo((10u, (ICombatant)this._player)));
    }

    /// <summary>Each hit wears off one random part of the armor.</summary>
    /// <param name="slot">The slot with the item.</param>
    /// <param name="durability">The durability after the hit.</param>
    [TestCase(4, 9.5)]
    [TestCase(5, 10)]
    public async Task ArmorWearsOffAsync(int slot, double durability)
    {
        this.SetBaseValue(Stats.DurabilityReductionFactor, 282);
        var random = new ScriptedRandomSource(4, 4);
        this._world.Random = random;
        var character = this.CreateCharacter();
        var item = ModelBuilder.Item(ModelBuilder.Definition(slot));
        (item.Durability, item.ItemSlot) = (10, (byte)slot);
        character.Inventory!.Items.Add(item);
        await this.EnterAsync(character).ConfigureAwait(false);
        await this._player.TakeHitAsync(Hit(1), Attacker()).ConfigureAwait(false);
        Assert.That(random.Draws, Is.EqualTo(new[] { "int 2..7" }));
        Assert.That(item.Durability, Is.EqualTo(durability).Within(1e-6));
        Assert.That(() => this._views.TakeLog(), slot == 4 ? Has.One.StartsWith("durability") : Has.None.StartsWith("durability").After(50));
        await this._player.TakeHitAsync(Hit(1), Attacker()).ConfigureAwait(false);
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(this._views.TakeLog(), Has.None.StartsWith("durability"));
    }

    /// <summary>The class of a character can have the values which the game gives as stats of its own. They work in the same way, and what was stored doesn't count.</summary>
    /// <param name="areStats">Whether they are stats.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ValuesOfTheGameAsync(bool areStats)
    {
        AttributeDefinition[] values = [Stats.IsInSafezone, Stats.NearbyPartyMemberCount, Stats.ShieldRecoveryHiatus, Stats.AmmunitionAmount];
        if (areStats)
        {
            this._world.StoredValues.AddRange(values.Select(x => (x, 9f)));
        }

        var character = this.CreateCharacter();
        var item = ModelBuilder.Item(ModelBuilder.Definition(1));
        item.Definition!.IsAmmunition = true;
        (item.Durability, item.ItemSlot) = (50, 1);
        character.Inventory!.Items.Add(item);
        await this.EnterAsync(character).ConfigureAwait(false);
        Assert.That(character.Attributes.Count(x => values.Contains(x.Definition)), Is.EqualTo(areStats ? 4 : 0));
        Assert.That(GetValues(), Is.EqualTo(new[] { this._player.IsInSafezone ? 1f : 0f, 0f, 0f, 50f }));

        this.Wait(3);
        Assert.That(GetValues()[2], Is.EqualTo(3).Within(0.01));
        await this._player.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
        Assert.That(GetValues()[3], Is.Zero);

        float[] GetValues() => [.. values.Select(x => this._player.Attributes![x])];
    }

    /// <summary>The durability never goes below 0.</summary>
    [Test]
    public async Task WornOutAsync()
    {
        this.SetBaseValue(Stats.DurabilityReductionFactor, 5640);
        this._world.Random = new ScriptedRandomSource(4);
        var character = this.CreateCharacter();
        var item = ModelBuilder.Item(ModelBuilder.Definition(4));
        (item.Durability, item.ItemSlot) = (3, 4);
        character.Inventory!.Items.Add(item);
        await this.EnterAsync(character).ConfigureAwait(false);
        await this._player.TakeHitAsync(Hit(1), Attacker()).ConfigureAwait(false);
        Assert.That(item.Durability, Is.Zero);
    }

    /// <summary>A deadly hit kills once. The dead don't walk, and they aren't hit or healed.</summary>
    [Test]
    public async Task DiesAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        var (_, others) = await this._world.EnterAsync(this._world.Character(103)).ConfigureAwait(false);
        this._views.TakeLog();
        var attacker = Attacker();
        await this._player.TakeHitAsync(Hit(500), attacker).ConfigureAwait(false);
        await this._player.TakeHitAsync(Hit(500), attacker).ConfigureAwait(false);
        this._player.Heal(10);
        Assert.That((this.Health, this._player.IsAlive), Is.EqualTo((0f, false)));
        Assert.That(this._player.LastDeath!.Killer, Is.EqualTo(attacker));
        Assert.That(() => this._player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Dead).After(2000, 5));
        Assert.That(others.TakeLog(), Is.EqualTo(new[] { "other hit 500+0", "other dead by nobody" }));
        Assert.That(this._views.TakeLog(), Is.EqualTo(new[] { "me hit 500+0", "me dead by nobody" }));
    }

    /// <summary>What is left of the health below 1 isn't enough to live.</summary>
    [Test]
    public async Task LessThanOneHealthAsync()
    {
        var character = this.CreateCharacter();
        character.Attributes.Single(x => x.Definition == Stats.CurrentHealth).Value = 5.5f;
        await this.EnterAsync(character).ConfigureAwait(false);
        await this._player.TakeHitAsync(Hit(5), Attacker()).ConfigureAwait(false);
        Assert.That(this._player.IsAlive, Is.False);
        Assert.That(this._player.LastDeath, Is.Not.Null);
    }

    /// <summary>After a while the player comes back at a gate of the safe map, healthy, and can be hit again.</summary>
    [Test]
    public async Task ReturnsAsync()
    {
        this._world.FirstMap.Definition.SafezoneMap = this._world.SecondMap.Definition;
        this._world.SecondMap.Definition.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = this._world.SecondMap.Definition, X1 = 90, X2 = 90, Y1 = 90, Y2 = 90 });
        this._world.SecondMap.Definition.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = this._world.SecondMap.Definition, X1 = 5, X2 = 5, Y1 = 6, Y2 = 6, IsSpawnGate = true });
        await this.EnterAsync().ConfigureAwait(false);
        var (_, others) = await this._world.EnterAsync(this._world.Character(103)).ConfigureAwait(false);
        await this.DieAsync().ConfigureAwait(false);
        Assert.That(others.TakeLog(), Has.Length.EqualTo(2));
        this._world.Clock.Advance(Player.ReturnDelay.TotalMilliseconds - 1);
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(this._player.IsAlive, Is.False);
        this._world.Clock.Advance(1);
        Assert.That(() => this._player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld).After(2000, 5));
        Assert.That((this._player.CurrentMap, this._player.Position), Is.EqualTo((this._world.SecondMap, new Point(5, 6))));
        Assert.That((this.Health, this.Shield, this._player.Attributes![Stats.CurrentMana], this._player.LastDeath), Is.EqualTo((100f, 60f, 80f, (DeathInformation?)null)));
        Assert.That(this._views.TakeLog(), Has.One.EqualTo("back 5/6"));
        Assert.That(others.TakeLog(), Is.EqualTo(new[] { "1 gone" }));
        await this._player.TakeHitAsync(Hit(20), Attacker()).ConfigureAwait(false);
        Assert.That(this.Health, Is.EqualTo(80));
    }

    /// <summary>Without a safe map and without a gate, the player comes back where it died.</summary>
    [Test]
    public async Task ReturnsWithoutAGateAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        await this.DieAsync().ConfigureAwait(false);
        this._world.Clock.Advance(Player.ReturnDelay.TotalMilliseconds);
        Assert.That(() => this._player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld).After(2000, 5));
        Assert.That((this._player.CurrentMap, this._player.Position, this.Health), Is.EqualTo((this._world.FirstMap, new Point(100, 100), 100f)));
    }

    /// <summary>An open dialog doesn't protect from the death. The vault is closed.</summary>
    [Test]
    public async Task DiesInADialogAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        await this._player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);
        this._player.OpenVault();
        await this.DieAsync().ConfigureAwait(false);
        Assert.That(this._player.Vault, Is.Null);
    }

    /// <summary>What was put aside comes back into the bag at the death.</summary>
    [Test]
    public async Task PutAsideItemsAtTheDeathAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        var item = ModelBuilder.Item(ModelBuilder.Definition());
        await this._player.TemporaryStorage!.AddItemAsync(0, item).ConfigureAwait(false);
        await this.DieAsync().ConfigureAwait(false);
        Assert.That(() => this._player.Inventory!.Items, Is.EqualTo(new[] { item }).After(2000, 5));
        Assert.That(this._player.TemporaryStorage.Items, Is.Empty);
    }

    /// <summary>Whoever leaves while dead comes back alive at the place where it would have returned.</summary>
    [Test]
    public async Task LeavesWhileDeadAsync()
    {
        this._world.FirstMap.Definition.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = this._world.FirstMap.Definition, X1 = 5, X2 = 5, Y1 = 6, Y2 = 6, IsSpawnGate = true });
        var character = this.CreateCharacter();
        await this.EnterAsync(character).ConfigureAwait(false);
        await this.DieAsync().ConfigureAwait(false);
        await this._player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That((character.PositionX, character.PositionY), Is.EqualTo(((byte)5, (byte)6)));
        Assert.That(character.Attributes.Single(x => x.Definition == Stats.CurrentHealth).Value, Is.EqualTo(100));
        this._world.Clock.Advance(Player.ReturnDelay.TotalMilliseconds);
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(this._player.CurrentMap, Is.Null);
    }

    /// <summary>A character which was stored without health comes into the world alive.</summary>
    /// <param name="health">The stored health. Less than one point isn't enough to live.</param>
    [TestCase(0)]
    [TestCase(0.5f)]
    public async Task StoredDeadAsync(float health)
    {
        var character = this.CreateCharacter();
        character.Attributes.Single(x => x.Definition == Stats.CurrentHealth).Value = health;
        await this.EnterAsync(character).ConfigureAwait(false);
        Assert.That((this.Health, this._player.IsAlive), Is.EqualTo((100f, true)));
    }

    /// <summary>A client which hangs doesn't keep somebody else from the death and the return.</summary>
    [Test]
    public async Task HangingObserverAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        var (_, others) = await this._world.EnterAsync(this._world.Character(103)).ConfigureAwait(false);
        var hanging = new TaskCompletionSource();
        others.OnHit = () => new(hanging.Task);
        _ = this._player.TakeHitAsync(Hit(500), Attacker()).AsTask();
        Assert.That(() => this._player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Dead).After(2000, 5));
        this._world.Clock.Advance(Player.ReturnDelay.TotalMilliseconds);
        Assert.That(() => this._player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld).After(2000, 5));
        hanging.SetResult();
    }

    /// <summary>If the safe map can't be made, the player comes back where it died.</summary>
    [Test]
    public async Task SafeMapFailsAsync()
    {
        this._world.FirstMap.Definition.SafezoneMap = this._world.SecondMap.Definition;
        await this.EnterAsync().ConfigureAwait(false);
        await this.DieAsync().ConfigureAwait(false);
        this._world.BeforeMap = () => throw new InvalidOperationException("Test");
        this._world.Clock.Advance(Player.ReturnDelay.TotalMilliseconds);
        Assert.That(() => this._player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld).After(2000, 5));
        Assert.That((this._player.CurrentMap, this.Health), Is.EqualTo((this._world.FirstMap, 100f)));
        Assert.That(this._world.Logger.Errors, Has.One.InstanceOf<InvalidOperationException>());
        this._world.Logger.Errors.Clear();
    }

    /// <summary>Two players who kill each other, each while its own data is being changed, don't wait for each other.</summary>
    [Test]
    public async Task KillEachOtherAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        var (other, _) = await this._world.EnterAsync(this.CreateCharacter(103)).ConfigureAwait(false);
        await Task.WhenAll(KillAsync(this._player, other), KillAsync(other, this._player)).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(() => (this._player.PlayerState.CurrentState, other.PlayerState.CurrentState), Is.EqualTo((PlayerState.Dead, PlayerState.Dead)).After(2000, 5));

        static async Task KillAsync(Player killer, Player killed) => await killer.RunPersistenceExclusiveAsync(async () =>
        {
            await Task.Delay(20).ConfigureAwait(false);
            await killed.TakeHitAsync(Hit(500), killer).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    /// <summary>Whoever has left the world stays at the selection of the characters, even if a deadly hit came just before.</summary>
    [Test]
    public async Task LeavesAtTheDeathAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        this._views.OnHit = null;
        await this._player.RunPersistenceExclusiveAsync(async () =>
        {
            await this._player.TakeHitAsync(Hit(500), Attacker()).ConfigureAwait(false);
            Assert.That(() => this._player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Dead).After(2000, 5));
            await this._player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
            await this._player.RemoveFromGameAsync().ConfigureAwait(false);
            await this._player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        }).ConfigureAwait(false);
        this._world.Clock.Advance(Player.ReturnDelay.TotalMilliseconds);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That((this._player.PlayerState.CurrentState, this._player.CurrentMap), Is.EqualTo((PlayerState.CharacterSelection, (GameMap?)null)));
    }

    /// <summary>If something brings the dead to another map, for example the end of an event, they live again, and the return is over.</summary>
    [Test]
    public async Task WarpOfTheDeadAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        await this.DieAsync().ConfigureAwait(false);
        Assert.That(await this._player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20)).ConfigureAwait(false), Is.True);
        this._world.Clock.Advance(Player.ReturnDelay.TotalMilliseconds);
        await this._player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That((this._player.CurrentMap, this._player.Position, this._player.IsAlive), Is.EqualTo((this._world.SecondMap, new Point(20, 20), true)));
    }

    /// <summary>Effects change the attributes of the player. The death ends those which don't outlast it.</summary>
    [Test]
    public async Task EffectsAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        await this._player.MagicEffectList.AddEffectAsync(Effect(7, true)).ConfigureAwait(false);
        await this._player.MagicEffectList.AddEffectAsync(Effect(8, false)).ConfigureAwait(false);
        Assert.That((this._player.HasEffect(7), this._player.Attributes![Stats.DefenseBase]), Is.EqualTo((true, 10f)));
        await this.DieAsync().ConfigureAwait(false);
        Assert.That(() => this._player.MagicEffectList.ActiveEffects.Select(x => x.Id), Is.EqualTo(new[] { 8 }).After(2000, 5));
    }

    /// <summary>Plug-ins hear of each hit, and once of the death.</summary>
    [Test]
    public async Task PlugInsAsync()
    {
        var plugIn = new FightPlugIn();
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IAttackableGotHitPlugIn>(plugIn);
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IAttackableGotKilledPlugIn>(plugIn);
        await this.EnterAsync().ConfigureAwait(false);
        await this._player.TakeHitAsync(Hit(20), Attacker()).ConfigureAwait(false);
        await this.DieAsync().ConfigureAwait(false);
        Assert.That(() => plugIn.Log, Is.EqualTo(new[] { "hit 20", "hit 500", "killed" }).After(2000, 5));
    }

    /// <summary>Over time the values recover, up to their maximum. Only what changed is shown.</summary>
    [Test]
    public async Task RecoversAsync()
    {
        this.SetBaseValue(Stats.ManaRecoveryMultiplier, 0.1f);
        this.SetBaseValue(Stats.HealthRecoveryAbsolute, 7);
        await this.EnterAsync().ConfigureAwait(false);
        await this._player.TakeHitAsync(Hit(30), Attacker()).ConfigureAwait(false);
        Assert.That(() => this._views.TakeLog(), Is.Not.Empty.After(2000, 5));
        this._world.Clock.Advance(3000);
        await this._player.RegenerateAsync().ConfigureAwait(false);
        Assert.That((this._player.Attributes![Stats.CurrentMana], this.Health, this.Shield), Is.EqualTo((48f, 73f, 50f)));
        Assert.That(() => this._views.TakeLog(), Is.EqualTo(new[] { "Current Mana 48", "Current Health 73" }).After(2000, 5));
        this._world.Clock.Advance(300000);
        await this._player.RegenerateAsync().ConfigureAwait(false);
        Assert.That((this._player.Attributes![Stats.CurrentMana], this.Health), Is.EqualTo((80f, 100f)));
    }

    /// <summary>The recovery also runs for the dead, but they stay dead.</summary>
    [Test]
    public async Task RecoveryOfTheDeadAsync()
    {
        this.SetBaseValue(Stats.HealthRecoveryAbsolute, 70);
        await this.EnterAsync().ConfigureAwait(false);
        await this.DieAsync().ConfigureAwait(false);
        this._world.Clock.Advance(1000);
        await this._player.RegenerateAsync().ConfigureAwait(false);
        Assert.That((this.Health, this._player.IsAlive), Is.EqualTo((10f, false)));
    }

    /// <summary>The shield recovers in a safezone, after ten seconds without a disturbance. A walk outside begins the time anew.</summary>
    [Test]
    public async Task ShieldRecoversAsync()
    {
        this.SetBaseValue(Stats.ShieldRecoveryAbsolute, 1);
        this._world.Class.AttributeCombinations.Add(new Model.AttributeRelationship(ModelBuilder.Stored(Stats.IsShieldRecoveryActive), 1, ModelBuilder.Stored(Stats.IsInSafezone)) { Id = Guid.NewGuid() });
        await this.EnterAsync().ConfigureAwait(false);
        this.Wait(12);
        Assert.That(this._player.Attributes![Stats.ShieldRecoveryHiatus], Is.EqualTo(12));
        await this._player.MoveAsync(new Point(5, 100)).ConfigureAwait(false);
        Assert.That((this._player.Attributes[Stats.ShieldRecoveryHiatus], this._player.Attributes[Stats.IsInSafezone]), Is.EqualTo((0f, 1f)));
        this.Wait(9);
        await this._player.RegenerateAsync().ConfigureAwait(false);
        Assert.That(this.Shield, Is.EqualTo(50));
        this.Wait(1);
        await this._player.RegenerateAsync().ConfigureAwait(false);
        Assert.That(this.Shield, Is.EqualTo(51));
        await this._player.MoveAsync(new Point(6, 100)).ConfigureAwait(false);
        Assert.That(this._player.Attributes[Stats.ShieldRecoveryHiatus], Is.EqualTo(10));
        await this._player.TakeHitAsync(Hit(0, 1), TestCombatant.Player()).ConfigureAwait(false);
        Assert.That(this._player.Attributes[Stats.ShieldRecoveryHiatus], Is.Zero);
    }

    /// <summary>An own hit doesn't disturb the recovery of the shield.</summary>
    [Test]
    public async Task OwnHitAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        this.Wait(5);
        await this._player.TakeHitAsync(Hit(0, 1), this._player).ConfigureAwait(false);
        Assert.That(this._player.Attributes![Stats.ShieldRecoveryHiatus], Is.EqualTo(5));
    }

    /// <summary>A walk into a safezone is noticed with the step.</summary>
    [Test]
    public async Task WalksIntoASafezoneAsync()
    {
        await this.EnterAsync(this.CreateCharacter(10)).ConfigureAwait(false);
        Assert.That((this._player.IsInSafezone, this._player.Attributes![Stats.IsInSafezone]), Is.EqualTo((false, 0f)));
        await this._player.WalkToAsync(new Point(9, 100), new[] { new WalkingStep(new Point(10, 100), new Point(9, 100), Direction.West) }).ConfigureAwait(false);
        this._world.Clock.Advance(2000);
        Assert.That(() => this._player.IsInSafezone, Is.True.After(2000, 5));
        Assert.That(this._player.Attributes[Stats.IsInSafezone], Is.EqualTo(1));
    }

    /// <summary>In the classic realm nobody has a shield.</summary>
    [Test]
    public async Task ClassicAsync()
    {
        this._world.Realm = RealmKind.Classic;
        await this.EnterAsync().ConfigureAwait(false);
        await this._player.TakeHitAsync(Hit(10, 5), Attacker()).ConfigureAwait(false);
        Assert.That((this.Health, this.Shield), Is.EqualTo((85f, 50f)));
        Assert.That(((ICombatant)this._player).Attributes[CombatAttribute.CurrentShield], Is.Zero);
    }

    /// <summary>In Season 9 the spell of protection keeps the health, and a burn takes a part of the shield.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="health">The health after the hit.</param>
    [TestCase(RealmKind.SeasonSix, 80f)]
    [TestCase(RealmKind.SeasonNine, 100f)]
    public async Task ProtectionAsync(RealmKind realm, float health)
    {
        this._world.Realm = realm;
        await this.EnterAsync().ConfigureAwait(false);
        await this._player.MagicEffectList.AddEffectAsync(Effect(0x22, true)).ConfigureAwait(false);
        await this._player.TakeHitAsync(Hit(20, 1), Attacker()).ConfigureAwait(false);
        Assert.That((this.Health, this.Shield), Is.EqualTo((health, 49f)));
        this._player.BurnShield(10);
        Assert.That(this.Shield, Is.EqualTo(44));
        Assert.That(() => this._views.TakeLog(), Has.One.EqualTo("Current Shield 44").After(2000, 5));
    }

    /// <summary>A heal goes up to the maximum and is shown.</summary>
    [Test]
    public async Task HealsAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        await this._player.TakeHitAsync(Hit(30), Attacker()).ConfigureAwait(false);
        this._player.Heal(10);
        Assert.That(this.Health, Is.EqualTo(80));
        this._player.Heal(uint.MaxValue);
        Assert.That(this.Health, Is.EqualTo(100));
        Assert.That(() => this._views.TakeLog(), Is.EqualTo(new[] { "me hit 30+0", "Current Health 80", "Current Health 100" }).After(2000, 5));
    }

    /// <summary>A heal doesn't take health which is above the maximum.</summary>
    [Test]
    public async Task HealAboveTheMaximumAsync()
    {
        var character = this.CreateCharacter();
        character.Attributes.Single(a => a.Definition == Stats.CurrentHealth).Value = 120;
        await this.EnterAsync(character).ConfigureAwait(false);
        this._player.Heal(5);
        Assert.That(this.Health, Is.EqualTo(120));
    }

    /// <summary>An item without durability doesn't protect anymore.</summary>
    [Test]
    public async Task BrokenArmorAsync()
    {
        this.SetBaseValue(Stats.DurabilityReductionFactor, 564);
        var character = this.CreateCharacter();
        for (byte slot = EquipmentSlots.HelmSlot; slot <= EquipmentSlots.BootsSlot; slot++)
        {
            var definition = ModelBuilder.Definition(slot);
            definition.BasePowerUpAttributes.Add(ModelBuilder.BaseValue(Stats.HealthRecoveryAbsolute, 3));
            var item = ModelBuilder.Item(definition);
            item.ItemSlot = slot;
            item.Durability = 1;
            character.Inventory!.Items.Add(item);
        }

        await this.EnterAsync(character).ConfigureAwait(false);
        Assert.That(this._player.Attributes![Stats.HealthRecoveryAbsolute], Is.EqualTo(15));
        await this._player.TakeHitAsync(Hit(1), Attacker()).ConfigureAwait(false);
        Assert.That(this._player.Attributes[Stats.HealthRecoveryAbsolute], Is.EqualTo(12));
    }

    /// <summary>Who leaves the world leaves no running effect behind.</summary>
    [Test]
    public async Task LeavesWithAnEffectAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        await this._player.MagicEffectList.AddEffectAsync(Effect(3, false)).ConfigureAwait(false);
        Assert.That(this._world.Clock.RunningDelays, Is.EqualTo(1));
        await this._player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That(() => this._world.Clock.RunningDelays, Is.Zero.After(2000, 5));
    }

    /// <summary>Who was brought back and dies again returns after the time of the second death.</summary>
    [Test]
    public async Task DiesAgainAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        await this.DieAsync().ConfigureAwait(false);
        this._world.Clock.Advance(2000);
        await this._player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20)).ConfigureAwait(false);
        await this._player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await this.DieAsync().ConfigureAwait(false);
        this._world.Clock.Advance(Player.ReturnDelay.TotalMilliseconds - 1);
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That(this._player.IsAlive, Is.False);
        this._world.Clock.Advance(1);
        Assert.That(() => this._player.IsAlive, Is.True.After(2000, 5));
    }

    /// <summary>Whoever arrives in a safezone is safe at once.</summary>
    [Test]
    public async Task ArrivesInASafezoneAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        Assert.That(this._player.Attributes![Stats.IsInSafezone], Is.Zero);
        await this._player.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 5, 5, 5, 5)).ConfigureAwait(false);
        await this._player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(this._player.Attributes[Stats.IsInSafezone], Is.EqualTo(1));
    }

    /// <summary>The dead stay where they are, whatever their client asks for.</summary>
    [Test]
    public async Task DeadDoNotMoveAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        await this.WalkAsync().ConfigureAwait(false);
        Assert.That(() => (int)this._player.Position.X, Is.EqualTo(101).After(2000, 5));
        await this.DieAsync().ConfigureAwait(false);
        await this.WalkAsync().ConfigureAwait(false);
        await this._player.StopWalkAtAsync(new(102, 100)).ConfigureAwait(false);
        await this._player.MoveByClientRequestAsync(new(103, 100)).ConfigureAwait(false);
        Assert.That((this._player.Position, this._player.IsWalking), Is.EqualTo((new Point(101, 100), false)));
    }

    /// <summary>The death ends a walk at once, and not at its next step.</summary>
    [Test]
    public async Task DeathEndsTheWalkAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        await this.WalkAsync().ConfigureAwait(false);
        Assert.That(this._player.IsWalking, Is.True);
        await this._player.TakeHitAsync(Hit(500), Attacker()).ConfigureAwait(false);
        Assert.That(this._player.IsWalking, Is.False);
    }

    /// <summary>After a deadly hit no step follows, whenever it comes.</summary>
    [Test]
    public async Task NoStepAfterTheDeathAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        for (var i = 0; i < 300; i++)
        {
            await this._player.MoveAsync(new(100, 100)).ConfigureAwait(false);
            await this.WalkAsync().ConfigureAwait(false);
            var stepping = Task.Run(() => this._world.Clock.Advance(1000));
            Thread.SpinWait(i * 20);
            var hit = this._player.TakeHitAsync(Hit(500), Attacker()).AsTask();
            var position = this._player.LastDeath?.Position;
            await Task.WhenAll(stepping, hit).ConfigureAwait(false);
            await Task.Delay(1).ConfigureAwait(false);
            Assert.That(this._player.Position, Is.EqualTo(position), $"Round {i}");
            await this._player.WarpToAsync(PlayerWorld.Gate(this._world.FirstMap, 100, 100, 100, 100)).ConfigureAwait(false);
            await this._player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Plug-ins hear of the death after they are done with the hit.</summary>
    [Test]
    public async Task SlowHitPlugInAsync()
    {
        var goOn = new TaskCompletionSource();
        var plugIn = new FightPlugIn { OnHit = () => new(goOn.Task) };
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IAttackableGotHitPlugIn>(plugIn);
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IAttackableGotKilledPlugIn>(plugIn);
        await this.EnterAsync().ConfigureAwait(false);
        var hit = this._player.TakeHitAsync(Hit(500), Attacker()).AsTask();
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(plugIn.Log, Is.EqualTo(new[] { "hit 500" }));
        goOn.SetResult();
        await hit.ConfigureAwait(false);
        Assert.That(() => plugIn.Log, Is.EqualTo(new[] { "hit 500", "killed" }).After(2000, 5));
    }

    /// <summary>The time until the return counts from the death, even if what follows the death takes a while.</summary>
    [Test]
    public async Task ReturnTimeAsync()
    {
        var goOn = new TaskCompletionSource();
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IAttackableGotHitPlugIn>(new FightPlugIn { OnHit = () => new(goOn.Task) });
        await this.EnterAsync().ConfigureAwait(false);
        var hit = this._player.TakeHitAsync(Hit(500), Attacker()).AsTask();
        this._world.Clock.Advance(Player.ReturnDelay.TotalMilliseconds);
        await Task.Delay(30).ConfigureAwait(false);
        Assert.That(this._player.IsAlive, Is.False);
        goOn.SetResult();
        await hit.ConfigureAwait(false);
        Assert.That(() => this._player.IsAlive, Is.True.After(2000, 5));
    }

    /// <summary>Hits, healing and recovery at the same time don't lose anything.</summary>
    [Test]
    public async Task ManyChangesOfHealthAsync()
    {
        this.SetBaseValue(Stats.MaximumHealth, 1_000_000);
        var character = this.CreateCharacter();
        character.Attributes.Single(a => a.Definition == Stats.CurrentHealth).Value = 500_000;
        await this.EnterAsync(character).ConfigureAwait(false);
        await Task.WhenAll(Enumerable.Range(0, 4).Select(x => Task.Run(async () =>
        {
            for (var i = 0; i < 1000; i++)
            {
                if (x % 2 == 0)
                {
                    await this._player.TakeHitAsync(Hit(3), Attacker()).ConfigureAwait(false);
                }
                else
                {
                    this._player.Heal(5);
                }
            }
        }))).ConfigureAwait(false);
        Assert.That(this.Health, Is.EqualTo(504_000));
    }

    /// <summary>The dead lose no shield.</summary>
    [Test]
    public async Task ShieldOfTheDeadAsync()
    {
        await this.EnterAsync().ConfigureAwait(false);
        await this.DieAsync().ConfigureAwait(false);
        var shield = this.Shield;
        this._player.BurnShield(50);
        Assert.That((this.Shield, shield > 0), Is.EqualTo((shield, true)));
    }

    /// <summary>The ability recovers by its own settings in three seconds, and the health in five instead of seven while resting.</summary>
    /// <param name="isResting">Whether the player rests.</param>
    /// <param name="health">The recovered health after one second.</param>
    [TestCase(false, 10)]
    [TestCase(true, 14)]
    public async Task RecoversWhileRestingAsync(bool isResting, float health)
    {
        this.SetBaseValue(Stats.MaximumAbility, 1000);
        this.SetBaseValue(Stats.AbilityRecoveryAbsolute, 9);
        this.SetBaseValue(Stats.HealthRecoveryAbsolute, 70);
        this.SetBaseValue(Stats.IsResting, isResting ? 1 : 0);
        await this.EnterAsync().ConfigureAwait(false);
        await this._player.TakeHitAsync(Hit(50), Attacker()).ConfigureAwait(false);
        this._world.Clock.Advance(1000);
        await this._player.RegenerateAsync().ConfigureAwait(false);
        Assert.That(this._player.Attributes![Stats.CurrentAbility], Is.EqualTo(3).Within(0.01));
        Assert.That(this.Health, Is.EqualTo(50 + health).Within(0.01));
    }

    /// <summary>Less than one point of health isn't enough to live.</summary>
    [Test]
    public async Task FractionOfHealthAsync()
    {
        var character = this.CreateCharacter();
        character.Attributes.Single(a => a.Definition == Stats.CurrentHealth).Value = 50.5f;
        await this.EnterAsync(character).ConfigureAwait(false);
        await this._player.TakeHitAsync(Hit(50), Attacker()).ConfigureAwait(false);
        Assert.That((this._player.IsAlive, this.Health), Is.EqualTo((false, 0f)));
    }

    /// <summary>From the first stage of a player killer on, guards attack.</summary>
    /// <param name="state">The state.</param>
    /// <param name="isOutlaw">Whether it's an outlaw.</param>
    [TestCase(HeroState.Normal, false)]
    [TestCase(HeroState.PlayerKillWarning, false)]
    [TestCase(HeroState.PlayerKiller1stStage, true)]
    [TestCase(HeroState.PlayerKiller2ndStage, true)]
    public async Task OutlawAsync(HeroState state, bool isOutlaw)
    {
        var character = this.CreateCharacter();
        character.State = state;
        await this.EnterAsync(character).ConfigureAwait(false);
        Assert.That(this._player.IsOutlaw, Is.EqualTo(isOutlaw));
    }

    private static HitResult Hit(uint health, uint shield = 0) => new(new HitInfo(health, shield, DamageAttributes.Undefined));

    private static TestCombatant Attacker() => TestCombatant.Monster();

    private static MagicEffect Effect(short number, bool stopsByDeath)
        => new(new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = number, StopByDeath = stopsByDeath }, TimeSpan.FromMinutes(5), [new(Stats.DefenseBase, new SimpleElement(5))]);

    private float Health => this._player.Attributes![Stats.CurrentHealth];

    private float Shield => this._player.Attributes![Stats.CurrentShield];

    private Model.Character CreateCharacter(byte x = 100)
    {
        var result = this._world.Character(x);
        result.Attributes.Single(a => a.Definition == Stats.CurrentHealth).Value = 100;
        foreach (var (attribute, value) in new[] { (Stats.CurrentShield, 50f), (Stats.CurrentMana, 40f), (Stats.CurrentAbility, 0f) })
        {
            result.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(attribute), value) { Id = Guid.NewGuid() });
        }

        this.SetBaseValue(Stats.MaximumHealth, 100);
        this.SetBaseValue(Stats.MaximumShield, 60);
        this.SetBaseValue(Stats.MaximumMana, 80);
        this.SetBaseValue(Stats.OverShieldBurstDamageRatio, 0.2f);
        return result;
    }

    private void SetBaseValue(AttributeDefinition attribute, float value)
        => this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(value, ModelBuilder.Stored(attribute)) { Id = Guid.NewGuid() });

    private async Task EnterAsync(Model.Character? character = null)
        => (this._player, this._views) = await this._world.EnterAsync(character ?? this.CreateCharacter()).ConfigureAwait(false);

    private ValueTask WalkAsync()
        => this._player.WalkToAsync(new(105, 100), Enumerable.Range(100, 5).Select(x => new WalkingStep(new((byte)x, 100), new((byte)(x + 1), 100), Direction.East)).ToArray());

    private async Task DieAsync()
    {
        await this._player.TakeHitAsync(Hit(500), Attacker()).ConfigureAwait(false);
        Assert.That(() => this._player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Dead).After(2000, 5));
    }

    private void Wait(int seconds)
    {
        for (var i = 0; i < seconds; i++)
        {
            this._world.Clock.Advance(1000);
            this._player.UpdateShieldRecovery();
        }
    }

    [Guid("0B9D6D36-5B0E-4B43-9B0C-5E7B1C3F2A10")]
    private sealed class FightPlugIn : IAttackableGotHitPlugIn, IAttackableGotKilledPlugIn
    {
        public List<string> Log { get; } = [];

        public Func<ValueTask>? OnHit { get; init; }

        public ValueTask AttackableGotHitAsync(IAttackable attackable, ICombatant attacker, HitInfo hitInfo)
        {
            this.Log.Add($"hit {hitInfo.HealthDamage}");
            return this.OnHit?.Invoke() ?? default;
        }

        public ValueTask AttackableGotKilledAsync(IAttackable killed, ICombatant killer)
        {
            this.Log.Add("killed");
            return default;
        }
    }
}

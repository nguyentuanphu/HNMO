// <copyright file="RavenTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Pet;

using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Combat;
using HNMO.GameLogic.Items;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Pet;
using HNMO.GameLogic.PlayerActions.Duel;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.Skills;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the dark raven of a dark lord at 100/100. The raven has level 10, its owner 400 leadership.</summary>
[TestFixture]
internal sealed class RavenTests : SkillUseTestBase
{
    private const double Delay = 1140;
    private readonly SetPetBehaviourRequestAction _order = new();
    private Rolls _rolls = null!;
    private Model.Item _raven = null!;

    /// <summary>Gives the player a raven.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpRavenAsync()
    {
        this._rolls = new() { Value = 0.5 };
        this.World.Random = this._rolls;
        this.World.Class.Number = 16;
        await this.Player.DisposeAsync().ConfigureAwait(false);
        (this.Player, this.Views) = await this.EnterAsync("A", 100, 100).ConfigureAwait(false);
        this.Add(Stats.TotalLeadership, 400);
        this._raven = ModelBuilder.Item(this.RavenKind());
        (this._raven.Level, this._raven.Durability) = (10, 255);
        Assert.That(await this.Player.Inventory!.AddItemAsync(EquipmentSlots.RightHandSlot, this._raven).ConfigureAwait(false), Is.True);
        await this.MoveAsync().ConfigureAwait(false);
        this.Views.TakeLog();
    }

    /// <summary>PET-RAVEN-STAT-01 and 02.</summary>
    /// <param name="level">The level of the raven.</param>
    /// <param name="leadership">The leadership of the owner.</param>
    /// <param name="rise">The rise of the scepter.</param>
    /// <param name="damage">The least and the most damage.</param>
    /// <param name="speed">The attack speed.</param>
    /// <param name="delay">The time between two attacks.</param>
    /// <param name="rate">The attack rate.</param>
    [TestCase(10, 400, 0, new[] { 380f, 450f }, 36f, 1140, 1010.6666870117188)]
    [TestCase(50, 1000, 52, new[] { 1603.5999755859375f, 1824f }, 80f, 700, 1053.3333740234375)]
    [TestCase(0, 407, 0, new[] { 230f, 301f }, 28f, 1220, 1000)]
    public void Strength(int level, int leadership, int rise, float[] damage, float speed, int delay, double rate)
    {
        var raven = Create((Stats.RavenLevel, level), (Stats.TotalLeadership, leadership), (Stats.ScepterRise, rise));
        Assert.That(new[] { raven[CombatAttribute.MinimumPhysBaseDmg], raven[CombatAttribute.MaximumPhysBaseDmg] }, Is.EqualTo(damage));
        Assert.That((raven.AttackSpeed, raven.AttackDelay.TotalMilliseconds), Is.EqualTo((speed, (double)delay)));
        Assert.That(((double)raven[CombatAttribute.AttackRatePvm], (double)raven[CombatAttribute.AttackRatePvp]), Is.EqualTo((rate, rate)));
        Assert.That((double)raven[CombatAttribute.CriticalDamageChance], Is.EqualTo(0.30000001192092896));
    }

    /// <summary>What the owner adds to its raven.</summary>
    [Test]
    public void Bonuses()
    {
        var raven = Create(
            (Stats.RavenAttackSpeed, 200),
            (Stats.RavenCriticalDamageChance, 0.25f),
            (Stats.RavenExcDamageChance, 0.75f),
            (Stats.RavenDoubleDamageChance, 0.1f),
            (Stats.RavenDefenseIgnoreChance, 0.2f),
            (Stats.RavenBonusDamage, 7),
            (Stats.Level, 300),
            (Stats.TotalLevel, 350),
            (Stats.CriticalDamageBonus, 99));
        Assert.That((raven.AttackSpeed, raven.AttackDelay.TotalMilliseconds), Is.EqualTo((220f, 100d)));
        Assert.That(
            new[] { CombatAttribute.CriticalDamageChance, CombatAttribute.ExcellentDamageChance, CombatAttribute.DoubleDamageChance, CombatAttribute.DefenseIgnoreChance }.Select(x => raven[x]),
            Is.EqualTo(new[] { 0.55f, 0.5f, 0.1f, 0.2f }).Within(1e-6));
        Assert.That(
            new[] { CombatAttribute.RavenBonusDamage, CombatAttribute.Level, CombatAttribute.TotalLevel, CombatAttribute.AttackDamageIncrease, CombatAttribute.SkillMultiplier, CombatAttribute.CriticalDamageBonus }.Select(x => raven[x]),
            Is.EqualTo(new[] { 7f, 300f, 350f, 1f, 1f, 0f }));
    }

    /// <summary>PET-RAVEN-DUR-02 and 03: a raven which is used up loses a tenth of its experience, but no level.</summary>
    /// <param name="level">The level.</param>
    /// <param name="experience">The experience before.</param>
    /// <param name="expected">The experience after it.</param>
    /// <returns>The task.</returns>
    [TestCase(10, 2_500_000, 2_250_000)]
    [TestCase(10, 2_100_000, 2_000_000)]
    [TestCase(0, 500, -1)]
    public async Task UsedUpAsync(int level, int experience, int expected)
    {
        var monster = await this.SpawnAsync(103, 100).ConfigureAwait(false);
        (this._raven.Level, this._raven.PetExperience, this._raven.Durability) = ((byte)level, experience, 0.0001);
        await this.OrderAsync(PetBehaviour.AttackRandom).ConfigureAwait(false);
        await this.PassAsync().ConfigureAwait(false);
        Assert.That((Lost(monster) > 0, this._raven.Durability, this._raven.PetExperience), Is.EqualTo((true, 0d, expected)));
        this.Views.TakeLog();
        await this.PassAsync(false).ConfigureAwait(false);
        Assert.That(this.TakeOrders(), Is.EqualTo(new[] { "raven Idle -" }));
        Assert.That((this.Player.PetCommandManager!.Behaviour, this._raven.PetExperience), Is.EqualTo((PetBehaviour.Idle, expected)));
        await this.OrderAsync(PetBehaviour.AttackRandom).ConfigureAwait(false);
        Assert.That((this.Player.PetCommandManager.Behaviour, this.TakeOrders().Length), Is.EqualTo((PetBehaviour.Idle, 0)));
        this._raven.Durability = 1;
        await this.OrderAsync(PetBehaviour.AttackRandom).ConfigureAwait(false);
        Assert.That(this.Player.PetCommandManager.Behaviour, Is.EqualTo(PetBehaviour.AttackRandom));
    }

    /// <summary>PET-RAVEN-DUR-01: the wear for the damage.</summary>
    [Test]
    public void Wear()
    {
        Assert.That(ItemWear.GetPetLoss(400, 564, 0), Is.EqualTo(0.01));
        Assert.That(ItemWear.GetPetLoss(400, 0, -1), Is.EqualTo(0.01), "The usual number, if there is none.");
        Assert.That(ItemWear.GetPetLoss(400, 1, 0), Is.EqualTo(5.64).Within(1e-9), "A setting of one counts, too.");
        Assert.That(ItemWear.GetPetLoss(400, 1128, 0), Is.EqualTo(0.005));
        Assert.That(ItemWear.GetPetLoss(400, 564, 800), Is.EqualTo(0.005));
    }

    /// <summary>Monsters nearby are attacked again and again, for less than the full damage. It wears the raven, but no weapon.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RandomAsync()
    {
        var near = await this.SpawnAsync(107, 100).ConfigureAwait(false);
        var far = await this.SpawnAsync(108, 100).ConfigureAwait(false);
        this.World.Configuration.HitsPerOneItemDurability = 1128;
        this.Add(Stats.TrainablePetDurationIncrease, 400);
        await this.OrderAsync(PetBehaviour.AttackRandom).ConfigureAwait(false);
        Assert.That(this.TakeOrders(), Is.EqualTo(new[] { "raven AttackRandom -" }));
        this.World.Clock.Advance(Delay - 1);
        await Task.Delay(20).ConfigureAwait(false);
        Assert.That(Lost(near), Is.Zero);
        this.World.Clock.Advance(1);
        await this.SettleAsync().ConfigureAwait(false);
        Assert.That((Lost(near), Lost(far)), Is.EqualTo((253f, 0f)));
        Assert.That(this.TakeOrders(), Is.EqualTo(new[] { $"raven of {this.Player.Id} hits {near.Id} SingleTarget" }));
        Assert.That(this._raven.Durability, Is.EqualTo(255 - (253 * 0.02 / 2000)).Within(1e-9));
        await this.PassAsync().ConfigureAwait(false);
        Assert.That(Lost(near), Is.EqualTo(506));

        await this.OrderAsync(PetBehaviour.Idle).ConfigureAwait(false);
        await this.PassAsync(false).ConfigureAwait(false);
        Assert.That(Lost(near), Is.EqualTo(506));
    }

    /// <summary>One of several monsters is chosen by chance, but no summoned one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChoiceAsync()
    {
        var first = await this.SpawnAsync(103, 100).ConfigureAwait(false);
        var second = await this.SpawnAsync(97, 100).ConfigureAwait(false);
        await this.OrderAsync(PetBehaviour.AttackRandom).ConfigureAwait(false);
        await this.PassAsync().ConfigureAwait(false);
        this._rolls.IsLast = true;
        await this.PassAsync().ConfigureAwait(false);
        Assert.That((Lost(first) > 0, Lost(second) > 0), Is.EqualTo((true, true)));
    }

    /// <summary>A wide attack hits two more around the target, with critical damage here.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WideAsync()
    {
        this._rolls.Value = 0.1;
        var target = await this.SpawnAsync(104, 100).ConfigureAwait(false);
        var others = new List<Monster>();
        foreach (var x in new byte[] { 105, 106, 107, 108 })
        {
            others.Add(await this.SpawnAsync(x, 100).ConfigureAwait(false));
        }

        var corner = await this.SpawnAsync(101, 103).ConfigureAwait(false);
        await this._order.RequestChangeAsync(this.Player, target.Id, PetBehaviour.AttackTarget).ConfigureAwait(false);
        Assert.That((this.TakeOrders().Single(), this.Player.PetCommandManager!.Target), Is.EqualTo(($"raven AttackTarget {target.Id}", target)));
        await this.PassAsync().ConfigureAwait(false);
        Assert.That(this.TakeOrders(), Is.EqualTo(new[] { $"raven of {this.Player.Id} hits {target.Id} RangeAttack" }));
        Assert.That(Lost(target), Is.EqualTo(450));
        Assert.That(others.Count(x => Lost(x) == 450), Is.EqualTo(2));
        Assert.That((Lost(others[3]), Lost(corner)), Is.EqualTo((0f, 0f)), "They are too far away.");
        Assert.That(this._raven.Durability, Is.EqualTo(255 - (3 * 450 * 0.02 / 800)).Within(1e-9));
    }

    /// <summary>A raven finds no monster farther away than seven tiles, and a wide attack hits none four tiles from the target.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RangesAsync()
    {
        this._rolls.Value = 0.1;
        var far = await this.SpawnAsync(108, 100).ConfigureAwait(false);
        await this.OrderAsync(PetBehaviour.AttackRandom).ConfigureAwait(false);
        await this.PassAsync(false).ConfigureAwait(false);
        Assert.That(Lost(far), Is.Zero);
        var target = await this.SpawnAsync(104, 100).ConfigureAwait(false);
        await this._order.RequestChangeAsync(this.Player, target.Id, PetBehaviour.AttackTarget).ConfigureAwait(false);
        await this.PassAsync().ConfigureAwait(false);
        Assert.That((Lost(target) > 0, Lost(far)), Is.EqualTo((true, 0f)));
    }

    /// <summary>In a duel a raven only does three fifths of its damage to the opponent, as its owner does.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DuelAsync()
    {
        var area = new Model.DuelArea { Id = Guid.NewGuid() };
        area.FirstPlayerGate = area.SpectatorsGate = PlayerWorld.Gate(this.World.SecondMap, 100, 100, 100, 100);
        area.SecondPlayerGate = PlayerWorld.Gate(this.World.SecondMap, 102, 100, 102, 100);
        var settings = new Model.DuelConfiguration { Id = Guid.NewGuid(), MaximumScore = 3, MaximumSpectatorsPerDuelRoom = 1, Exit = PlayerWorld.Gate(this.World.FirstMap, 20, 20, 20, 20) };
        settings.DuelAreas.Add(area);
        this.World.Configuration.DuelConfiguration = settings;
        var (other, _) = await this.EnterAsync("B", 102, 100).ConfigureAwait(false);
        await using (other.ConfigureAwait(false))
        {
            var duels = new DuelActions();
            await duels.HandleDuelRequestAsync(this.Player, other).ConfigureAwait(false);
            await duels.HandleDuelResponseAsync(other, this.Player, true).ConfigureAwait(false);
            for (var i = 0; i < 300 && this.Player.GetDuelOpponent() != other; i++)
            {
                await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
                await other.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
                this.World.Clock.Advance(100);
                await Task.Delay(5).ConfigureAwait(false);
            }

            Assert.That((this.Player.GetDuelOpponent(), this.Player.CurrentMap, other.CurrentMap), Is.EqualTo((other, this.World.SecondMap, this.World.SecondMap)));
            other.Attributes!.AddElement(new SimpleElement(1, AggregateType.AddRaw), Stats.DamageReceiveDecrement);
            other.Attributes[Stats.CurrentHealth] = 1000;
            await this._order.RequestChangeAsync(this.Player, other.Id, PetBehaviour.AttackTarget).ConfigureAwait(false);
            await this.PassAsync().ConfigureAwait(false);
            Assert.That(1000 - other.Attributes[Stats.CurrentHealth], Is.EqualTo(152), "249 instead of 415, and of that the usual part of a raven: without a duel it would be 253.");
        }
    }

    /// <summary>A raven stays with one target until it's gone, and rests then.</summary>
    /// <param name="reason">Why the target is gone.</param>
    /// <returns>The task.</returns>
    [TestCase("dead")]
    [TestCase("far")]
    public async Task ChosenTargetAsync(string reason)
    {
        var target = await this.SpawnAsync(115, 100, 300).ConfigureAwait(false);
        var other = await this.SpawnAsync(101, 100).ConfigureAwait(false);
        await this._order.RequestChangeAsync(this.Player, target.Id, PetBehaviour.AttackTarget).ConfigureAwait(false);
        await this.PassAsync().ConfigureAwait(false);
        Assert.That((Lost(target), Lost(other)), Is.EqualTo((253f, 0f)));
        if (reason == "dead")
        {
            await this.PassAsync().ConfigureAwait(false);
            Assert.That(target.IsAlive, Is.False);
        }
        else
        {
            await this.Player.MoveAsync(new Point(99, 100)).ConfigureAwait(false);
        }

        this.Views.TakeLog();
        await this.PassAsync(false).ConfigureAwait(false);
        Assert.That(this.TakeOrders(), Is.EqualTo(new[] { "raven Idle -" }));
        Assert.That((this.Player.PetCommandManager!.Behaviour, this.Player.PetCommandManager.Target, Lost(other)), Is.EqualTo((PetBehaviour.Idle, (IAttackable?)null, 0f)));
    }

    /// <summary>A raven follows the attacks of its owner. When its target is gone it waits for the next one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WithOwnerAsync()
    {
        var first = await this.SpawnAsync(101, 100, 200).ConfigureAwait(false);
        var second = await this.SpawnAsync(102, 100).ConfigureAwait(false);
        await this.Player.AttackAsync(second).ConfigureAwait(false);
        await this.OrderAsync(PetBehaviour.AttackWithOwner).ConfigureAwait(false);
        var before = Lost(second);
        await this.PassAsync().ConfigureAwait(false);
        Assert.That((Lost(first), Lost(second), this.Player.PetCommandManager!.Target), Is.EqualTo((0f, before, (IAttackable?)null)));

        await this.Player.AttackAsync(first).ConfigureAwait(false);
        Assert.That(this.Player.PetCommandManager.Target, Is.SameAs(first));
        await this.PassAsync().ConfigureAwait(false);
        Assert.That(first.IsAlive, Is.False);
        await this.PassAsync().ConfigureAwait(false);
        Assert.That((this.Player.PetCommandManager.Target, this.Player.PetCommandManager.Behaviour, Lost(second)), Is.EqualTo(((IAttackable?)null, PetBehaviour.AttackWithOwner, before)));
        await this.Player.AttackAsync(second).ConfigureAwait(false);
        before = Lost(second);
        await this.PassAsync().ConfigureAwait(false);
        Assert.That(Lost(second), Is.EqualTo(before + 253));
    }

    /// <summary>A monster whose raven killed it counts for the owner, who also is the one it strikes back at.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OwnerAsync()
    {
        var target = await this.SpawnAsync(103, 100, 300).ConfigureAwait(false);
        await this.OrderAsync(PetBehaviour.AttackRandom).ConfigureAwait(false);
        await this.PassAsync().ConfigureAwait(false);
        Assert.That(target.Target, Is.SameAs(this.Player));
        await this.PassAsync().ConfigureAwait(false);
        Assert.That((target.IsAlive, target.LastDeath?.Killer), Is.EqualTo((false, (ICombatant?)this.Player)));
    }

    /// <summary>Nothing happens while the owner is in a safe zone, or dead.</summary>
    /// <param name="isDead">Whether the owner is dead.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task UnableAsync(bool isDead)
    {
        var monster = await this.SpawnAsync(103, 100).ConfigureAwait(false);
        await this.OrderAsync(PetBehaviour.AttackRandom).ConfigureAwait(false);
        if (isDead)
        {
            await this.KillAsync().ConfigureAwait(false);
        }
        else
        {
            this.World.FirstMap.Terrain.SafezoneMap[100, 100] = true;
        }

        this.Views.TakeLog();
        await this.PassAsync(false).ConfigureAwait(false);
        Assert.That((Lost(monster), this.TakeOrders().Length), Is.EqualTo((0f, 0)));
    }

    /// <summary>Taking the raven off ends everything. Another item, or another class, has nobody who takes orders.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TakenOffAsync()
    {
        var monster = await this.SpawnAsync(103, 100).ConfigureAwait(false);
        var manager = this.Player.PetCommandManager!;
        await this.MoveAsync().ConfigureAwait(false);
        Assert.That(this.Player.PetCommandManager, Is.SameAs(manager), "It's still the same raven.");
        await this.OrderAsync(PetBehaviour.AttackRandom).ConfigureAwait(false);
        await this.Player.Inventory!.RemoveItemAsync(this._raven).ConfigureAwait(false);
        await this.MoveAsync().ConfigureAwait(false);
        Assert.That((this.Player.PetCommandManager, manager.Behaviour), Is.EqualTo(((IPetCommandManager?)null, PetBehaviour.Idle)));
        this.Views.TakeLog();
        await manager.SetBehaviourAsync(PetBehaviour.AttackRandom, null).ConfigureAwait(false);
        await this.PassAsync(false).ConfigureAwait(false);
        Assert.That((manager.Behaviour, Lost(monster), this.TakeOrders().Length), Is.EqualTo((PetBehaviour.Idle, 0f, 0)));

        await this.AddAsync(EquipmentSlots.RightHandSlot, this.Kind(EquipmentSlots.RightHandSlot)).ConfigureAwait(false);
        await this.MoveAsync().ConfigureAwait(false);
        Assert.That(this.Player.PetCommandManager, Is.Null);
    }

    /// <summary>A raven which is worn already can take orders as soon as its owner is in the world. When the owner leaves, it ends.</summary>
    /// <param name="number">The number of the class.</param>
    /// <param name="isExpected">Whether it's a dark lord.</param>
    /// <returns>The task.</returns>
    [TestCase(15, false)]
    [TestCase(16, true)]
    [TestCase(17, true)]
    [TestCase(18, false)]
    public async Task EnteringAsync(int number, bool isExpected)
    {
        this.World.Class.Number = (byte)number;
        var character = this.World.Character(90, 90);
        character.Name = "B";
        var raven = ModelBuilder.Item(this.RavenKind());
        (raven.ItemSlot, raven.Durability) = (EquipmentSlots.RightHandSlot, 0);
        character.Inventory!.Items.Add(raven);
        var (player, _) = await this.World.EnterAsync(character).ConfigureAwait(false);
        var manager = player.PetCommandManager;
        Assert.That(manager is RavenCommandManager, Is.EqualTo(isExpected));
        raven.Durability = 1;
        await (manager?.SetBehaviourAsync(PetBehaviour.AttackRandom, null) ?? default).ConfigureAwait(false);
        Assert.That(manager?.Behaviour, Is.EqualTo(isExpected ? PetBehaviour.AttackRandom : (PetBehaviour?)null));
        await player.DisposeAsync().ConfigureAwait(false);
        Assert.That((player.PetCommandManager, manager?.Behaviour is null or PetBehaviour.Idle), Is.EqualTo(((IPetCommandManager?)null, true)));
    }

    /// <summary>In a fight the raven is where its owner is.</summary>
    [Test]
    public void Surrogate()
    {
        var raven = new AttackerSurrogate(this.Player, Create());
        Assert.That((raven.Owner, ((ICombatant)raven).Owner, raven.Kind), Is.EqualTo((this.Player, (ICombatant)this.Player, CombatantKind.Pet)));
        Assert.That((raven.Id, raven.CurrentMap, raven.Position, raven.HasEffect(1)), Is.EqualTo((this.Player.Id, this.Player.CurrentMap, this.Player.Position, false)));
        Assert.That(() => raven.Position = default, Throws.InstanceOf<NotSupportedException>());
    }

    private static RavenAttributeSystem Create(params (AttributeDefinition Attribute, float Value)[] values)
    {
        var attributes = new AttributeSystem([], [], []);
        foreach (var (attribute, value) in values)
        {
            attributes.AddElement(new SimpleElement(value, AggregateType.AddRaw), attribute);
        }

        return new(attributes);
    }

    private Model.ItemDefinition RavenKind()
    {
        var kind = this.Kind(EquipmentSlots.RightHandSlot);
        (kind.Group, kind.Number, kind.MaximumItemLevel, kind.PetExperienceFormula) = (13, 5, 50, "level");
        return kind;
    }

    private ValueTask MoveAsync() => new UpdatePetCommandManagerOnItemMovePlugIn().ItemMovedAsync(this.Player, this._raven);

    private ValueTask OrderAsync(PetBehaviour behaviour) => this._order.RequestChangeAsync(this.Player, 0, behaviour);

    private string[] TakeOrders() => [.. this.Views.TakeLog().Where(x => x.StartsWith("raven ", StringComparison.Ordinal))];

    /// <summary>Lets one interval pass.</summary>
    /// <param name="isGoingOn">Whether the raven waits for its next attack after it.</param>
    private async Task PassAsync(bool isGoingOn = true)
    {
        await this.SettleAsync().ConfigureAwait(false);
        this.World.Clock.Advance(2000);
        if (isGoingOn)
        {
            await this.SettleAsync().ConfigureAwait(false);
        }
        else
        {
            await Task.Delay(50).ConfigureAwait(false);
        }
    }

    private async Task SettleAsync()
    {
        for (var i = 0; i < 100 && !this.World.Clock.IsWaiting(new RavenAttributeSystem(this.Player.Attributes!).AttackDelay.TotalMilliseconds); i++)
        {
            await Task.Delay(5).ConfigureAwait(false);
        }
    }

    /// <summary>Rolls the same again and again.</summary>
    private sealed class Rolls : RandomSourceBase
    {
        public double Value { get; set; }

        public bool IsLast { get; set; }

        public override int NextInt(int min, int max) => this.IsLast ? max - 1 : min;

        public override double NextDouble() => this.Value;
    }
}

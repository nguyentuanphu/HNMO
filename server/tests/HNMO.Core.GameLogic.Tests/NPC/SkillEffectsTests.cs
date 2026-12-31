// <copyright file="SkillEffectsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.NPC;

using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests what a skill does to its target besides the damage.</summary>
[TestFixture]
internal class SkillEffectsTests
{
    private static readonly HitInfo Hit = new(50, 0, DamageAttributes.Undefined);

    private readonly List<Monster> _monsters = [];
    private PlayerWorld _world = null!;
    private MonsterAttributeHolder _attributes = null!;
    private TestCombatant _attacker = null!;

    /// <summary>Makes a world and an attacker.</summary>
    [SetUp]
    public void SetUp()
    {
        this._world = new();
        this._attributes = new(MonsterAttributeTests.CreateDefinition((Stats.TotalEnergy, 40)));
        this._attacker = TestCombatant.Player(new() { { CombatAttribute.PoisonDamageMultiplier, 0.03f }, { CombatAttribute.BleedingDamageMultiplier, 0.2f } });
    }

    /// <summary>Ends everything.</summary>
    [TearDown]
    public void TearDown()
    {
        this._monsters.ForEach(x => x.Dispose());
        this._monsters.Clear();
        this._attributes.Dispose();
        Assert.That(this._world.Logger.Errors, Is.Empty);
    }

    /// <summary>The target can resist, with a chance which depends on its resistance.</summary>
    /// <param name="resistance">The resistance.</param>
    /// <param name="draw">The drawn number, if one is needed.</param>
    /// <param name="isApplied">Whether the target gets the effect.</param>
    [TestCase(3, 0.249, true)]
    [TestCase(3, 0.25, false)]
    [TestCase(3, 0.26, false)]
    [TestCase(255, null, false)]
    public async Task ResistsAsync(float resistance, double? draw, bool isApplied)
    {
        var target = await this.SpawnAsync((Stats.IceResistance, resistance)).ConfigureAwait(false);
        var random = new ScriptedRandomSource(draw is { } value ? [value] : []);
        var skill = Skill(Effect(56, 10, ModelBuilder.PowerUp(Stats.IsIced, 1)), Stats.IceResistance);
        Assert.That(await this.ApplyAsync(skill, target, random).ConfigureAwait(false), Is.EqualTo(isApplied));
        Assert.That((target.HasEffect(56), target.Attributes[Stats.IsIced], random.Draws.Count), Is.EqualTo((isApplied, isApplied ? 1f : 0f, draw is null ? 0 : 1)));
    }

    /// <summary>A skill which ignores its element needs no draw.</summary>
    /// <param name="hasElement">Whether the skill has an element.</param>
    [Test]
    public async Task WithoutResistanceAsync([Values] bool hasElement)
    {
        var target = await this.SpawnAsync((Stats.LightningResistance, 255)).ConfigureAwait(false);
        var skill = Skill(Effect(61, 2, ModelBuilder.PowerUp(Stats.IsStunned, 1)), hasElement ? Stats.LightningResistance : null);
        skill.SkipElementalModifier = hasElement;
        Assert.That(await this.ApplyAsync(skill, target, new()).ConfigureAwait(false), Is.True);
        Assert.That((target.HasEffect(61), target.Position), Is.EqualTo((true, new Point(100, 100))));
    }

    /// <summary>Lightning pushes the target to a tile next to it, if it's free.</summary>
    /// <param name="dx">The first draw.</param>
    /// <param name="dy">The second draw.</param>
    /// <param name="isBlocked">Whether the tile is blocked.</param>
    [TestCase(-1, 1, false)]
    [TestCase(1, 0, false)]
    [TestCase(1, 0, true)]
    public async Task LightningAsync(int dx, int dy, bool isBlocked)
    {
        var target = await this.SpawnAsync().ConfigureAwait(false);
        if (isBlocked)
        {
            this._world.FirstMap.Terrain.AIgrid[100 + dx, 100 + dy] = 0;
        }

        var random = new ScriptedRandomSource(0.999, dx, dy);
        Assert.That(await this.ApplyAsync(Skill(null, Stats.LightningResistance), target, random).ConfigureAwait(false), Is.True);
        Assert.That(target.Position, Is.EqualTo(isBlocked ? new Point(100, 100) : new Point((byte)(100 + dx), (byte)(100 + dy))));
        Assert.That(random.Draws, Is.EqualTo(new[] { "double", "int -1..2", "int -1..2" }));

        var border = new ScriptedRandomSource(1.0);
        Assert.That(await this.ApplyAsync(Skill(null, Stats.LightningResistance), target, border).ConfigureAwait(false), Is.False);
        Assert.That(border.Draws, Is.EqualTo(new[] { "double" }));
    }

    /// <summary>The effect has its own chance.</summary>
    /// <param name="draw">The drawn number.</param>
    /// <param name="isApplied">Whether the target gets the effect.</param>
    [TestCase(0.3, true)]
    [TestCase(0.31, false)]
    public async Task ChanceAsync(double draw, bool isApplied)
    {
        var target = await this.SpawnAsync().ConfigureAwait(false);
        var effect = Effect(61, 2, ModelBuilder.PowerUp(Stats.IsStunned, 1));
        effect.Chance = Value(0.3f);
        Assert.That(await this.ApplyAsync(Skill(effect), target, new(draw)).ConfigureAwait(false), Is.True);
        Assert.That(target.HasEffect(61), Is.EqualTo(isApplied));
    }

    /// <summary>An effect which would last less than a second isn't applied. High levels can shorten it.</summary>
    /// <param name="seconds">The stored duration.</param>
    /// <param name="divisor">The divisor of the level; 0 without a reduction.</param>
    /// <param name="expected">The duration of the effect; 0 without one.</param>
    [TestCase(1f, 0f, 1)]
    [TestCase(0.99f, 0f, 0)]
    [TestCase(10f, 10f, 5)]
    [TestCase(5.5f, 10f, 0)]
    public async Task DurationAsync(float seconds, float divisor, int expected)
    {
        var target = await this.SpawnAsync((Stats.Level, 50)).ConfigureAwait(false);
        var effect = Effect(61, seconds, ModelBuilder.PowerUp(Stats.IsStunned, 1));
        (effect.DurationDependsOnTargetLevel, effect.MonsterTargetLevelDivisor) = (divisor > 0, divisor);
        await this.ApplyAsync(Skill(effect), target, new()).ConfigureAwait(false);
        Assert.That(target.MagicEffectList.ActiveEffects.Select(x => x.Duration), Is.EqualTo(expected == 0 ? [] : new[] { TimeSpan.FromSeconds(expected) }));
    }

    /// <summary>Values can depend on the attributes of the attacker, up to a maximum. They don't change afterwards.</summary>
    /// <param name="maximum">The maximum, if there is one.</param>
    /// <param name="expected">The expected defense.</param>
    [TestCase(null, 86f)]
    [TestCase(-20f, 80f)]
    public async Task RelatedValuesAsync(float? maximum, float expected)
    {
        var target = await this.SpawnAsync((Stats.DefenseBase, 100)).ConfigureAwait(false);
        var powerUp = ModelBuilder.PowerUp(Stats.DefenseBase, -10);
        powerUp.Boost!.RelatedValues.Add(new Model.AttributeRelationship(ModelBuilder.Stored(Stats.DefenseBase), -0.1f, ModelBuilder.Stored(Stats.TotalEnergy)) { Id = Guid.NewGuid() });
        powerUp.Boost.MaximumValue = maximum;
        await this.ApplyAsync(Skill(Effect(58, 10, powerUp)), target, new()).ConfigureAwait(false);
        this._attributes.AddElement(new SimpleElement(60, AggregateType.AddRaw), Stats.TotalEnergy);
        Assert.That(target.Attributes[Stats.DefenseBase], Is.EqualTo(expected));
    }

    /// <summary>A hit leaves nothing behind in the attributes of the attacker.</summary>
    [Test]
    public async Task NothingStaysAtTheAttackerAsync()
    {
        var target = await this.SpawnAsync().ConfigureAwait(false);
        var powerUp = ModelBuilder.PowerUp(Stats.DefenseBase, -10);
        powerUp.Boost!.RelatedValues.Add(new Model.AttributeRelationship(ModelBuilder.Stored(Stats.DefenseBase), -0.1f, ModelBuilder.Stored(Stats.TotalEnergy)) { Id = Guid.NewGuid() });
        var attributes = new CountingAttributes(this._attributes);
        var effects = new SkillEffects(attributes, this._world.Clock, new ScriptedRandomSource());
        await effects.ApplyAsync(Skill(Effect(58, 10, powerUp)).ToAttackSkill(), this._attacker, target, Hit).ConfigureAwait(false);
        Assert.That((attributes.Element.Added, attributes.Element.Listeners), Is.EqualTo((1, 0)));
    }

    /// <summary>A boost keeps the way in which it's put together with other values.</summary>
    [Test]
    public async Task AggregateTypeAsync()
    {
        var target = await this.SpawnAsync((Stats.DefenseBase, 100)).ConfigureAwait(false);
        var powerUp = ModelBuilder.PowerUp(Stats.DefenseBase, 0.5f);
        powerUp.Boost!.ConstantValue.AggregateType = AggregateType.Multiplicate;
        await this.ApplyAsync(Skill(Effect(58, 10, powerUp)), target, new()).ConfigureAwait(false);
        Assert.That(target.Attributes[Stats.DefenseBase], Is.EqualTo(50));
    }

    /// <summary>Players have their own divisor of the level. Without the setting for it, no level shortens an effect.</summary>
    /// <param name="depends">The setting.</param>
    /// <param name="expected">The expected seconds.</param>
    [TestCase(true, 6)]
    [TestCase(false, 10)]
    public async Task DurationForPlayersAsync(bool depends, int expected)
    {
        this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(80, ModelBuilder.Stored(Stats.Level)) { Id = Guid.NewGuid() });
        var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
        var level = player.Attributes![Stats.Level];
        var effect = Effect(61, 10, ModelBuilder.PowerUp(Stats.DefenseBase, 1));
        (effect.DurationDependsOnTargetLevel, effect.PlayerTargetLevelDivisor, effect.MonsterTargetLevelDivisor) = (depends, level / 4, level);
        await this.ApplyAsync(Skill(effect), player, new()).ConfigureAwait(false);
        Assert.That(player.MagicEffectList.ActiveEffects.Single().Duration, Is.EqualTo(TimeSpan.FromSeconds(expected)));
        await player.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>First the target is pushed, and then it gets the effect. The chance is drawn also for an effect which would be too short.</summary>
    [Test]
    public async Task OrderAsync()
    {
        var target = await this.SpawnAsync().ConfigureAwait(false);
        var effect = Effect(61, 0.5f, ModelBuilder.PowerUp(Stats.IsStunned, 1));
        effect.Chance = Value(0.7f);
        var random = new ScriptedRandomSource(0.999, 1, 0, 0.5);
        await this.ApplyAsync(Skill(effect, Stats.LightningResistance), target, random).ConfigureAwait(false);
        Assert.That(random.Draws, Is.EqualTo(new[] { "double", "int -1..2", "int -1..2", "double" }));
        Assert.That((target.Position, target.HasEffect(61)), Is.EqualTo((new Point(101, 100), false)));
    }

    /// <summary>The target bleeds from the damage of the hit, and gets the hit before the effect.</summary>
    /// <param name="attacker">Who attacks.</param>
    [TestCase(CombatantKind.Monster)]
    [TestCase(CombatantKind.Player)]
    public async Task HitComesFirstAsync(CombatantKind attacker)
    {
        var skill = Skill(Effect(74, 10, ModelBuilder.PowerUp(Stats.IsBleeding, 1)));
        var target = new TestTarget(100, 100, attacker == CombatantKind.Player ? CombatantKind.Monster : CombatantKind.Player) { CurrentMap = this._world.FirstMap };
        var hadEffect = false;
        target.OnHit = () =>
        {
            hadEffect = target.MagicEffectList.ActiveEffects.Any();
            return default;
        };
        await this._world.FirstMap.AddAsync(target).ConfigureAwait(false);
        (AttributeDefinition, float)[] values = [(Stats.MinimumPhysBaseDmg, 50), (Stats.MaximumPhysBaseDmg, 50), (Stats.AttackRatePvm, 1000), (Stats.AttackRatePvp, 1000), (Stats.SkillMultiplier, 1)];
        if (attacker == CombatantKind.Player)
        {
            foreach (var (attribute, value) in values.Append((Stats.AttackDamageIncrease, 1)))
            {
                this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(value, ModelBuilder.Stored(attribute)) { Id = Guid.NewGuid() });
            }

            var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
            await player.AttackAsync(target, skill.ToAttackSkill()).ConfigureAwait(false);
            await player.DisposeAsync().ConfigureAwait(false);
        }
        else
        {
            var definition = MonsterAttributeTests.CreateDefinition([(Stats.MaximumHealth, 1000), .. values]);
            (definition.MoveDelay, definition.AttackDelay, definition.AttackSkill) = (TimeSpan.FromHours(1), TimeSpan.FromHours(1), skill);
            var monster = new Monster(new Model.MonsterSpawnArea { X1 = 101, X2 = 101, Y1 = 100, Y2 = 100 }, definition, this._world.FirstMap, RealmKind.SeasonSix, clock: this._world.Clock);
            this._monsters.Add(monster);
            await monster.SpawnAsync().ConfigureAwait(false);
            await monster.AttackAsync(target).ConfigureAwait(false);
        }

        Assert.That(() => target.MagicEffectList.ActiveEffects.Any(), Is.True.After(2000, 5));
        Assert.That((hadEffect, target.Hits.Count), Is.EqualTo((false, 1)));
    }

    /// <summary>Poison takes a part of the health every three seconds.</summary>
    [Test]
    public async Task PoisonAsync()
    {
        var target = await this.SpawnAsync().ConfigureAwait(false);
        await this.ApplyAsync(Skill(Effect(55, 10, ModelBuilder.PowerUp(Stats.IsPoisoned, 1))), target, new()).ConfigureAwait(false);
        Assert.That(target.MagicEffectList.ActiveEffects.Single(), Is.InstanceOf<PoisonMagicEffect>());
        this._world.Clock.Advance(3000);
        Assert.That(() => target.CurrentHealth, Is.EqualTo(970).After(2000, 5));
    }

    /// <summary>The poison of a trap follows the clock of the trap.</summary>
    [Test]
    public async Task PoisonOfTrapAsync()
    {
        var target = await this.SpawnAsync().ConfigureAwait(false);
        var definition = MonsterAttributeTests.CreateDefinition((Stats.PoisonDamageMultiplier, 0.03f));
        definition.AttackSkill = Skill(Effect(55, 10, ModelBuilder.PowerUp(Stats.IsPoisoned, 1)));
        using var trap = new Trap(new Model.MonsterSpawnArea { X1 = 101, X2 = 101, Y1 = 100, Y2 = 100 }, definition, this._world.FirstMap, RealmKind.SeasonSix, clock: this._world.Clock);
        await trap.AttackAsync(target).ConfigureAwait(false);
        Assert.That(() => target.HasEffect(55), Is.True.After(2000, 5));
        this._world.Clock.Advance(3000);
        Assert.That(() => target.CurrentHealth, Is.EqualTo(970).After(2000, 5));
    }

    /// <summary>A bleeding target loses a part of the damage every second. A miss doesn't let it bleed.</summary>
    /// <param name="number">The number of the effect.</param>
    /// <param name="damage">The damage of the hit.</param>
    /// <param name="loss">The loss every second.</param>
    [TestCase(74, 50, 30)]
    [TestCase(75, 50, 10)]
    [TestCase(74, 0, 0)]
    public async Task BleedingAsync(short number, int damage, int loss)
    {
        var target = await this.SpawnAsync().ConfigureAwait(false);
        var skill = Skill(Effect(number, 10, number == 75 ? [] : [ModelBuilder.PowerUp(Stats.IsBleeding, 1)]));
        await this.ApplyAsync(skill, target, new(), hit: new((uint)damage, 0, DamageAttributes.Undefined)).ConfigureAwait(false);
        Assert.That(target.HasEffect(number), Is.EqualTo(loss > 0));
        this._world.Clock.Advance(1000);
        Assert.That(() => target.CurrentHealth, Is.EqualTo(1000 - loss).After(2000, 5));
    }

    /// <summary>Between players other settings can count, also for a pet of a player.</summary>
    /// <param name="attacker">Who attacks.</param>
    /// <param name="isPvp">Whether these settings count.</param>
    [TestCase(CombatantKind.Player, true)]
    [TestCase(CombatantKind.Pet, true)]
    [TestCase(CombatantKind.Monster, false)]
    public async Task PvpAsync(CombatantKind attacker, bool isPvp)
    {
        var target = new TestTarget(100, 100) { CurrentMap = this._world.FirstMap };
        var effect = Effect(61, 2, ModelBuilder.PowerUp(Stats.IsStunned, 1));
        (effect.Chance, effect.ChancePvp, effect.DurationPvp) = (Value(0.1f), Value(0.5f), Value(3));
        effect.PowerUpDefinitionsPvp.Add(ModelBuilder.PowerUp(Stats.IsAsleep, 1));
        this._attacker = new(attacker) { Owner = attacker == CombatantKind.Pet ? TestCombatant.Player() : null };
        await this.ApplyAsync(Skill(effect), target, new(isPvp ? 0.499 : 0.099)).ConfigureAwait(false);
        var result = target.MagicEffectList.ActiveEffects.Single();
        Assert.That((result.Duration, result.PowerUps.Single().Target), Is.EqualTo((TimeSpan.FromSeconds(isPvp ? 3 : 2), isPvp ? Stats.IsAsleep : Stats.IsStunned)));

        if (isPvp)
        {
            var borderTarget = new TestTarget(100, 100) { CurrentMap = this._world.FirstMap };
            await this.ApplyAsync(Skill(effect), borderTarget, new(0.5)).ConfigureAwait(false);
            Assert.That(borderTarget.MagicEffectList.ActiveEffects, Is.Empty);
        }
    }

    /// <summary>Without own settings for players the normal ones count.</summary>
    [Test]
    public async Task PvpWithoutSettingsAsync()
    {
        var target = new TestTarget(100, 100) { CurrentMap = this._world.FirstMap };
        var effect = Effect(61, 2, ModelBuilder.PowerUp(Stats.IsStunned, 1));
        effect.Chance = Value(0.1f);
        await this.ApplyAsync(Skill(effect), target, new(0.1)).ConfigureAwait(false);
        var result = target.MagicEffectList.ActiveEffects.Single();
        Assert.That((result.Duration, result.PowerUps.Single().Target), Is.EqualTo((TimeSpan.FromSeconds(2), Stats.IsStunned)));
    }

    /// <summary>The dead aren't pushed and get no effect, without any draw.</summary>
    [Test]
    public async Task DeadTargetAsync()
    {
        var target = await this.SpawnAsync().ConfigureAwait(false);
        await target.TakeHitAsync(new(new HitInfo(5000, 0, DamageAttributes.Undefined)), this._attacker).ConfigureAwait(false);
        Assert.That(await this.ApplyAsync(Skill(Effect(61, 2), Stats.LightningResistance), target, new()).ConfigureAwait(false), Is.False);
        Assert.That(target.HasEffect(61), Is.False);
    }

    /// <summary>Each of the seven elements is known, and other attributes are none.</summary>
    [Test]
    public void Elements()
    {
        Assert.That(Stats.ElementResistanceToDamageBonus.Keys.Select(x => Skill(null, x).ToAttackSkill().ElementalModifier), Is.EquivalentTo(new CombatAttribute?[]
        {
            CombatAttribute.IceResistance, CombatAttribute.PoisonResistance, CombatAttribute.LightningResistance, CombatAttribute.FireResistance,
            CombatAttribute.EarthResistance, CombatAttribute.WindResistance, CombatAttribute.WaterResistance,
        }));
        Assert.That((Skill(null, Stats.DefenseBase).ToAttackSkill().ElementalModifier, Skill(null).ToAttackSkill().ElementalModifier), Is.EqualTo(((CombatAttribute?)null, (CombatAttribute?)null)));
    }

    /// <summary>A monster and a trap use the effect of their skill, and so does a player.</summary>
    /// <param name="attacker">Who attacks.</param>
    [TestCase(CombatantKind.Monster)]
    [TestCase(CombatantKind.Trap)]
    [TestCase(CombatantKind.Player)]
    public async Task EveryAttackerAsync(CombatantKind attacker)
    {
        var skill = Skill(Effect(61, 2, ModelBuilder.PowerUp(Stats.IsStunned, 1)));
        var definition = MonsterAttributeTests.CreateDefinition((Stats.MaximumHealth, 1000));
        (definition.MoveDelay, definition.AttackDelay, definition.AttackSkill) = (TimeSpan.FromHours(1), TimeSpan.FromHours(1), skill);
        var area = new Model.MonsterSpawnArea { X1 = 101, X2 = 101, Y1 = 100, Y2 = 100 };
        var target = await this.SpawnAsync().ConfigureAwait(false);
        switch (attacker)
        {
            case CombatantKind.Trap:
                using (var trap = new Trap(area, definition, this._world.FirstMap, RealmKind.SeasonSix, clock: this._world.Clock))
                {
                    await trap.AttackAsync(target).ConfigureAwait(false);
                }

                break;
            case CombatantKind.Player:
                var (player, _) = await this._world.EnterAsync().ConfigureAwait(false);
                await player.AttackAsync(target, skill.ToAttackSkill()).ConfigureAwait(false);
                await player.DisposeAsync().ConfigureAwait(false);
                break;
            default:
                var monster = new Monster(area, definition, this._world.FirstMap, RealmKind.SeasonSix, clock: this._world.Clock);
                this._monsters.Add(monster);
                await monster.SpawnAsync().ConfigureAwait(false);
                await monster.AttackAsync(target).ConfigureAwait(false);
                break;
        }

        Assert.That(() => target.HasEffect(61), Is.True.After(2000, 5));
        this._world.Clock.Advance(2000);
        Assert.That(() => target.HasEffect(61), Is.False.After(500, 5));
    }

    private static Model.PowerUpDefinitionValue Value(float value)
    {
        var result = new Model.PowerUpDefinitionValue { Id = Guid.NewGuid() };
        result.ConstantValue.Value = value;
        return result;
    }

    private static Model.MagicEffectDefinition Effect(short number, float seconds, params PowerUpDefinition[] powerUps)
    {
        var result = new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = number, Duration = Value(seconds) };
        foreach (var powerUp in powerUps)
        {
            result.PowerUpDefinitions.Add(powerUp);
        }

        return result;
    }

    private static Model.Skill Skill(MagicEffectDefinition? effect, AttributeDefinition? element = null) => new()
    {
        Id = Guid.NewGuid(),
        DamageType = DamageType.Physical,
        MagicEffectDef = effect,
        ElementalModifierTarget = element is null ? null : ModelBuilder.Stored(element),
    };

    private ValueTask<bool> ApplyAsync(Skill skill, IAttackable target, ScriptedRandomSource random, HitInfo? hit = null)
        => new SkillEffects(this._attributes, this._world.Clock, random).ApplyAsync(skill.ToAttackSkill(), this._attacker, target, hit ?? Hit);

    private async Task<Monster> SpawnAsync(params (AttributeDefinition Attribute, float Value)[] values)
    {
        var definition = MonsterAttributeTests.CreateDefinition([(Stats.MaximumHealth, 1000), .. values]);
        (definition.MoveDelay, definition.RespawnDelay) = (TimeSpan.FromHours(1), TimeSpan.FromHours(1));
        var monster = new Monster(
            new Model.MonsterSpawnArea { X1 = 100, X2 = 100, Y1 = 100, Y2 = 100 }, definition, this._world.FirstMap, RealmKind.SeasonSix, clock: this._world.Clock);
        this._monsters.Add(monster);
        await monster.SpawnAsync().ConfigureAwait(false);
        return monster;
    }
}

// <copyright file="SkillEffects.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;

/// <summary>What the skills of an attacker do to a target besides the damage.</summary>
/// <remarks>
/// The draws are the resistance, unless the skill has no element, and then the two of the push by lightning. Unconfirmed: the chance of
/// the effect comes after them; a miss works too, except for bleeding; all values are those of the moment of the hit;
/// the settings for a fight between players count if there are any, or else the normal ones; an effect poisons or bleeds if it
/// changes the attribute for that. Missing: the effects of learned master skills.
/// </remarks>
/// <param name="attributes">The attributes of the attacker.</param>
/// <param name="clock">The clock.</param>
/// <param name="random">The random source.</param>
public sealed class SkillEffects(IAttributeSystem attributes, IClock clock, IRandomizer random)
{
    private readonly LateDamage _lateDamage = new(clock, random);

    /// <summary>Lets the target resist, or pushes it and gives it the effect of the skill.</summary>
    /// <param name="skill">The skill.</param>
    /// <param name="attacker">The attacker.</param>
    /// <param name="target">The target, which has already got the hit. If it's dead, nothing happens.</param>
    /// <param name="hit">The hit.</param>
    /// <returns><c>true</c> if the target didn't resist.</returns>
    public async ValueTask<bool> ApplyAsync(AttackSkill skill, ICombatant attacker, IAttackable target, HitInfo hit)
    {
        if (!target.IsAlive || ElementalGate.Roll(skill, target.Attributes, random) == ElementalGateResult.Resisted)
        {
            return false;
        }

        if (ElementalGate.MovesTarget(skill)
            && !skill.SkipElementalModifier
            && target is IMovable movable
            && target.CurrentMap is { } map
            && ElementalGate.GetRandomMove(target.Position, map.Terrain, random) is { } place)
        {
            await movable.MoveAsync(place).ConfigureAwait(false);
        }

        if (skill.Effect is { } definition && this.Create(definition, attacker, target, hit, IsPvp(attacker, target), skill.AdditionalPowerUps) is { } effect)
        {
            await target.MagicEffectList.AddEffectAsync(effect).ConfigureAwait(false);
        }

        await MasterSkillProcs.TryApplyAsync(skill, attacker, target, hit, this._lateDamage, random).ConfigureAwait(false);
        await this.TryApplyAttributeProcsAsync(attacker, target, hit, isSkillHit: true).ConfigureAwait(false);

        return true;
    }

    /// <summary>Applies weapon/mastery chance-based effects (mace/mastery stun, Crystal Sword ice) after a damaging hit.</summary>
    /// <param name="attacker">The attacker.</param>
    /// <param name="target">The target.</param>
    /// <param name="hit">The hit information.</param>
    /// <param name="isSkillHit"><c>true</c> for skill attacks (<c>MasteryStunChance</c> only); <c>false</c> for normal hits (<c>MaceMasteryStunChance</c> when a mace is equipped only).</param>
    /// <returns>The task.</returns>
    internal async ValueTask TryApplyAttributeProcsAsync(ICombatant attacker, IAttackable target, HitInfo hit, bool isSkillHit = false)
    {
        if (!target.IsAlive || hit.TotalDamage < 1 || attacker is not Player { Attributes: { } attackerAttributes })
        {
            return;
        }

        var stunChance = isSkillHit
            ? Math.Max(0f, attackerAttributes[Stats.MasteryStunChance])
            : attackerAttributes[Stats.IsMaceEquipped] > 0
                ? Math.Max(0f, attackerAttributes[Stats.MaceMasteryStunChance])
                : 0f;

        if (stunChance > 0
            && !target.HasEffect(MasterSkillProcs.StunEffectNumber)
            && random.NextRandomBool(NormalizeChance(stunChance)))
        {
            await target.MagicEffectList.AddEffectAsync(new MagicEffect(
                new MagicEffectDefinition { Number = MasterSkillProcs.StunEffectNumber, Name = "Stun" },
                TimeSpan.FromSeconds(2),
                [new EffectPowerUp(Stats.IsStunned, new ConstantElement(1f))])).ConfigureAwait(false);
        }

        var iceChance = Math.Max(0f, attackerAttributes[Stats.CrystalSwordIceChance]);
        if (iceChance > 0
            && !target.HasEffect(MasterSkillProcs.SlowEffectNumber)
            && random.NextRandomBool(NormalizeChance(iceChance)))
        {
            await target.MagicEffectList.AddEffectAsync(new MagicEffect(
                new MagicEffectDefinition { Number = MasterSkillProcs.SlowEffectNumber, Name = "Ice" },
                TimeSpan.FromSeconds(5),
                [new EffectPowerUp(Stats.IsIced, new ConstantElement(1f))])).ConfigureAwait(false);
        }
    }

    /// <summary>Makes an effect which somebody gives to itself, for example with a potion.</summary>
    /// <param name="definition">The kind of effect.</param>
    /// <param name="owner">Who gets it.</param>
    /// <returns>The effect; <c>null</c> if it wouldn't last, or if the chance decided against it.</returns>
    internal MagicEffect? CreateOwn(MagicEffectDefinition definition, IAttackable owner) => this.Create(definition, owner, owner, default, false, []);

    /// <summary>Makes an effect which somebody has for a given time. The chance and the time of the definition don't count.</summary>
    /// <param name="definition">The kind of effect.</param>
    /// <param name="owner">Who gets it.</param>
    /// <param name="duration">How long it lasts.</param>
    /// <returns>The effect; <c>null</c> if there can't be one without a hit.</returns>
    internal MagicEffect? CreateOwn(MagicEffectDefinition definition, IAttackable owner, TimeSpan duration) => this.Create(definition, owner, owner, default, false, [], duration);

    /// <summary>Gets what an effect changes, for effects which work at once.</summary>
    /// <param name="definition">The kind of effect.</param>
    /// <returns>The attributes and the values.</returns>
    internal IReadOnlyList<(AttributeDefinition Attribute, float Value)> GetValues(MagicEffectDefinition definition)
        => [.. definition.PowerUpDefinitions.Where(x => x is { TargetAttribute: not null, Boost: not null }).Select(x => (x.TargetAttribute!, this.GetValue(x.Boost!)))];

    private static bool IsPvp(ICombatant attacker, ICombatant target) => target.Kind == CombatantKind.Player && (attacker.Owner ?? attacker).Kind == CombatantKind.Player;

    private static bool Changes(IReadOnlyList<EffectPowerUp> powerUps, AttributeDefinition attribute) => powerUps.Any(x => x.Target.Equals(attribute));

    /// <summary>Lets a target of a high level have the effect for a shorter time.</summary>
    /// <remarks>Unconfirmed: the spec only says that there is a reduction. Here it's the level divided by the stored divisor, in seconds.</remarks>
    private static float GetReduction(MagicEffectDefinition definition, ICombatant target)
    {
        var divisor = target.Kind == CombatantKind.Player ? definition.PlayerTargetLevelDivisor : definition.MonsterTargetLevelDivisor;
        return definition.DurationDependsOnTargetLevel && divisor > 0 ? target.Attributes[CombatAttribute.Level] / divisor : 0;
    }

    private static double NormalizeChance(float value) => value > 1f ? Math.Clamp(value / 100.0, 0.0, 1.0) : Math.Clamp(value, 0.0, 1.0);

    private static bool IsSleepDefinition(MagicEffectDefinition definition, bool isPvp, IReadOnlyList<EffectPowerUp> additions)
    {
        if (Changes(additions, Stats.IsAsleep))
        {
            return true;
        }

        var defs = isPvp && definition.PowerUpDefinitionsPvp.Count > 0 ? definition.PowerUpDefinitionsPvp : definition.PowerUpDefinitions;
        return defs.Any(x => x.TargetAttribute?.Equals(Stats.IsAsleep) is true);
    }

    private MagicEffect? Create(MagicEffectDefinition definition, ICombatant attacker, IAttackable target, HitInfo hit, bool isPvp, IReadOnlyList<EffectPowerUp> additions)
    {
        var chance = isPvp ? definition.ChancePvp ?? definition.Chance : definition.Chance;
        var sleepBonus = IsSleepDefinition(definition, isPvp, additions)
            ? Math.Max(0f, attributes[Stats.SleepStrBonusChance])
            : 0f;
        if (chance is not null || sleepBonus > 0)
        {
            var baseChance = chance is not null ? this.GetValue(chance) : 1f;
            var totalChance = Math.Clamp(baseChance + (float)NormalizeChance(sleepBonus), 0f, 1f);
            if (!random.NextRandomBool(totalChance))
            {
                return null;
            }
        }

        var duration = isPvp ? definition.DurationPvp ?? definition.Duration : definition.Duration;
        var seconds = duration is null ? 0 : this.GetValue(duration) - GetReduction(definition, target);
        if (!EffectRules.LastsLongEnough(seconds))
        {
            return null;
        }

        return this.Create(definition, attacker, target, hit, isPvp, additions, TimeSpan.FromSeconds(seconds));
    }

    private MagicEffect? Create(MagicEffectDefinition definition, ICombatant attacker, IAttackable target, HitInfo hit, bool isPvp, IReadOnlyList<EffectPowerUp> additions, TimeSpan time)
    {
        var definitions = isPvp && definition.PowerUpDefinitionsPvp.Count > 0 ? definition.PowerUpDefinitionsPvp : definition.PowerUpDefinitions;
        var powerUps = new List<EffectPowerUp>(additions);
        foreach (var powerUp in definitions)
        {
            if (powerUp is { TargetAttribute: { } attribute, Boost: { } boost })
            {
                powerUps.Add(new(attribute, new ConstantElement(this.GetValue(boost), boost.ConstantValue?.AggregateType ?? default)));
            }
        }

        if (target is CastleSiege.CastleSiegeStructure && (Changes(powerUps, Stats.IsPoisoned) || Changes(powerUps, Stats.IsBleeding) || definition.Number == EffectRules.StrongBleeding))
        {
            return null;
        }

        if (Changes(powerUps, Stats.IsPoisoned))
        {
            return new PoisonMagicEffect(definition, time, powerUps, this._lateDamage, target, attacker);
        }

        if (definition.Number != EffectRules.StrongBleeding && !Changes(powerUps, Stats.IsBleeding))
        {
            return new MagicEffect(definition, time, powerUps);
        }

        return Bleeding.GetDamage(hit, definition.Number, attacker.Attributes) is > 0 and var damage
            ? new BleedingMagicEffect(definition, time, powerUps, this._lateDamage, target, attacker, damage)
            : null;
    }

    private float GetValue(PowerUpDefinitionValue definition)
    {
        var value = definition.ConstantValue?.Value ?? 0;
        foreach (var relationship in definition.RelatedValues)
        {
            var input = attributes.GetOrCreateAttribute(relationship.GetInputAttribute());

            // It listens to the attributes of the attacker until it's disposed.
            using var element = new AttributeRelationshipElement([input], relationship.GetOperandElement(attributes), relationship.InputOperator);
            value += element.Value;
        }

        return definition.MaximumValue is { } maximum ? Math.Min(value, maximum) : value;
    }
}

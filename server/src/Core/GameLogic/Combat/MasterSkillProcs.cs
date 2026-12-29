// <copyright file="MasterSkillProcs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;

/// <summary>
/// Applies special proc effects (stun, hold, slow, pushback, bleed, drain) for the 14 master skills
/// and Blood Howling bleeding when triggered by a damaging hit.
/// </summary>
/// <remarks>
/// Exact per-skill proc tables are not present in core-specs; durations and fallback chances use
/// conservative defaults (2s stun/hold, 5s slow/bleed, 10% drain, 1-tile pushback) and honor
/// <see cref="AttackSkill.MasterValues"/> / <see cref="Stats.BloodHowlingChance"/> when provided.
/// </remarks>
public static class MasterSkillProcs
{
    /// <summary>Effect number used for stun procs when no stored definition is supplied.</summary>
    public const short StunEffectNumber = 61;

    /// <summary>Effect number used for hold/freeze procs when no stored definition is supplied.</summary>
    public const short HoldEffectNumber = 57;

    /// <summary>Effect number used for slow/ice procs when no stored definition is supplied.</summary>
    public const short SlowEffectNumber = 56;

    /// <summary>Effect number used for Drain Life (462) heal-over-time.</summary>
    public const short DrainLifeEffectNumber = 220;

    /// <summary>The default duration of Blood Howling bleeding.</summary>
    public static readonly TimeSpan BloodHowlingDuration = TimeSpan.FromSeconds(5);

    /// <summary>Registered proc definitions for the 14 supported master skills.</summary>
    public static IReadOnlyDictionary<short, MasterSkillProcDefinition> Definitions { get; } = new Dictionary<short, MasterSkillProcDefinition>
    {
        [339] = new(339, MasterSkillProcKind.Bleed, TimeSpan.FromSeconds(10), 10f),
        [340] = new(340, MasterSkillProcKind.Hold, TimeSpan.FromSeconds(3), 10f),
        [342] = new(342, MasterSkillProcKind.Stun, TimeSpan.FromSeconds(2), 10f),
        [343] = new(343, MasterSkillProcKind.Slow, TimeSpan.FromSeconds(5), 10f),
        [393] = new(393, MasterSkillProcKind.Hold, TimeSpan.FromSeconds(3), 10f),
        [394] = new(394, MasterSkillProcKind.Stun, TimeSpan.FromSeconds(2), 10f),
        [431] = new(431, MasterSkillProcKind.Stun, TimeSpan.FromSeconds(2), 10f),
        [462] = new(462, MasterSkillProcKind.Drain, TimeSpan.FromSeconds(5), 30f),
        [463] = new(463, MasterSkillProcKind.Stun, TimeSpan.FromSeconds(2), 10f),
        [491] = new(491, MasterSkillProcKind.Hold, TimeSpan.FromSeconds(3), 10f),
        [494] = new(494, MasterSkillProcKind.Pushback, TimeSpan.Zero, 15f),
        [561] = new(561, MasterSkillProcKind.Bleed, TimeSpan.FromSeconds(10), 10f),
        [562] = new(562, MasterSkillProcKind.Bleed, TimeSpan.FromSeconds(10), 10f),
        [566] = new(566, MasterSkillProcKind.Stun, TimeSpan.FromSeconds(2), 10f),
    };

    /// <summary>Attempts to apply a master skill proc and/or Blood Howling bleed after a hit.</summary>
    /// <param name="skill">The attacking skill.</param>
    /// <param name="attacker">The attacker.</param>
    /// <param name="target">The target.</param>
    /// <param name="hit">The hit information.</param>
    /// <param name="lateDamage">The late-damage scheduler for bleeding ticks.</param>
    /// <param name="random">The random source.</param>
    /// <returns>The proc kind applied (or <see cref="MasterSkillProcKind.None"/> if none fired).</returns>
    public static async ValueTask<MasterSkillProcKind> TryApplyAsync(
        AttackSkill skill,
        ICombatant attacker,
        IAttackable target,
        HitInfo hit,
        LateDamage lateDamage,
        IRandomizer random)
    {
        if (!target.IsAlive || hit.TotalDamage < 1)
        {
            return MasterSkillProcKind.None;
        }

        var applied = MasterSkillProcKind.None;
        IEnumerable<short> chain = skill.ReplacedSkillChain.Count > 0 ? skill.ReplacedSkillChain : [skill.SkillNumber];
        foreach (var candidateNumber in chain)
        {
            if (!Definitions.TryGetValue(candidateNumber, out var proc))
            {
                continue;
            }

            // Learned Master Skill values are already fractions (0..1); only fallback defaults are percentages.
            var chanceFraction = skill.MasterEffectValue > 0
                ? Math.Clamp(skill.MasterEffectValue, 0f, 1f)
                : skill.MasterValues.Count > 0 && skill.MasterValues[0] > 0
                    ? Math.Clamp(skill.MasterValues[0], 0f, 1f)
                    : Math.Clamp(proc.DefaultChancePercent / 100.0, 0.0, 1.0);
            if (chanceFraction > 0 && random.NextRandomBool(chanceFraction))
            {
                if (await ApplyProcAsync(proc, skill, attacker, target, hit, lateDamage, random).ConfigureAwait(false)
                    && applied == MasterSkillProcKind.None)
                {
                    applied = proc.Kind;
                }
            }
        }

        var bloodHowlingChance = GetRawStat(attacker, Stats.BloodHowlingChance);
        if (bloodHowlingChance > 0
            && target is not CastleSiege.CastleSiegeStructure
            && !target.HasEffect(EffectRules.StrongBleeding)
            && random.NextRandomBool(Math.Clamp(bloodHowlingChance, 0f, 1f)))
        {
            var bonus = GetRawStat(attacker, Stats.BloodHowlingBonus);
            var tickDamage = Bleeding.GetMasterDamage(hit, target, attacker.Attributes, bonus, 0f);
            if (tickDamage <= 0)
            {
                tickDamage = Math.Max(1f, hit.TotalDamage * 0.1f);
            }

            var bleedDef = new MagicEffectDefinition
            {
                Number = EffectRules.StrongBleeding,
                Name = "Blood Howling",
            };
            var bleed = new BleedingMagicEffect(
                bleedDef,
                BloodHowlingDuration,
                [new EffectPowerUp(Stats.IsBleeding, new ConstantElement(1f))],
                lateDamage,
                target,
                attacker,
                tickDamage);
            await target.MagicEffectList.AddEffectAsync(bleed).ConfigureAwait(false);
            if (applied == MasterSkillProcKind.None)
            {
                applied = MasterSkillProcKind.Bleed;
            }
        }

        return applied;
    }

    private static async ValueTask<bool> ApplyProcAsync(
        MasterSkillProcDefinition proc,
        AttackSkill skill,
        ICombatant attacker,
        IAttackable target,
        HitInfo hit,
        LateDamage lateDamage,
        IRandomizer random)
    {
        switch (proc.Kind)
        {
            case MasterSkillProcKind.Stun:
                if (target.HasEffect(StunEffectNumber))
                {
                    return false;
                }

                await target.MagicEffectList.AddEffectAsync(new MagicEffect(
                    new MagicEffectDefinition { Number = StunEffectNumber, Name = "Stun" },
                    proc.Duration,
                    [new EffectPowerUp(Stats.IsStunned, new ConstantElement(1f))])).ConfigureAwait(false);
                return true;

            case MasterSkillProcKind.Hold:
                if (target.HasEffect(HoldEffectNumber))
                {
                    return false;
                }

                await target.MagicEffectList.AddEffectAsync(new MagicEffect(
                    new MagicEffectDefinition { Number = HoldEffectNumber, Name = "Hold" },
                    proc.Duration,
                    [new EffectPowerUp(Stats.IsFrozen, new ConstantElement(1f))])).ConfigureAwait(false);
                return true;

            case MasterSkillProcKind.Slow:
                if (target.HasEffect(SlowEffectNumber))
                {
                    return false;
                }

                await target.MagicEffectList.AddEffectAsync(new MagicEffect(
                    new MagicEffectDefinition { Number = SlowEffectNumber, Name = "Slow" },
                    proc.Duration,
                    [new EffectPowerUp(Stats.IsIced, new ConstantElement(1f))])).ConfigureAwait(false);
                return true;

            case MasterSkillProcKind.Pushback:
                if (target is IMovable movable
                    && target.CurrentMap is { } map
                    && ElementalGate.GetRandomMove(target.Position, map.Terrain, random) is { } place)
                {
                    await movable.MoveAsync(place).ConfigureAwait(false);
                    return true;
                }

                return false;

            case MasterSkillProcKind.Bleed:
                if (target is CastleSiege.CastleSiegeStructure || target.HasEffect(EffectRules.StrongBleeding))
                {
                    return false;
                }

                float tickDamage;
                if (proc.SkillNumber == 339)
                {
                    var strength = GetRawStat(attacker, Stats.TotalStrength);
                    tickDamage = Math.Max(1f, strength * 0.10f);
                }
                else if (proc.SkillNumber is 561 or 562)
                {
                    tickDamage = attacker is Player { GameContext.Realm: RealmKind.SeasonNine }
                        ? 200f
                        : 100f;
                }
                else
                {
                    var fixedBleed = skill.MasterValues.Count > 1 && skill.MasterValues[1] > 0
                        ? skill.MasterValues[1]
                        : Math.Max(1f, hit.TotalDamage * 0.1f);
                    tickDamage = Bleeding.GetMasterDamage(hit, target, attacker.Attributes, fixedBleed, 0f);
                }

                if (tickDamage <= 0)
                {
                    return false;
                }

                await target.MagicEffectList.AddEffectAsync(new BleedingMagicEffect(
                    new MagicEffectDefinition { Number = EffectRules.StrongBleeding, Name = "Bleed" },
                    proc.Duration,
                    [new EffectPowerUp(Stats.IsBleeding, new ConstantElement(1f))],
                    lateDamage,
                    target,
                    attacker,
                    tickDamage)).ConfigureAwait(false);
                return true;

            case MasterSkillProcKind.Drain:
                if (attacker is IAttackable recipient
                    && attacker is ICombatTarget combatRecipient
                    && recipient.IsAlive
                    && !recipient.HasEffect(DrainLifeEffectNumber))
                {
                    var share = skill.MasterValues.Count > 0 && skill.MasterValues[0] > 0
                        ? Math.Clamp(skill.MasterValues[0], 0.01f, 1f)
                        : 0.30f;
                    var healPerTick = (uint)Math.Max(1, Math.Round(hit.TotalDamage * share));
                    var drainDef = new MagicEffectDefinition { Number = DrainLifeEffectNumber, Name = "Drain Life" };
                    await recipient.MagicEffectList.AddEffectAsync(
                        new DrainLifeMagicEffect(drainDef, proc.Duration, lateDamage, combatRecipient, healPerTick)).ConfigureAwait(false);
                    return true;
                }

                return false;

            default:
                return false;
        }
    }

    private static float GetRawStat(ICombatant attacker, AttributeDefinition attribute)
        => attacker is Player { Attributes: { } attrs } ? attrs[attribute] : 0f;
}

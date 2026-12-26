// <copyright file="MasterSkillProcs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.World;
using HNMO.Interfaces;

/// <summary>
/// The extra effects of the rank 6-9 proficiencies and masteries of the master tree: when a skill hits, each learned node of
/// its chain (the skill and the master skills it replaced) with an extra effect has the chance of its value to stun, immobilize,
/// slow, push back or damage the target over time. The effects follow the Season 9 client's master skill tooltips
/// (<c>docs/audit/data/client-s9/master_tooltips.csv</c>).
/// </summary>
public static class MasterSkillProcs
{
    private const short StunnedEffectNumber = 0x3D;
    private const short FreezeEffectNumber = 0x39;
    private const short IcedEffectNumber = 0x38;
    private const short BleedingEffectNumber = 0x4B; // Explosion (Book of Samut), the bleeding effect

    /// <summary>Blood Howling's bleeding: 200 damage every half second.</summary>
    private const float BloodHowlingDamagePerSecond = 400;

    private const short BloodHowlingNumber = 565;

    private static readonly IReadOnlyDictionary<short, Proc> Procs = new Dictionary<short, Proc>
    {
        [339] = new(ProcKind.DamageOverTime, TimeSpan.FromSeconds(10), StrengthFactor: 0.1f), // Death Stab Proficiency: 10 % of strength each second
        [342] = new(ProcKind.Stun, TimeSpan.FromSeconds(2)), // Death Stab Mastery
        [340] = new(ProcKind.Immobilize, TimeSpan.FromSeconds(3)), // Strike of Destruction Proficiency
        [343] = new(ProcKind.Slow, TimeSpan.FromSeconds(5)), // Strike of Destruction Mastery: movement speed -50 %
        [393] = new(ProcKind.Immobilize, TimeSpan.FromSeconds(3)), // Ice Storm Mastery
        [394] = new(ProcKind.Stun, TimeSpan.FromSeconds(2)), // Meteor Mastery
        [431] = new(ProcKind.Stun, TimeSpan.FromSeconds(2)), // Multi-Shot Mastery
        [463] = new(ProcKind.Stun, TimeSpan.FromSeconds(2)), // Blind Strengthener
        [491] = new(ProcKind.Immobilize, TimeSpan.FromSeconds(3)), // Ice Mastery (Duel Master)
        [494] = new(ProcKind.PushBack, TimeSpan.Zero), // Flame Strike Mastery
        [561] = new(ProcKind.DamageOverTime, TimeSpan.FromSeconds(10), DamagePerSecond: 200), // Dragon Roar Mastery: S9 100/0.5s (200/s), S6/Arena 100/s
        [562] = new(ProcKind.DamageOverTime, TimeSpan.FromSeconds(10), DamagePerSecond: 200), // Chain Drive Mastery: S9 100/0.5s (200/s), S6/Arena 100/s
        [566] = new(ProcKind.Stun, TimeSpan.FromSeconds(2)), // Dragon Slasher Mastery

        // Drain Life Mastery: "a 30% chance of absorbing your target's HP by <value> for 5 seconds", each second.
        [462] = new(ProcKind.Drain, TimeSpan.FromSeconds(5), FixedChance: 0.3f),
    };

    /// <summary>
    /// The kind of the extra effect.
    /// </summary>
    internal enum ProcKind
    {
        /// <summary>The target can't move or attack.</summary>
        Stun,

        /// <summary>The target can't move.</summary>
        Immobilize,

        /// <summary>The target moves slower.</summary>
        Slow,

        /// <summary>The target is pushed away.</summary>
        PushBack,

        /// <summary>The target takes damage each second.</summary>
        DamageOverTime,

        /// <summary>The target takes the master skill's value as damage each second, and the attacker gets it as health.</summary>
        Drain,
    }

    /// <summary>
    /// Gets or sets the season check (tests); <see cref="HnmoSeasonInstance.IsSeasonNine"/> by default.
    /// </summary>
    internal static Func<bool> IsSeasonNineRealm { get; set; } = static () => HnmoSeasonInstance.IsSeasonNine;

    /// <summary>
    /// Gets or sets the random roll (tests); it returns whether an event with the given chance happens.
    /// </summary>
    internal static Func<double, bool> Roll { get; set; } = chance => Rand.NextRandomBool(chance);

    /// <summary>
    /// Gets the skill numbers which have an extra effect.
    /// </summary>
    internal static IEnumerable<short> SkillNumbers => Procs.Keys;

    /// <summary>
    /// Returns the damage per second for a DoT proc skill in the current season (561/562: 200 in Season 9, 100 in Season 6.3/Arena).
    /// </summary>
    internal static float DamagePerSecondForSkill(short skillNumber)
        => skillNumber is 561 or 562
            ? (IsSeasonNineRealm() ? 200f : 100f)
            : Procs[skillNumber].DamagePerSecond;

    /// <summary>
    /// Applies the extra effects of the learned proficiencies and masteries of the skill which hit the target.
    /// </summary>
    /// <param name="attacker">The attacking player.</param>
    /// <param name="target">The target.</param>
    /// <param name="skillEntry">The skill entry which hit.</param>
    /// <returns>The numbers of the master skills whose effect was applied.</returns>
    public static async ValueTask<IReadOnlyList<short>> ApplyAsync(Player attacker, IAttackable target, SkillEntry skillEntry)
    {
        var applied = new List<short>();
        var skill = skillEntry.Skill;
        var visited = 0;
        while (skill is not null && visited++ < 10)
        {
            if (Procs.TryGetValue(skill.Number, out var proc)
                && target.IsAlive
                && attacker.SkillList?.GetSkill((ushort)skill.Number) is { Skill.MasterDefinition: not null } learned
                && learned.CalculateValue() is var value and > 0
                && Roll(proc.FixedChance > 0 ? proc.FixedChance : value)
                && await ApplyAsync(attacker, target, EffectiveProc(skill.Number, proc, value)).ConfigureAwait(false))
            {
                applied.Add(skill.Number);
            }

            skill = skill.MasterDefinition?.ReplacedSkill;
        }

        // Blood Howling: while its effect is active, each hit of an attack skill can make the target bleed.
        if (attacker.Attributes?[Stats.BloodHowlingChance] is > 0 and var howlingChance
            && target.IsAlive
            && Roll(howlingChance)
            && await ApplyAsync(attacker, target, new Proc(ProcKind.DamageOverTime, TimeSpan.FromSeconds(10), BloodHowlingDamagePerSecond * (1 + (attacker.Attributes[Stats.BloodHowlingBonus])))).ConfigureAwait(false))
        {
            applied.Add(BloodHowlingNumber);
        }

        return applied;
    }

    private static Proc EffectiveProc(short skillNumber, Proc proc, float value) => proc.Kind switch
    {
        ProcKind.Drain => proc with { DamagePerSecond = value },
        ProcKind.DamageOverTime when skillNumber is 561 or 562 => proc with { DamagePerSecond = DamagePerSecondForSkill(skillNumber) },
        _ => proc,
    };

    private static async ValueTask<bool> ApplyAsync(Player attacker, IAttackable target, Proc proc)
    {
        switch (proc.Kind)
        {
            case ProcKind.PushBack:
                await target.MoveRandomlyAsync().ConfigureAwait(false);
                return true;
            case ProcKind.Stun:
                return await AddEffectAsync(attacker, target, StunnedEffectNumber, Stats.IsStunned, proc.Duration, true).ConfigureAwait(false);
            case ProcKind.Immobilize:
                return await AddEffectAsync(attacker, target, FreezeEffectNumber, Stats.IsFrozen, proc.Duration, true).ConfigureAwait(false);
            case ProcKind.Slow:
                return await AddEffectAsync(attacker, target, IcedEffectNumber, Stats.IsIced, proc.Duration, false).ConfigureAwait(false);
            case ProcKind.DamageOverTime:
            case ProcKind.Drain:
                if (attacker.GameContext.Configuration.MagicEffects.FirstOrDefault(m => m.Number == BleedingEffectNumber) is not { } definition
                    || definition.PowerUpDefinitions.FirstOrDefault(p => p.TargetAttribute == Stats.IsBleeding) is not { } powerUpDefinition
                    || target.MagicEffectList.ContainsEffect(BleedingEffectNumber))
                {
                    return false;
                }

                var damage = proc.DamagePerSecond + (proc.StrengthFactor * (attacker.Attributes?[Stats.TotalStrength] ?? 0));
                var powerUp = attacker.Attributes!.CreateElement(powerUpDefinition);
                var drainer = proc.Kind == ProcKind.Drain ? attacker : null;
                await target.MagicEffectList.AddEffectAsync(new BleedingMagicEffect(powerUp, definition, proc.Duration, attacker, target, damage, drainer)).ConfigureAwait(false);
                return true;
            default:
                return false;
        }
    }

    private static async ValueTask<bool> AddEffectAsync(Player attacker, IAttackable target, short effectNumber, AttributeDefinition attribute, TimeSpan duration, bool stopsWalking)
    {
        if (attacker.GameContext.Configuration.MagicEffects.FirstOrDefault(m => m.Number == effectNumber) is not { } definition
            || definition.PowerUpDefinitions.FirstOrDefault(p => p.TargetAttribute == attribute) is not { } powerUpDefinition
            || target.MagicEffectList.ContainsEffect(effectNumber))
        {
            return false;
        }

        var powerUp = attacker.Attributes!.CreateElement(powerUpDefinition);
        await target.MagicEffectList.AddEffectAsync(new MagicEffect(duration, definition, [new MagicEffect.ElementWithTarget(powerUp, attribute)])).ConfigureAwait(false);
        if (stopsWalking && target is ISupportWalk walker && walker.IsWalking)
        {
            await walker.StopWalkingAsync().ConfigureAwait(false);
            if (walker is IObservable observable)
            {
                await observable.ForEachWorldObserverAsync<IObjectMovedPlugIn>(p => p.ObjectMovedAsync(walker, MoveType.Instant), true).ConfigureAwait(false);
            }
        }

        return true;
    }

    /// <summary>
    /// An extra effect.
    /// </summary>
    /// <param name="Kind">The kind.</param>
    /// <param name="Duration">The duration.</param>
    /// <param name="DamagePerSecond">The damage per second of <see cref="ProcKind.DamageOverTime"/>.</param>
    /// <param name="StrengthFactor">The part of the attacker's strength added to <paramref name="DamagePerSecond"/>.</param>
    /// <param name="FixedChance">The chance of the effect, if it isn't the master skill's value (whose value is then the amount).</param>
    private sealed record Proc(ProcKind Kind, TimeSpan Duration, float DamagePerSecond = 0, float StrengthFactor = 0, float FixedChance = 0);
}

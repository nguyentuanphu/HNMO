// <copyright file="NpcAttack.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;

/// <summary>
/// The attack of a monster or a trap.
/// </summary>
/// <remarks>
/// Unconfirmed: distances are rounded down, so that a diagonal neighbour is at distance 1. The skill of an attacker without a skill factor
/// of its own doesn't change the damage; by the formula alone, all these monsters would do none.
/// Skill effects are applied via <see cref="SkillEffects"/> and host damage modifiers via <see cref="PlugIns.CombatDamageLimitsPlugIn"/>.
/// </remarks>
internal static class NpcAttack
{
    /// <summary>Determines whether a tile is in range of another one.</summary>
    /// <param name="from">The first tile.</param>
    /// <param name="to">The second tile.</param>
    /// <param name="range">The range.</param>
    /// <returns><c>true</c> if it's in range.</returns>
    public static bool IsInRange(Point from, Point to, int range) => (int)from.EuclideanDistanceTo(to) <= range;

    /// <summary>Shows the attack and hits the target. It doesn't wait until the target is done with the hit; an error of it is logged.</summary>
    /// <typeparam name="TAttacker">The type of the attacker.</typeparam>
    /// <param name="attacker">The attacker.</param>
    /// <param name="target">The target.</param>
    /// <param name="realm">The realm.</param>
    /// <param name="effects">What its skill does besides the damage.</param>
    /// <param name="randomizer">The random source.</param>
    /// <returns>The task.</returns>
    public static async ValueTask ExecuteAsync<TAttacker>(TAttacker attacker, IAttackable target, RealmKind realm, SkillEffects effects, IRandomizer randomizer)
        where TAttacker : NonPlayerCharacter, IAttacker
    {
        var skill = attacker.Definition.AttackSkill?.ToAttackSkill();
        var attack = CreateAttack(attacker, target, GetSkillOfDamage(attacker, skill), realm);
        var hit = DamageCalculator.CalculateHit(attack, randomizer);
        var direction = attacker.Rotation;
        await attacker.CurrentMap.NotifyAsync(
            attacker,
            x => x.ShowAsync<IShowAnimationPlugIn>(view => view.ShowMonsterAttackAnimationAsync(attacker, target, direction))).ConfigureAwait(false);
        _ = HitAsync(attacker, target, skill, effects, hit);
    }

    /// <summary>Hits a target without showing the attack. An error is logged.</summary>
    /// <typeparam name="TAttacker">The type of the attacker.</typeparam>
    /// <param name="attacker">The attacker.</param>
    /// <param name="target">The target.</param>
    /// <param name="realm">The realm.</param>
    /// <param name="effects">What its skill does besides the damage.</param>
    /// <param name="randomizer">The random source.</param>
    /// <returns>The task, which ends after the hit.</returns>
    public static async ValueTask HitAsync<TAttacker>(TAttacker attacker, IAttackable target, RealmKind realm, SkillEffects effects, IRandomizer randomizer)
        where TAttacker : NonPlayerCharacter, IAttacker
    {
        var skill = attacker.Definition.AttackSkill?.ToAttackSkill();
        var attack = CreateAttack(attacker, target, GetSkillOfDamage(attacker, skill), realm);
        await HitAsync(attacker, target, skill, effects, DamageCalculator.CalculateHit(attack, randomizer)).ConfigureAwait(false);
    }

    /// <summary>Hits a target with a skill which only does damage, or with none, without showing the attack. An error is logged.</summary>
    /// <typeparam name="TAttacker">The type of the attacker.</typeparam>
    /// <param name="attacker">The attacker.</param>
    /// <param name="target">The target.</param>
    /// <param name="skill">The skill.</param>
    /// <param name="realm">The realm.</param>
    /// <param name="randomizer">The random source.</param>
    /// <returns>The task, which ends after the hit.</returns>
    public static async ValueTask HitAsync<TAttacker>(TAttacker attacker, IAttackable target, AttackSkill? skill, RealmKind realm, IRandomizer randomizer)
        where TAttacker : NonPlayerCharacter, IAttacker
    {
        var attack = CreateAttack(attacker, target, skill, realm);
        await HitAsync(attacker, target, skill, null, DamageCalculator.CalculateHit(attack, randomizer)).ConfigureAwait(false);
    }

    private static Attack CreateAttack<TAttacker>(TAttacker attacker, IAttackable target, AttackSkill? skill, RealmKind realm)
        where TAttacker : NonPlayerCharacter, IAttacker
        => new(realm, attacker, target, skill)
        {
            MapNumber = attacker.CurrentMap.Definition.Number,
            Pentagrams = attacker is AttackableNpcBase npc && target is Player player
                ? Pentagram.PentagramService.BuildMonsterClash(npc, player)
                : null,
            Adjustments = PlugIns.CombatDamageLimitsPlugIn.GetAdjustments(attacker.CurrentMap.GameContext, attacker),
        };

    private static AttackSkill? GetSkillOfDamage(IAttacker attacker, AttackSkill? skill) => attacker.Attributes[CombatAttribute.SkillMultiplier] > 0 ? skill : null;

    private static async Task HitAsync<TAttacker>(TAttacker attacker, IAttackable target, AttackSkill? skill, SkillEffects? effects, HitResult hit)
        where TAttacker : NonPlayerCharacter, IAttacker
    {
        try
        {
            await target.TakeHitAsync(hit, attacker).ConfigureAwait(false);
            if (skill is not null && effects is not null)
            {
                await effects.ApplyAsync(skill, attacker, target, hit.Hit).ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            attacker.CurrentMap.Logger.LogError(exception, "The hit of monster {Number} failed.", attacker.Definition.Number);
        }
    }
}

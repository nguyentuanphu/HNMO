// <copyright file="FireScreamSkillPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.Runtime.InteropServices;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.Pathfinding;
using HNMO.PlugIns;

/// <summary>
/// Handles the fire scream skill of the dark lord class. Based on a chance, it does an additional damage (explosion) to any targets in a radius which origin is the target itself.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.FireScreamSkillPlugIn_Name), Description = nameof(PlugInResources.FireScreamSkillPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7E2F9B4A-D6C1-4F8E-A3B5-21E8C7F9D541")]
public class FireScreamSkillPlugIn : IAreaSkillPlugIn
{
    /// <inheritdoc />
    public short Key => 78;

    /// <summary>The skill number of Fire Scream Mastery, which adds its value to the explosion's damage.</summary>
    private const short FireScreamMasteryNumber = 520;

    private short Radius => 2;

    /// <summary>
    /// Gets the damage of the explosion: a tenth of the hit's damage, plus the value of the learned Fire Scream Mastery (520,
    /// "the explosive damage of Fire Scream skill increases by" 11.54 to 89.66) when the skill which hit is the mastery.
    /// </summary>
    /// <param name="attacker">The attacker.</param>
    /// <param name="skillEntry">The skill entry which hit.</param>
    /// <param name="hitDamage">The total damage of the hit.</param>
    /// <returns>The explosion's damage.</returns>
    public static uint GetExplosionDamage(IAttacker attacker, SkillEntry skillEntry, uint hitDamage)
    {
        var damage = hitDamage / 10;
        if (hitDamage > 0
            && skillEntry.Skill?.Number == FireScreamMasteryNumber
            && attacker is Player { SkillList: { } skills }
            && skills.GetSkill((ushort)FireScreamMasteryNumber) is { Level: > 0 } mastery)
        {
            damage += (uint)mastery.CalculateValue();
        }

        return damage;
    }

    /// <inheritdoc />
    public async ValueTask AfterTargetGotAttackedAsync(IAttacker attacker, IAttackable target, SkillEntry skillEntry, Point targetAreaCenter, HitInfo? hitInfo)
    {
        if (hitInfo is not { } hit || !Rand.NextRandomBool(0.3))
        {
            return;
        }

        var explosionDamage = GetExplosionDamage(attacker, skillEntry, hit.TotalDamage);
        if (explosionDamage < 1)
        {
            return;
        }

        bool FilterTarget(IAttackable attackable)
        {
            if (attackable == attacker)
            {
                return false;
            }

            if (attackable is Monster { SummonedBy: null } or Destructible)
            {
                return true;
            }

            if (attackable is Monster { SummonedBy: not null } summoned)
            {
                return FilterTarget(summoned.SummonedBy);
            }

            if (attackable is Player { DuelRoom.State: DuelState.DuelStarted } targetPlayer
                && attacker is Player { DuelRoom.State: DuelState.DuelStarted } duelPlayer
                && targetPlayer.DuelRoom == duelPlayer.DuelRoom
                && targetPlayer.DuelRoom.IsDuelist(targetPlayer) && targetPlayer.DuelRoom.IsDuelist(duelPlayer))
            {
                return true;
            }

            if (attackable is Player { GuildWarContext.State: GuildWarState.Started } guildWarTarget
                && attacker is Player { GuildWarContext.State: GuildWarState.Started } guildWarAttacker
                && guildWarTarget.GuildWarContext == guildWarAttacker.GuildWarContext)
            {
                return true;
            }

            return false;
        }

        var explosionTargets = target.CurrentMap?
            .GetAttackablesInRange(target.Position, this.Radius)
            .Where(a => a.GetDistanceTo(target) <= this.Radius)
            .Where(FilterTarget) ?? [];
        if (!explosionTargets.Any())
        {
            return;
        }

        // Delay the explosion a little bit, so the client can show the hit values staggered
        await Task.Delay(100).ConfigureAwait(false);

        foreach (var explosionTarget in explosionTargets)
        {
            if (explosionTarget.IsActive())
            {
                // We just need to apply the damage, so we can resort to the bleeding damage method which has DamageAttributes.Undefined
                await explosionTarget.ApplyBleedingDamageAsync(attacker, explosionDamage).ConfigureAwait(false);
            }
        }
    }
}
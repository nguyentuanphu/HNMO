// <copyright file="FireScreamSkillPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Skills;
using HNMO.Pathfinding;

/// <summary>Lets a Fire Scream sometimes explode and hurt others around its target.</summary>
/// <remarks>Unconfirmed: the target itself isn't hurt again, a miss doesn't explode, and the shield takes no part.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.FireScreamSkillPlugIn_Name), Description = nameof(PlugInResources.FireScreamSkillPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7E2F9B4A-D6C1-4F8E-A3B5-21E8C7F9D541")]
public class FireScreamSkillPlugIn : IAreaSkillPlugIn
{
    private const short Mastery = 520;

    /// <inheritdoc />
    public virtual short Key => 78;

    /// <summary>Gets the damage of the explosion.</summary>
    /// <param name="attacker">Who uses the skill.</param>
    /// <param name="skillEntry">The learned skill.</param>
    /// <param name="hitDamage">The damage of the hit.</param>
    /// <returns>The damage.</returns>
    public static uint GetExplosionDamage(IAttacker attacker, SkillEntry skillEntry, uint hitDamage)
        => FireScream.GetExplosionDamage(hitDamage, skillEntry.Skill?.Number == Mastery ? (uint)Math.Max(0, skillEntry.CalculateValue()) : 0);

    /// <inheritdoc />
    public async ValueTask AfterTargetGotAttackedAsync(IAttacker attacker, IAttackable target, SkillEntry skillEntry, Point targetAreaCenter, HitInfo? hitInfo)
    {
        if (attacker is not Player player || hitInfo is not { TotalDamage: > 0 and var damage } || !FireScream.RollExplosion(player.Random))
        {
            return;
        }

        var explosion = GetExplosionDamage(attacker, skillEntry, damage);
        foreach (var other in SkillUse.GetEnemies(player, target.Position, FireScream.ExplosionRadius).Where(x => x != target && explosion > 0))
        {
            await other.TakeHitAsync(new(new HitInfo(explosion, 0, DamageAttributes.Undefined)), player).ConfigureAwait(false);
        }
    }
}

// <copyright file="DrainLifeSkillPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Skills;
using HNMO.Pathfinding;

/// <summary>Lets a Drain Life heal the player, unless it misses.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.DrainLifeSkillPlugIn_Name), Description = nameof(PlugInResources.DrainLifeSkillPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9A5A5671-3A8C-4C01-984F-1A8F8E0E7BDA")]
public class DrainLifeSkillPlugIn : IAreaSkillPlugIn
{
    /// <inheritdoc />
    public virtual short Key => 214;

    /// <inheritdoc />
    public ValueTask AfterTargetGotAttackedAsync(IAttacker attacker, IAttackable target, SkillEntry skillEntry, Point targetAreaCenter, HitInfo? hitInfo)
    {
        if (attacker is Player { Attributes: { } attributes } player && hitInfo is { TotalDamage: > 0 and var damage })
        {
            var (bonus, energy) = (attributes[Stats.DrainLifeStrBonusHealing], attributes[Stats.TotalEnergy]);
            var healing = target.Kind == CombatantKind.Player
                ? DrainLife.GetHealingByPlayer(bonus, energy, damage)
                : DrainLife.GetHealingByMonster(bonus, energy, target.Attributes[CombatAttribute.Level]);
            player.Heal((uint)Math.Max(0, healing));
        }

        return default;
    }
}

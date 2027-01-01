// <copyright file="AreaSkillHitAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Skills;

/// <summary>Hits a target which the client names after it used a skill on an area.</summary>
public class AreaSkillHitAction
{
    /// <summary>Hits a target. Nothing happens if the skill wasn't used there before.</summary>
    /// <param name="player">The player.</param>
    /// <param name="target">The target.</param>
    /// <param name="skill">The learned skill.</param>
    /// <param name="animationCounter">The number which the client gave to the use of the skill.</param>
    /// <returns>The task.</returns>
    public async ValueTask AttackTargetAsync(Player player, IAttackable target, SkillEntry skill, byte animationCounter = 0)
    {
        if (skill.Skill is { SkillType: SkillType.AreaSkillExplicitHits } definition
            && CastleSiegeSkillSwitch.CanUseSkill(player, definition)
            && SkillUse.CanAttack(player, target, byte.MaxValue)
            && player.SkillHitValidator.IsTargetInArea((ushort)definition.Number, target.Position, animationCounter))
        {
            await SkillUse.HitAsync(player, target, skill, target.Position, false).ConfigureAwait(false);
        }
    }
}

// <copyright file="TargetedSkillAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Skills;

/// <summary>Uses a skill on a target.</summary>
public class TargetedSkillAction
{
    private static readonly TargetedSkillDefaultPlugin DefaultPlugIn = new();

    /// <summary>Uses a skill. The plug-in of the skill does it, or the one of the skill which it replaces, or the default one.</summary>
    /// <param name="player">The player.</param>
    /// <param name="target">The target.</param>
    /// <param name="skillId">The number of the skill.</param>
    /// <returns>The task.</returns>
    public async ValueTask PerformSkillAsync(Player player, IAttackable target, ushort skillId)
    {
        if (player.SkillList?.GetSkill(skillId)?.Skill is { } skill)
        {
            if (!CastleSiegeSkillSwitch.CanUseSkill(player, skill)
                || !await SkillUse.IsInTimeAsync(player, skill).ConfigureAwait(false))
            {
                return;
            }
        }

        // Force and Force Wave share a plug-in, which can only have one number.
        var key = (short)skillId == ForceSkillAction.ForceWave ? new ForceSkillAction().Key : (short)skillId;
        var plugIn = player.GameContext.PlugInManager.GetStrategy<short, ITargetedSkillPlugin>(key)
            ?? SkillUse.FindStrategy<ITargetedSkillPlugin>(player, player.SkillList?.GetSkill(skillId)?.Skill)
            ?? DefaultPlugIn;
        await plugIn.PerformSkillAsync(player, target, skillId).ConfigureAwait(false);
    }
}

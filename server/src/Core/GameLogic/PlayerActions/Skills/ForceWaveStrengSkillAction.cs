// <copyright file="ForceWaveStrengSkillAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Performs the strengthened Force Wave. The player must have learned Force Wave.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ForceWaveStrengSkillAction_Name), Description = nameof(PlugInResources.ForceWaveStrengSkillAction_Description), ResourceType = typeof(PlugInResources))]
[Guid("9072ce9c-1482-4838-ba0a-4c312062e090")]
public class ForceWaveStrengSkillAction : ForceSkillAction
{
    /// <inheritdoc />
    public override short Key => 509;

    /// <inheritdoc />
    public override ValueTask PerformSkillAsync(Player player, IAttackable target, ushort skillId)
        => player.SkillList?.ContainsSkill((ushort)ForceWave) is true ? base.PerformSkillAsync(player, target, skillId) : default;
}

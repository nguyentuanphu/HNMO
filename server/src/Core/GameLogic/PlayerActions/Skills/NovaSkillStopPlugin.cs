// <copyright file="NovaSkillStopPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Releases a charged Nova.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.NovaSkillStopPlugin_Name), Description = nameof(PlugInResources.NovaSkillStopPlugin_Description), ResourceType = typeof(PlugInResources))]
[Guid("3cb98892-b3ce-42de-8956-5ed5625c6285")]
public class NovaSkillStopPlugin : TargetedSkillPluginBase
{
    /// <inheritdoc />
    public override short Key => NovaSkillStartPlugin.Nova;

    /// <inheritdoc />
    public override ValueTask PerformSkillAsync(Player player, IAttackable target, ushort skillId)
    {
        player.ReleaseCharge(target == player ? null : target.Id);
        return default;
    }
}

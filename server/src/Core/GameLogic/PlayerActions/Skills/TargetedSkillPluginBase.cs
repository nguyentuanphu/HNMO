// <copyright file="TargetedSkillPluginBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using HNMO.GameLogic.PlugIns;

/// <summary>The base of the plug-ins for skills which are used on a target.</summary>
public abstract class TargetedSkillPluginBase : ITargetedSkillPlugin
{
    /// <inheritdoc />
    public abstract short Key { get; }

    /// <inheritdoc />
    public abstract ValueTask PerformSkillAsync(Player player, IAttackable target, ushort skillId);
}

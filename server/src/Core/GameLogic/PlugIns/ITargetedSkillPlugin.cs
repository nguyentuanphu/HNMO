// <copyright file="ITargetedSkillPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Performs one skill which is used on a target. The key is the number of the skill.</summary>
[Guid("744CD623-1811-46EE-ABB2-2E9C016F0102")]
[PlugInPoint("Targeted skill plugins", "Performs skills which are used on a target.")]
public interface ITargetedSkillPlugin : IStrategyPlugIn<short>
{
    /// <summary>Performs the skill.</summary>
    /// <param name="player">The player.</param>
    /// <param name="target">The target which the client named.</param>
    /// <param name="skillId">The number of the skill.</param>
    /// <returns>The task.</returns>
    ValueTask PerformSkillAsync(Player player, IAttackable target, ushort skillId);
}

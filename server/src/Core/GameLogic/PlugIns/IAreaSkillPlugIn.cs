// <copyright file="IAreaSkillPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.Pathfinding;

/// <summary>Adds something to the hits of one skill. The key is the number of the skill.</summary>
[Guid("BAE1E31E-08EA-4B77-BE0E-89DECD9EAA29")]
[PlugInPoint("Area skill plugins", "Adds something to the hits of a skill.")]
public interface IAreaSkillPlugIn : IStrategyPlugIn<short>
{
    /// <summary>Is called after a target was attacked with the skill.</summary>
    /// <param name="attacker">Who attacked.</param>
    /// <param name="target">The target.</param>
    /// <param name="skillEntry">The learned skill.</param>
    /// <param name="targetAreaCenter">The place at which the skill was aimed.</param>
    /// <param name="hitInfo">The hit, if there was one. It can be a miss.</param>
    /// <returns>The task.</returns>
    ValueTask AfterTargetGotAttackedAsync(IAttacker attacker, IAttackable target, SkillEntry skillEntry, Point targetAreaCenter, HitInfo? hitInfo);
}

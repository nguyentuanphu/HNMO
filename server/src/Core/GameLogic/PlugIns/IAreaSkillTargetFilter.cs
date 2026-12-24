// <copyright file="IAreaSkillTargetFilter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.Pathfinding;

/// <summary>A plug-in which decides which targets an area skill reaches. Its key is the number of the skill.</summary>
[Guid("CD813E47-A926-48E1-A63F-9A80121CDBE9")]
[PlugInPoint("Area skill target filter", "Decides which targets a skill reaches.")]
public interface IAreaSkillTargetFilter : IStrategyPlugIn<short>
{
    /// <summary>Determines whether the skill reaches a target.</summary>
    /// <param name="attacker">Who attacks.</param>
    /// <param name="target">The target.</param>
    /// <param name="targetAreaCenter">The place at which the skill is aimed.</param>
    /// <param name="rotation">The rotation of the attacker.</param>
    /// <returns><c>true</c>, if it does.</returns>
    bool IsTargetWithinBounds(ILocateable attacker, ILocateable target, Point targetAreaCenter, byte rotation);
}

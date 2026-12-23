// <copyright file="IShowAreaSkillAnimationPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

using HNMO.DataModel.Configuration;
using HNMO.Pathfinding;

/// <summary>Shows skills which are used on an area.</summary>
public interface IShowAreaSkillAnimationPlugIn : IViewPlugIn
{
    /// <summary>Shows a skill.</summary>
    /// <param name="player">Who uses it.</param>
    /// <param name="skill">The skill.</param>
    /// <param name="point">The place.</param>
    /// <param name="rotation">The rotation.</param>
    /// <returns>The task.</returns>
    ValueTask ShowAreaSkillAnimationAsync(Player player, Skill skill, Point point, byte rotation);
}

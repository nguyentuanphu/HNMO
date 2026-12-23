// <copyright file="IIllusionTempleSkillPointUpdateViewPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MiniGames;

/// <summary>Shows the points for skills in the Illusion Temple.</summary>
public interface IIllusionTempleSkillPointUpdateViewPlugin : IViewPlugIn
{
    /// <summary>Shows the points.</summary>
    /// <param name="skillPoints">The points.</param>
    /// <returns>The task.</returns>
    ValueTask UpdateSkillPointsAsync(byte skillPoints);
}

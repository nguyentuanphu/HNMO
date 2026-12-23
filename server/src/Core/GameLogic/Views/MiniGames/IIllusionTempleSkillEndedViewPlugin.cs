// <copyright file="IIllusionTempleSkillEndedViewPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MiniGames;

/// <summary>Shows that a skill of the Illusion Temple has ended.</summary>
public interface IIllusionTempleSkillEndedViewPlugin : IViewPlugIn
{
    /// <summary>Shows that the skill has ended.</summary>
    /// <param name="skillNumber">The number of the skill.</param>
    /// <param name="objectId">The id of the player on whom it was.</param>
    /// <returns>The task.</returns>
    ValueTask ShowSkillEndedAsync(ushort skillNumber, ushort objectId);
}

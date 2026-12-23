// <copyright file="IIllusionTempleSkillUsageResultViewPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MiniGames;

/// <summary>Shows that a skill of the Illusion Temple is used.</summary>
public interface IIllusionTempleSkillUsageResultViewPlugin : IViewPlugIn
{
    /// <summary>Shows whether the skill was used.</summary>
    /// <param name="success">Whether it was used.</param>
    /// <param name="skillNumber">The number of the skill.</param>
    /// <param name="sourceId">The id of the player who uses it.</param>
    /// <param name="targetId">The id of the target.</param>
    /// <returns>The task.</returns>
    ValueTask ShowSkillUsageResultAsync(bool success, ushort skillNumber, ushort sourceId, ushort targetId);
}

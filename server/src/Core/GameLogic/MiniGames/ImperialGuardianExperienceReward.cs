// <copyright file="ImperialGuardianExperienceReward.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>The experience for players up to a level, when the last zone of the Imperial Guardian is won.</summary>
public class ImperialGuardianExperienceReward
{
    /// <summary>Gets or sets the highest level of a player, together with its master level.</summary>
    public int MaximumPlayerLevel { get; set; }

    /// <summary>Gets or sets the experience.</summary>
    public int Experience { get; set; }
}

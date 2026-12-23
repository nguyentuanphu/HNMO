// <copyright file="IShowIllusionTempleUserCountViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MiniGames;

/// <summary>Shows how many players are in the Illusion Temples.</summary>
public interface IShowIllusionTempleUserCountViewPlugIn : IViewPlugIn
{
    /// <summary>Shows the numbers.</summary>
    /// <param name="userCounts">The number of players in each temple, beginning with the first one.</param>
    /// <returns>The task.</returns>
    ValueTask ShowUserCountAsync(IReadOnlyList<int> userCounts);
}

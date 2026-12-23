// <copyright file="IIllusionTempleScoreTableViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MiniGames;

using HNMO.GameLogic.MiniGames;

/// <summary>Shows the result of a game in the Illusion Temple.</summary>
public interface IIllusionTempleScoreTableViewPlugIn : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="alliedForcesPoints">The points of the allied forces.</param>
    /// <param name="illusionForcesPoints">The points of the forces of the illusion.</param>
    /// <param name="players">The players with the number of their class and their experience.</param>
    /// <returns>The task.</returns>
    ValueTask ShowScoreTableAsync(byte alliedForcesPoints, byte illusionForcesPoints, IReadOnlyCollection<(string Name, byte MapNumber, IllusionTempleTeam Team, byte CharacterClass, int AddedExperience)> players);
}

// <copyright file="IMapExperienceRule.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.DropRules;

/// <summary>
/// A rule of a plug-in which changes the experience of the kills on a map, for every player in the same way.
/// </summary>
public interface IMapExperienceRule
{
    /// <summary>
    /// Gets the factor for the experience of a kill at this moment.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="mapNumber">The number of the map.</param>
    /// <returns>The factor; 1 for no change.</returns>
    double GetExperienceFactor(IGameContext gameContext, short mapNumber);
}

// <copyright file="IIllusionTempleStateViewPlugin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MiniGames;

using HNMO.GameLogic.MiniGames;

/// <summary>Shows the points and the own team in the Illusion Temple.</summary>
public interface IIllusionTempleStateViewPlugin : IViewPlugIn
{
    /// <summary>Shows the points and the team. Unconfirmed: how the carrier of the relic is given, because the specification cuts the parameters off after the team.</summary>
    /// <param name="remainingTime">The time which is left.</param>
    /// <param name="alliedForcesPoints">The points of the allied forces.</param>
    /// <param name="illusionForcesPoints">The points of the forces of the illusion.</param>
    /// <param name="ownTeam">The team of the player who sees it.</param>
    /// <param name="teamMates">Where the others of this team are.</param>
    /// <param name="relicCarrier">Who carries the relic, and where; <c>null</c> if nobody does.</param>
    /// <returns>The task.</returns>
    ValueTask UpdateStateAsync(TimeSpan remainingTime, byte alliedForcesPoints, byte illusionForcesPoints, IllusionTempleTeam ownTeam, IReadOnlyCollection<(ushort PlayerId, byte MapNumber, byte PositionX, byte PositionY)> teamMates, (ushort PlayerId, byte PositionX, byte PositionY)? relicCarrier);
}

// <copyright file="ICastleSiegeLifeStoneStatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// Shows life stones.
/// </summary>
public interface ICastleSiegeLifeStoneStatePlugIn : IViewPlugIn
{
    /// <summary>Shows how far a life stone is built.</summary>
    /// <param name="npcId">The number of the life stone on the map.</param>
    /// <param name="buildTime">How far it is built, as a step from 0 to 5.</param>
    /// <returns>The task.</returns>
    ValueTask ShowLifeStoneBuildTimeAsync(ushort npcId, byte buildTime);
}

// <copyright file="ICastleSiegeMiniMapPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>Shows the small map on which a leader sees the siege.</summary>
public interface ICastleSiegeMiniMapPlugIn : IViewPlugIn
{
    /// <summary>Shows where the players of the own side are. An empty list is shown too, because the client clears its map with it.</summary>
    /// <param name="players">The players.</param>
    /// <returns>The task.</returns>
    ValueTask ShowPlayerPositionsAsync(IReadOnlyList<CastleSiegeMiniMapPlayerInfo> players);

    /// <summary>Shows where gates and statues stand.</summary>
    /// <param name="npcs">The gates and statues.</param>
    /// <returns>The task.</returns>
    ValueTask ShowNpcPositionsAsync(IReadOnlyList<CastleSiegeMiniMapNpcInfo> npcs);
}

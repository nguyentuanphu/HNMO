// <copyright file="INewPlayersInScopePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

/// <summary>Shows players who come into view.</summary>
public interface INewPlayersInScopePlugIn : IViewPlugIn
{
    /// <summary>Shows the players. The player of the view can be one of them.</summary>
    /// <param name="newObjects">The players.</param>
    /// <param name="isSpawned">If set to <c>true</c>, they have just come to the map.</param>
    /// <returns>The task.</returns>
    ValueTask NewPlayersInScopeAsync(IEnumerable<Player> newObjects, bool isSpawned = true);
}

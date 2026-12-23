// <copyright file="IAssignPlayersToGensPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Gens;

/// <summary>Shows to which gens other players belong.</summary>
public interface IAssignPlayersToGensPlugIn : IViewPlugIn
{
    /// <summary>Shows the gens of players.</summary>
    /// <param name="players">The players. Those who have left their gens are shown too, so that the client forgets it.</param>
    /// <returns>The task.</returns>
    ValueTask AssignPlayersToGensAsync(ICollection<Player> players);
}

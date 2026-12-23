// <copyright file="IShowShopsOfPlayersPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.PlayerShop;

/// <summary>
/// Shows which players have an open shop.
/// </summary>
public interface IShowShopsOfPlayersPlugIn : IViewPlugIn
{
    /// <summary>Shows the shops.</summary>
    /// <param name="playersWithShop">The players.</param>
    /// <returns>The task.</returns>
    ValueTask ShowShopsOfPlayersAsync(ICollection<Player> playersWithShop);
}

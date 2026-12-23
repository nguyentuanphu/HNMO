// <copyright file="IPlayerShopClosedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.PlayerShop;

/// <summary>
/// Shows that the shop of a player is closed.
/// </summary>
public interface IPlayerShopClosedPlugIn : IViewPlugIn
{
    /// <summary>Shows it.</summary>
    /// <param name="playerWithClosedShop">The player.</param>
    /// <returns>The task.</returns>
    ValueTask PlayerShopClosedAsync(Player playerWithClosedShop);
}

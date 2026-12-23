// <copyright file="IPlayerShopOpenedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.PlayerShop;

/// <summary>
/// Shows that the shop of a player is open.
/// </summary>
public interface IPlayerShopOpenedPlugIn : IViewPlugIn
{
    /// <summary>Shows it.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    ValueTask PlayerShopOpenedAsync(Player player);

    /// <summary>Shows that the own shop wasn't opened.</summary>
    /// <returns>The task.</returns>
    ValueTask PlayerShopOpenFailedAsync();
}

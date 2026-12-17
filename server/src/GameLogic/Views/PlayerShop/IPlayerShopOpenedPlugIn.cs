// <copyright file="IPlayerShopOpenedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.PlayerShop;

/// <summary>
/// Interface of a view whose implementation informs about an opened player shop.
/// </summary>
public interface IPlayerShopOpenedPlugIn : IViewPlugIn
{
    /// <summary>
    /// A player opened his shop.
    /// </summary>
    /// <param name="player">The player who opened the shop.</param>
    ValueTask PlayerShopOpenedAsync(Player player);

    /// <summary>
    /// Notifies the player that opening his personal shop failed.
    /// </summary>
    ValueTask PlayerShopOpenFailedAsync();
}
// <copyright file="IShowShopItemListPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.PlayerShop;

/// <summary>
/// Shows the items in the shop of a player.
/// </summary>
public interface IShowShopItemListPlugIn : IViewPlugIn
{
    /// <summary>Shows the items.</summary>
    /// <param name="requestedPlayer">The player with the shop.</param>
    /// <param name="isUpdate">Whether the list is already shown and has changed.</param>
    /// <returns>The task.</returns>
    ValueTask ShowShopItemListAsync(Player requestedPlayer, bool isUpdate);
}

// <copyright file="IShowShopItemListPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.PlayerShop;

/// <summary>
/// Interface of a view whose implementation informs about the shop item list which was requested by the player previously.
/// </summary>
public interface IShowShopItemListPlugIn : IViewPlugIn
{
    /// <summary>
    /// Shows the shop item list of the requested players shop.
    /// </summary>
    /// <param name="requestedPlayer">The requested player.</param>
    /// <param name="isUpdate">If set to <c>true</c>, the sent list is an update of an already received list, e.g. after an item has been sold.</param>
    ValueTask ShowShopItemListAsync(Player requestedPlayer, bool isUpdate);

    /// <summary>
    /// Informs the requesting client that the store item list request was refused or the store is closed.
    /// </summary>
    /// <param name="requestedPlayer">The requested player.</param>
    ValueTask ShowShopItemListFailedAsync(Player requestedPlayer) => ValueTask.CompletedTask;
}
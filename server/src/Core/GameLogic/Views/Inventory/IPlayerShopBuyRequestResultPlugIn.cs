// <copyright file="IPlayerShopBuyRequestResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Inventory;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows the result of buying from the shop of a player.
/// </summary>
public interface IPlayerShopBuyRequestResultPlugIn : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="seller">The seller, if known.</param>
    /// <param name="result">The result.</param>
    /// <param name="item">The bought item; <c>null</c> if it failed.</param>
    /// <returns>The task.</returns>
    ValueTask ShowResultAsync(IIdentifiable? seller, ItemBuyResult result, Item? item);
}

// <copyright file="IItemSoldByPlayerShopPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Inventory;

/// <summary>
/// Shows that somebody has bought an item from the own shop.
/// </summary>
public interface IItemSoldByPlayerShopPlugIn : IViewPlugIn
{
    /// <summary>Shows the sale.</summary>
    /// <param name="slot">The slot in which the item was.</param>
    /// <param name="buyer">The buyer.</param>
    /// <returns>The task.</returns>
    ValueTask ItemSoldByPlayerShopAsync(byte slot, Player buyer);
}

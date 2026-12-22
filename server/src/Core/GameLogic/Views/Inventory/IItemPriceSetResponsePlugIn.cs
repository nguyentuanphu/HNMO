// <copyright file="IItemPriceSetResponsePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Inventory;

using HNMO.GameLogic.Views.PlayerShop;

/// <summary>
/// Shows the result of setting a price in the own shop.
/// </summary>
public interface IItemPriceSetResponsePlugIn : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="itemSlot">The slot of the item.</param>
    /// <param name="result">The result.</param>
    /// <returns>The task.</returns>
    ValueTask ItemPriceSetResponseAsync(byte itemSlot, ItemPriceResult result);
}

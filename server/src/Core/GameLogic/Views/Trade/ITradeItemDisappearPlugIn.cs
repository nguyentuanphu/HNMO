// <copyright file="ITradeItemDisappearPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Trade;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows that the other player takes items back.
/// </summary>
public interface ITradeItemDisappearPlugIn : IViewPlugIn
{
    /// <summary>Removes an item from the view.</summary>
    /// <param name="fromSlot">The slot in the trade window.</param>
    /// <param name="item">The item.</param>
    /// <returns>The task.</returns>
    ValueTask TradeItemDisappearAsync(byte fromSlot, Item item);
}

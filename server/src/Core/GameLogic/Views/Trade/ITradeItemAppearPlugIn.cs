// <copyright file="ITradeItemAppearPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Trade;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows items which the other player offers.
/// </summary>
public interface ITradeItemAppearPlugIn : IViewPlugIn
{
    /// <summary>Shows a new item.</summary>
    /// <param name="toSlot">The slot in the trade window.</param>
    /// <param name="item">The item.</param>
    /// <returns>The task.</returns>
    ValueTask TradeItemAppearAsync(byte toSlot, Item item);
}

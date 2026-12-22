// <copyright file="ITradeFinishedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Trade;

/// <summary>
/// Shows the end of a trade.
/// </summary>
public interface ITradeFinishedPlugIn : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="tradeResult">The result.</param>
    /// <returns>The task.</returns>
    ValueTask TradeFinishedAsync(TradeResult tradeResult);
}

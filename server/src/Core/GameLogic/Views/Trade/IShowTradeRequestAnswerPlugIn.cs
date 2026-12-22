// <copyright file="IShowTradeRequestAnswerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Trade;

/// <summary>
/// Shows the answer to a trade request.
/// </summary>
public interface IShowTradeRequestAnswerPlugIn : IViewPlugIn
{
    /// <summary>Shows the answer.</summary>
    /// <param name="tradeAccepted">If set to <c>true</c>, the other player has accepted.</param>
    /// <returns>The task.</returns>
    ValueTask ShowTradeRequestAnswerAsync(bool tradeAccepted);
}

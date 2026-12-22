// <copyright file="ISetTradeMoneyPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Trade;

/// <summary>
/// Shows the money which the other player offers.
/// </summary>
public interface ISetTradeMoneyPlugIn : IViewPlugIn
{
    /// <summary>Shows the amount.</summary>
    /// <param name="moneyAmount">The amount.</param>
    /// <returns>The task.</returns>
    ValueTask SetTradeMoneyAsync(uint moneyAmount);
}

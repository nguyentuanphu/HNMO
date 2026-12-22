// <copyright file="IRequestedTradeMoneyHasBeenSetPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Trade;

/// <summary>
/// Confirms the own money of a trade.
/// </summary>
public interface IRequestedTradeMoneyHasBeenSetPlugIn : IViewPlugIn
{
    /// <summary>Shows that the money was set.</summary>
    /// <returns>The task.</returns>
    ValueTask RequestedTradeMoneyHasBeenSetAsync();
}

// <copyright file="TradeCancelAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Trade;

/// <summary>Cancels a trade.</summary>
public class TradeCancelAction : BaseTradeAction
{
    /// <summary>Cancels the trade of a player. Both get back what they have offered.</summary>
    /// <param name="trader">The player.</param>
    /// <returns>The task.</returns>
    public ValueTask CancelTradeAsync(ITrader trader)
        => trader is Player { TradeSession: { } session } player ? CancelTradeAsync(player, session) : default;
}

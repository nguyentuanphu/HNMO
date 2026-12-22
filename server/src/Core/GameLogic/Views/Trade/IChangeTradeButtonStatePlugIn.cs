// <copyright file="IChangeTradeButtonStatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Trade;

/// <summary>
/// Shows the trade button of the other player.
/// </summary>
public interface IChangeTradeButtonStatePlugIn : IViewPlugIn
{
    /// <summary>Shows the new state.</summary>
    /// <param name="state">The state.</param>
    /// <returns>The task.</returns>
    ValueTask ChangeTradeButtonStateAsync(TradeButtonState state);
}

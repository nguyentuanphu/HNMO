// <copyright file="IShowTradeRequestPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Trade;

/// <summary>Asks the player whether to trade.</summary>
public interface IShowTradeRequestPlugIn : IViewPlugIn
{
    /// <summary>Shows who asks.</summary>
    /// <param name="requester">The one who asks.</param>
    /// <returns>The task.</returns>
    ValueTask ShowTradeRequestAsync(ITrader requester);
}

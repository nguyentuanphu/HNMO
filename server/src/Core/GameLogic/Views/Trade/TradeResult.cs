// <copyright file="TradeResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Trade;

/// <summary>
/// The results of a trade.
/// </summary>
public enum TradeResult
{
    /// <summary>The trade was cancelled.</summary>
    Cancelled,

    /// <summary>The trade succeeded.</summary>
    Success,

    /// <summary>The items don't fit into an inventory.</summary>
    FailedByFullInventory,

    /// <summary>The trade took too long.</summary>
    TimedOut,

    /// <summary>An item can't be traded.</summary>
    FailedByItemsNotAllowedToTrade,
}

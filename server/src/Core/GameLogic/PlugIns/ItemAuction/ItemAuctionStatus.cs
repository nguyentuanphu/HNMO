// <copyright file="ItemAuctionStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemAuction;

/// <summary>Lifecycle status of an item auction.</summary>
public enum ItemAuctionStatus
{
    /// <summary>The auction is open for bids.</summary>
    Active = 0,

    /// <summary>The auction ended with at least one bid and has been settled.</summary>
    Settled = 1,

    /// <summary>The auction ended with zero bids and its item was queued for return to the seller.</summary>
    ExpiredNoBids = 2,

    /// <summary>The auction was cancelled by the seller while it had zero bids.</summary>
    Cancelled = 3,
}

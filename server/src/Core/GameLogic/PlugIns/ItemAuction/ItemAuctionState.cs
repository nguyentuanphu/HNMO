// <copyright file="ItemAuctionState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemAuction;

/// <summary>Persistent state document for <see cref="ItemAuctionService"/> inside <see cref="IHnmoStateStore"/>.</summary>
public sealed class ItemAuctionState
{
    /// <summary>Gets or sets all auction records.</summary>
    public List<ItemAuctionRecord> Auctions { get; set; } = [];

    /// <summary>Gets or sets in-flight auction creations recorded before deducting the seller's item and fee.</summary>
    public List<ItemAuctionPendingCreate> PendingCreates { get; set; } = [];

    /// <summary>Gets or sets in-flight bids recorded before deducting the bidder's funds.</summary>
    public List<ItemAuctionPendingBid> PendingBids { get; set; } = [];

    /// <summary>Gets or sets pending item deliveries waiting to be claimed.</summary>
    public List<ItemAuctionPendingDelivery> PendingDeliveries { get; set; } = [];

    /// <summary>Gets or sets pending Zen and coin payouts waiting to be claimed.</summary>
    public List<ItemAuctionPendingPayout> PendingPayouts { get; set; } = [];

    /// <summary>Gets or sets recent activity log entries for creations, bids, cancellations, and settlements.</summary>
    public List<string> ActivityLog { get; set; } = [];

    /// <summary>Gets or sets applied operation references for idempotency.</summary>
    public HashSet<string> AppliedOperationRefs { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets account logins whose claim processing is halted after an uncertain commit outcome.</summary>
    public HashSet<string> AccountsWithUncertainCommit { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

// <copyright file="MarketPendingPurchase.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

/// <summary>
/// Durable purchase-in-progress reservation recorded before taking buyer payment so startup and
/// periodic reconciliation can either finalize delivery/payout or restore the claimed listing.
/// </summary>
public sealed class MarketPendingPurchase
{
    /// <summary>Gets or sets the unique purchase attempt identifier (also used as the Zen AssetOperation id).</summary>
    public Guid AttemptId { get; set; }

    /// <summary>Gets or sets the buyer account login name.</summary>
    public string BuyerLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the claimed listing snapshot.</summary>
    public MarketListing Listing { get; set; } = new();

    /// <summary>Gets or sets the listing currency at claim time.</summary>
    public MarketCurrency Currency { get; set; }

    /// <summary>Gets or sets the gross listing price at claim time.</summary>
    public int Price { get; set; }

    /// <summary>Gets or sets the computed market fee at claim time.</summary>
    public int FeeAmount { get; set; }

    /// <summary>Gets or sets the computed net seller payout at claim time.</summary>
    public int NetAmount { get; set; }

    /// <summary>Gets or sets the purchase origin (<c>game</c> or <c>website</c>).</summary>
    public string Source { get; set; } = "game";

    /// <summary>Gets or sets the buyer coin debit receipt reference (empty for Zen purchases proved by <see cref="AttemptId"/>).</summary>
    public string PaymentReference { get; set; } = string.Empty;

    /// <summary>Gets or sets the UTC timestamp when the pending purchase was recorded.</summary>
    public DateTime CreatedAtUtc { get; set; }
}

// <copyright file="MarketPendingPurchase.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

/// <summary>
/// Durable reservation persisted when a claimed purchase enters an uncertain payment state
/// (for example, when a coordinated shared-coin debit loses connectivity after claiming the listing).
/// </summary>
public sealed class MarketPendingPurchase
{
    /// <summary>Gets or sets the unique debit attempt identifier.</summary>
    public Guid AttemptId { get; set; }

    /// <summary>Gets or sets the buyer account login name.</summary>
    public string BuyerLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the claimed listing snapshot.</summary>
    public MarketListing Listing { get; set; } = new();

    /// <summary>Gets or sets the listing currency at claim time.</summary>
    public MarketCurrency Currency { get; set; }

    /// <summary>Gets or sets the gross listing price at claim time.</summary>
    public long Price { get; set; }

    /// <summary>Gets or sets the computed market fee at claim time.</summary>
    public int FeeAmount { get; set; }

    /// <summary>Gets or sets the computed net seller payout at claim time.</summary>
    public int NetAmount { get; set; }

    /// <summary>Gets or sets the UTC timestamp when the pending reservation was persisted.</summary>
    public DateTime CreatedAtUtc { get; set; }
}

// <copyright file="MarketPendingPurchase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

/// <summary>Durable reservation record for an in-flight market purchase.</summary>
public sealed class MarketPendingPurchase
{
    /// <summary>Gets or sets the unique operation/receipt reference for this purchase.</summary>
    public string ReferenceId { get; set; } = string.Empty;

    /// <summary>Gets or sets the reserved listing identifier.</summary>
    public string ListingId { get; set; } = string.Empty;

    /// <summary>Gets or sets the buyer account login name.</summary>
    public string BuyerLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the seller account login name.</summary>
    public string SellerLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the canonical currency name.</summary>
    public string Currency { get; set; } = "Zen";

    /// <summary>Gets or sets the gross buyer price.</summary>
    public long Price { get; set; }

    /// <summary>Gets or sets the seller net payout.</summary>
    public long NetPayout { get; set; }

    /// <summary>Gets or sets a value indicating whether payment has already been dispatched (outcome may be pending).</summary>
    public bool PaymentDispatched { get; set; }

    /// <summary>Gets or sets the UTC timestamp when the purchase was reserved.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Gets or sets the earliest UTC timestamp when recovery should re-check durable proof.</summary>
    public DateTime? NextCheckAtUtc { get; set; }
}

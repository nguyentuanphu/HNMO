// <copyright file="MarketPendingDelivery.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

using System.IO;
using System.Text.Json;

/// <summary>
/// An item awaiting delivery to an account's in-game bag (bought item, canceled listing, or expired listing).
/// </summary>
public sealed class MarketPendingDelivery
{
    /// <summary>Gets or sets the delivery identifier.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the recipient account login name.</summary>
    public string RecipientLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the item snapshot.</summary>
    public MarketItemSnapshot Item { get; set; } = new();

    /// <summary>Gets or sets origin reason (<c>Purchased</c>, <c>Canceled</c>, <c>Expired</c>).</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>Gets or sets UTC timestamp.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Gets or sets the listing of a purchase (K3: a bought item found bound is refunded by it).</summary>
    public string ListingId { get; set; } = string.Empty;

    /// <summary>Gets or sets the currency the buyer paid; <c>null</c> when not a purchase or made before.</summary>
    public MarketCurrency? PaidCurrency { get; set; }

    /// <summary>Gets or sets how much the buyer paid (the listing price).</summary>
    public long PaidAmount { get; set; }

    /// <summary>Gets or sets the seller's login of a purchase.</summary>
    public string SellerLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets when a claim first tried to give the held item (K3); <c>null</c> before any try.</summary>
    public DateTime? GiveAttemptedAtUtc { get; set; }
}

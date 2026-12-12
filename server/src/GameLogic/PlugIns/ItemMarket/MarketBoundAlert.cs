// <copyright file="MarketBoundAlert.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

/// <summary>
/// K3: a paid market sale whose item turned out bound and which couldn't be undone inside the market (a coin price paid
/// to the seller at the buy, a Zen payout already claimed, or no payment found). Nothing was refunded: the item stays
/// held and the seller's unclaimed payout, if any, is frozen with it until an admin settles the sale.
/// </summary>
public sealed class MarketBoundAlert
{
    /// <summary>Gets or sets the alert id (the buyer's delivery id).</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the reason code: <c>CoinPrice</c>, <c>PayoutClaimed</c> or <c>NoPaymentFound</c>.</summary>
    public string ReasonCode { get; set; } = string.Empty;

    /// <summary>Gets or sets the listing id; empty when not known.</summary>
    public string ListingId { get; set; } = string.Empty;

    /// <summary>Gets or sets the buyer's login.</summary>
    public string BuyerLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the seller's login; empty when not known.</summary>
    public string SellerLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the price's currency; <c>null</c> when the payment wasn't found.</summary>
    public MarketCurrency? Currency { get; set; }

    /// <summary>Gets or sets what the buyer paid; 0 when the payment wasn't found.</summary>
    public long Amount { get; set; }

    /// <summary>Gets or sets when the sale was frozen.</summary>
    public DateTime AtUtc { get; set; }

    /// <summary>Gets or sets the buyer's delivery, frozen: its held item stays held. <c>null</c> once returned.</summary>
    public MarketPendingDelivery? Delivery { get; set; }

    /// <summary>Gets or sets the seller's unclaimed Zen payout, frozen; <c>null</c> when there was none or it was released.</summary>
    public MarketPendingZen? FrozenPayout { get; set; }

    /// <summary>Gets or sets the login the item was returned to by an admin; empty while it is frozen.</summary>
    public string ItemReturnedTo { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether an admin released the frozen payout to the seller.</summary>
    public bool PayoutReleased { get; set; }

    /// <summary>Gets or sets the login the frozen payout was released to; empty while it is frozen.</summary>
    public string PayoutReleasedTo { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the login which has the payout by its own claim (or the coins at the buy); empty when nobody has it.
    /// While the alert is open, the item doesn't go back to that account (SF-B).
    /// </summary>
    public string PayoutClaimedBy { get; set; } = string.Empty;

    /// <summary>Gets or sets when an admin marked the alert settled; <c>null</c> while it is open.</summary>
    public DateTime? SettledAtUtc { get; set; }

    /// <summary>Gets or sets the admin who settled it.</summary>
    public string SettledBy { get; set; } = string.Empty;
}

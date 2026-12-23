// <copyright file="MarketStoreData.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

using System.IO;
using System.Text.Json;

/// <summary>
/// Root store document saved under key <c>itemMarket</c> in <see cref="HnmoStateStore"/>.
/// </summary>
public sealed class MarketStoreData
{
    /// <summary>Gets or sets active escrowed listings.</summary>
    public List<MarketListing> Listings { get; set; } = [];

    /// <summary>Gets or sets purchases in progress recorded before buyer payment for crash reconciliation.</summary>
    public List<MarketPendingPurchase> PendingPurchases { get; set; } = [];

    /// <summary>Gets or sets items awaiting in-game bag delivery.</summary>
    public List<MarketPendingDelivery> PendingDeliveries { get; set; } = [];

    /// <summary>Gets or sets net Zen payouts awaiting collection.</summary>
    public List<MarketPendingZen> PendingZen { get; set; } = [];

    /// <summary>Gets or sets net coin payouts owed to sellers after a transient payout failure.</summary>
    public List<MarketPendingCoinPayout> PendingCoinPayouts { get; set; } = [];

    /// <summary>Gets or sets the accounts (login names) which paid the seller access fee (they may buy too).</summary>
    public List<string> AccessPaid { get; set; } = [];

    /// <summary>Gets or sets the accounts (login names) which paid the buyer access fee.</summary>
    public List<string> BuyerAccessPaid { get; set; } = [];

    /// <summary>Gets or sets newest-first audit log entries.</summary>
    public List<MarketAuditEntry> AuditLog { get; set; } = [];

    /// <summary>
    /// Gets or sets deliveries of held items found bound with nobody to give them back to (K3: no holder recorded, or no
    /// payment found to refund). They block nothing; an admin returns them (market admin page).
    /// </summary>
    public List<MarketPendingDelivery> StuckBoundDeliveries { get; set; } = [];

    /// <summary>
    /// Gets or sets the paid sales found bound which couldn't be undone inside the market (K3): frozen, nothing refunded,
    /// for an admin to settle (market admin page).
    /// </summary>
    public List<MarketBoundAlert> BoundAlerts { get; set; } = [];
}

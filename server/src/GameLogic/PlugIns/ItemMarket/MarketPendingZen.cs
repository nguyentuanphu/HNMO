// <copyright file="MarketPendingZen.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

using System.IO;
using System.Text.Json;

/// <summary>
/// Net Zen payout owed to an offline or bag-locked seller.
/// </summary>
public sealed class MarketPendingZen
{
    /// <summary>Gets or sets the payout identifier.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the seller account login name.</summary>
    public string SellerLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets net Zen amount after fee.</summary>
    public int NetZen { get; set; }

    /// <summary>Gets or sets associated listing ID.</summary>
    public string ListingId { get; set; } = string.Empty;

    /// <summary>Gets or sets UTC timestamp.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the id of the claim paying this out now (K3, see <see cref="PayoutClaims"/>); empty when none. A payout
    /// marked so counts as claimed for the bound check of its sale.
    /// </summary>
    public string ClaimId { get; set; } = string.Empty;
}

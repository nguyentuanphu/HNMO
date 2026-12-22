// <copyright file="MarketPendingCoinPayout.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

using HNMO.DataModel.Configuration;

/// <summary>
/// Durable retryable seller coin payout queued whenever immediate coin granting fails during a
/// market sale or crash recovery. Paid idempotently under <see cref="GrantReference"/>.
/// </summary>
public sealed class MarketPendingCoinPayout
{
    /// <summary>Gets or sets the unique payout identifier (<c>coin:{ListingId}</c>).</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the sold listing identifier.</summary>
    public string ListingId { get; set; } = string.Empty;

    /// <summary>Gets or sets the seller account login name.</summary>
    public string SellerLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the coin currency owed to the seller.</summary>
    public CashShopCoinType CoinType { get; set; }

    /// <summary>Gets or sets the net coin payout owed after market fee.</summary>
    public int NetAmount { get; set; }

    /// <summary>Gets or sets the idempotent <c>CashShopCoinGrant</c> reference (<c>market:{ListingId}</c>).</summary>
    public string GrantReference { get; set; } = string.Empty;

    /// <summary>Gets or sets when the payout was queued (UTC).</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Gets or sets how many retry attempts have been made.</summary>
    public int Attempts { get; set; }

    /// <summary>Gets or sets the timestamp of the last retry attempt (UTC).</summary>
    public DateTime? LastAttemptUtc { get; set; }

    /// <summary>Gets or sets the last failure reason, if any.</summary>
    public string? LastError { get; set; }
}

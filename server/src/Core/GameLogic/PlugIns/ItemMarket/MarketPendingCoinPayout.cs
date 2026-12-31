// <copyright file="MarketPendingCoinPayout.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

using HNMO.DataModel.Configuration;

/// <summary>Durable seller coin payout queued for idempotent retry until granted once.</summary>
public sealed class MarketPendingCoinPayout
{
    /// <summary>Gets or sets the unique payout reference identifier.</summary>
    public string ReferenceId { get; set; } = string.Empty;

    /// <summary>Gets or sets the seller account login name.</summary>
    public string SellerLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the originating listing identifier.</summary>
    public string ListingId { get; set; } = string.Empty;

    /// <summary>Gets or sets the coin type to grant.</summary>
    public CashShopCoinType CoinType { get; set; }

    /// <summary>Gets or sets the net coin amount to grant.</summary>
    public long Amount { get; set; }

    /// <summary>Gets or sets a value indicating whether the payout has already been granted.</summary>
    public bool Granted { get; set; }

    /// <summary>Gets or sets the number of grant attempts made so far.</summary>
    public int AttemptCount { get; set; }

    /// <summary>Gets or sets the earliest UTC timestamp for the next retry attempt.</summary>
    public DateTime? NextRetryAtUtc { get; set; }

    /// <summary>Gets or sets the UTC creation timestamp.</summary>
    public DateTime CreatedAtUtc { get; set; }
}

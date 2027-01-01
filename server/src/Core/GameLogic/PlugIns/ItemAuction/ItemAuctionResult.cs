// <copyright file="ItemAuctionResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemAuction;

using HNMO.DataModel.Configuration;

/// <summary>Result returned by <see cref="ItemAuctionService"/> player operations.</summary>
public sealed class ItemAuctionResult
{
    /// <summary>Gets or sets a value indicating whether the operation succeeded.</summary>
    public bool Success { get; set; }

    /// <summary>Gets or sets the machine-readable error code on failure.</summary>
    public string Error { get; set; } = string.Empty;

    /// <summary>Gets or sets the English user-facing notice.</summary>
    public string MessageEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese user-facing notice.</summary>
    public string MessageVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the auction identifier involved, if any.</summary>
    public string? AuctionId { get; set; }

    /// <summary>Gets or sets the number of items claimed during a claim operation.</summary>
    public int ClaimedItems { get; set; }

    /// <summary>Gets or sets the total Zen claimed during a claim operation.</summary>
    public long ClaimedZen { get; set; }

    /// <summary>Gets or sets the total coins claimed per currency during a claim operation.</summary>
    public Dictionary<CashShopCoinType, long> ClaimedCoins { get; set; } = [];

    /// <summary>Gets or sets the number of deliveries flagged for staff review during a claim operation.</summary>
    public int ReviewFlagged { get; set; }
}

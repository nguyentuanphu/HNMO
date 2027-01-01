// <copyright file="ItemAuctionPendingBid.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemAuction;

/// <summary>Durable intent recorded BEFORE deducting the bidder's funds, reconciled via <see cref="OperationId"/>.</summary>
public sealed class ItemAuctionPendingBid
{
    /// <summary>Gets or sets the unique atomic operation ID saved with the bidder's persistence commit.</summary>
    public Guid OperationId { get; set; } = Guid.CreateVersion7();

    /// <summary>Gets or sets the target auction identifier.</summary>
    public string AuctionId { get; set; } = string.Empty;

    /// <summary>Gets or sets the bidder account login.</summary>
    public string BidderLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the bidder character name.</summary>
    public string BidderCharacterName { get; set; } = string.Empty;

    /// <summary>Gets or sets the canonical currency.</summary>
    public string Currency { get; set; } = "Zen";

    /// <summary>Gets or sets the bid amount.</summary>
    public long BidAmount { get; set; }

    /// <summary>Gets or sets the UTC timestamp when the bid intent was recorded.</summary>
    public DateTime CreatedAtUtc { get; set; }
}

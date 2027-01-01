// <copyright file="ItemAuctionRecord.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemAuction;

using HNMO.GameLogic.PlugIns.ItemMarket;

/// <summary>Persistent record describing a single item auction.</summary>
public sealed class ItemAuctionRecord
{
    /// <summary>Gets or sets the unique auction identifier.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];

    /// <summary>Gets or sets the seller account login.</summary>
    public string SellerLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the seller character name.</summary>
    public string SellerCharacterName { get; set; } = string.Empty;

    /// <summary>Gets or sets the item group.</summary>
    public byte Group { get; set; }

    /// <summary>Gets or sets the item number.</summary>
    public short Number { get; set; }

    /// <summary>Gets or sets the item level.</summary>
    public byte Level { get; set; }

    /// <summary>Gets or sets the permanent origin ID (<c>Item.Serial</c>) of the auctioned item.</summary>
    public Guid? OriginId { get; set; }

    /// <summary>Gets or sets the escrowed item snapshot.</summary>
    public MarketItemSnapshot? ItemSnapshot { get; set; }

    /// <summary>Gets or sets the optional backing held storage identifier.</summary>
    public Guid? HeldStorageId { get; set; }

    /// <summary>Gets or sets the canonical currency (<c>Zen</c>, <c>WCoinC</c>, <c>WCoinP</c>, or <c>GoblinPoints</c>).</summary>
    public string Currency { get; set; } = "Zen";

    /// <summary>Gets or sets the starting bid price.</summary>
    public long StartingPrice { get; set; }

    /// <summary>Gets or sets the current highest bid amount.</summary>
    public long CurrentBid { get; set; }

    /// <summary>Gets or sets the highest bidder account login, if any.</summary>
    public string? HighestBidderLogin { get; set; }

    /// <summary>Gets or sets the highest bidder character name, if any.</summary>
    public string? HighestBidderCharacterName { get; set; }

    /// <summary>Gets or sets the total number of accepted bids.</summary>
    public int BidCount { get; set; }

    /// <summary>Gets or sets the UTC creation timestamp.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Gets or sets the UTC deadline timestamp.</summary>
    public DateTime EndsAtUtc { get; set; }

    /// <summary>Gets or sets the auction status.</summary>
    public ItemAuctionStatus Status { get; set; } = ItemAuctionStatus.Active;

    /// <summary>Gets or sets the optimistic concurrency version incremented on every mutation.</summary>
    public int Version { get; set; } = 1;
}

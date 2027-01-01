// <copyright file="ItemAuctionPendingCreate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemAuction;

using HNMO.GameLogic.PlugIns.ItemMarket;

/// <summary>Durable intent recorded BEFORE deducting the seller's item and listing fee, reconciled via <see cref="OperationId"/>.</summary>
public sealed class ItemAuctionPendingCreate
{
    /// <summary>Gets or sets the unique atomic operation ID saved with the seller's persistence commit.</summary>
    public Guid OperationId { get; set; } = Guid.CreateVersion7();

    /// <summary>Gets or sets the reserved auction identifier.</summary>
    public string AuctionId { get; set; } = Guid.NewGuid().ToString("N")[..12];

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

    /// <summary>Gets or sets the permanent origin ID (<c>Item.Serial</c>).</summary>
    public Guid OriginId { get; set; }

    /// <summary>Gets or sets the captured item snapshot.</summary>
    public MarketItemSnapshot? ItemSnapshot { get; set; }

    /// <summary>Gets or sets the canonical currency.</summary>
    public string Currency { get; set; } = "Zen";

    /// <summary>Gets or sets the starting bid price.</summary>
    public long StartingPrice { get; set; }

    /// <summary>Gets or sets the charged Zen listing fee.</summary>
    public long ListingZenFee { get; set; }

    /// <summary>Gets or sets the UTC creation timestamp.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Gets or sets the UTC auction end timestamp.</summary>
    public DateTime EndsAtUtc { get; set; }
}

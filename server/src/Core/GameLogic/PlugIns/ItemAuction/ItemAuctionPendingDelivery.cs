// <copyright file="ItemAuctionPendingDelivery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemAuction;

using HNMO.GameLogic.PlugIns.ItemMarket;

/// <summary>A pending auction item waiting to be delivered into the recipient's bag (never expires while full).</summary>
public sealed class ItemAuctionPendingDelivery
{
    /// <summary>Gets or sets the unique delivery reference identifier.</summary>
    public string ReferenceId { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Gets or sets the unique atomic operation ID checked before delivery and saved with the player commit.</summary>
    public Guid OperationId { get; set; } = Guid.CreateVersion7();

    /// <summary>Gets or sets the originating auction identifier.</summary>
    public string AuctionId { get; set; } = string.Empty;

    /// <summary>Gets or sets the recipient account login.</summary>
    public string RecipientLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the original seller/holder login for bound-item ownership checks.</summary>
    public string? OriginalHolderLogin { get; set; }

    /// <summary>Gets or sets the delivery reason (<c>won</c>, <c>noBids</c>, or <c>cancelled</c>).</summary>
    public string Reason { get; set; } = "won";

    /// <summary>Gets or sets the permanent origin ID (<c>Item.Serial</c>).</summary>
    public Guid? OriginId { get; set; }

    /// <summary>Gets or sets the captured item snapshot.</summary>
    public MarketItemSnapshot? ItemSnapshot { get; set; }

    /// <summary>Gets or sets the optional backing held storage ID for post-claim cleanup.</summary>
    public Guid? HeldStorageId { get; set; }

    /// <summary>Gets or sets a value indicating whether delivery is halted pending staff review.</summary>
    public bool NeedsStaffReview { get; set; }

    /// <summary>Gets or sets the reason flagged for staff review, if any.</summary>
    public string? ReviewReason { get; set; }

    /// <summary>Gets or sets the UTC creation timestamp.</summary>
    public DateTime CreatedAtUtc { get; set; }
}

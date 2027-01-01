// <copyright file="ItemAuctionPendingPayout.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemAuction;

/// <summary>A pending Zen or coin payout owed to a seller or outbid bidder.</summary>
public sealed class ItemAuctionPendingPayout
{
    /// <summary>Gets or sets the unique payout reference identifier.</summary>
    public string ReferenceId { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Gets or sets the unique atomic operation ID checked before payout and saved with the player commit.</summary>
    public Guid OperationId { get; set; } = Guid.CreateVersion7();

    /// <summary>Gets or sets the originating auction identifier.</summary>
    public string AuctionId { get; set; } = string.Empty;

    /// <summary>Gets or sets the recipient account login.</summary>
    public string RecipientLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the canonical currency (<c>Zen</c>, <c>WCoinC</c>, <c>WCoinP</c>, or <c>GoblinPoints</c>).</summary>
    public string Currency { get; set; } = "Zen";

    /// <summary>Gets or sets the payout amount.</summary>
    public long Amount { get; set; }

    /// <summary>Gets or sets the payout reason (<c>outbidRefund</c> or <c>saleProceeds</c>).</summary>
    public string Reason { get; set; } = "outbidRefund";

    /// <summary>Gets or sets the UTC creation timestamp.</summary>
    public DateTime CreatedAtUtc { get; set; }
}

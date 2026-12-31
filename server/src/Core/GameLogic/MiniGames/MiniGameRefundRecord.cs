// <copyright file="MiniGameRefundRecord.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.DataModel.Configuration;

/// <summary>Persistent record of an entry fee or ticket held for a mini-game waiting room so cancellations or server stops never lose it.</summary>
public sealed class MiniGameRefundRecord
{
    /// <summary>Gets or sets the unique refund reference identifier.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the mini-game instance identifier.</summary>
    public Guid GameInstanceId { get; set; }

    /// <summary>Gets or sets the owning server process token that recorded the waiting entry.</summary>
    public string ProcessToken { get; set; } = string.Empty;

    /// <summary>Gets or sets the character identifier.</summary>
    public Guid CharacterId { get; set; }

    /// <summary>Gets or sets the account login name.</summary>
    public string AccountLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the mini-game type.</summary>
    public MiniGameType GameType { get; set; }

    /// <summary>Gets or sets the mini-game level.</summary>
    public int GameLevel { get; set; }

    /// <summary>Gets or sets the Zen entry fee paid.</summary>
    public int Fee { get; set; }

    /// <summary>Gets or sets a value indicating whether the Zen fee has been refunded.</summary>
    public bool FeeRefunded { get; set; }

    /// <summary>Gets or sets a value indicating whether a Zen fee refund attempt is in flight or awaiting confirmation after a stop.</summary>
    public bool FeeClaiming { get; set; }

    /// <summary>Gets or sets the original ticket item identifier when a multi-use ticket was decremented.</summary>
    public Guid? TicketItemId { get; set; }

    /// <summary>Gets or sets a value indicating whether the entry consumed one use from a multi-use ticket.</summary>
    public bool TicketWasMultiUse { get; set; }

    /// <summary>Gets or sets the ticket item group, if a ticket was consumed.</summary>
    public byte? TicketGroup { get; set; }

    /// <summary>Gets or sets the ticket item number, if a ticket was consumed.</summary>
    public short? TicketNumber { get; set; }

    /// <summary>Gets or sets the ticket item level.</summary>
    public byte TicketLevel { get; set; }

    /// <summary>Gets or sets the exact number of ticket uses consumed.</summary>
    public int TicketUses { get; set; }

    /// <summary>Gets or sets a value indicating whether the consumed ticket was bound.</summary>
    public bool TicketIsBound { get; set; }

    /// <summary>Gets or sets the consumed ticket expiration timestamp in UTC, if any.</summary>
    public DateTime? TicketExpiresAtUtc { get; set; }

    /// <summary>Gets or sets a value indicating whether the ticket has been refunded.</summary>
    public bool TicketRefunded { get; set; }

    /// <summary>Gets or sets a value indicating whether a ticket refund attempt is in flight or awaiting confirmation after a stop.</summary>
    public bool TicketClaiming { get; set; }

    /// <summary>Gets or sets a value indicating whether this entry represents a pending event reward rather than an entry ticket.</summary>
    public bool IsReward { get; set; }

    /// <summary>Gets or sets a value indicating whether the waiting room was cancelled or stopped and this refund is ready for delivery.</summary>
    public bool ReadyForRefund { get; set; }

    /// <summary>Gets or sets the UTC timestamp when the record was created.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Gets a value indicating whether this record includes a ticket component.</summary>
    public bool HasTicket => this.TicketGroup.HasValue && this.TicketNumber.HasValue && this.TicketUses > 0;

    /// <summary>Gets a value indicating whether all owed refunds have been completed.</summary>
    public bool IsCompleted => (this.Fee <= 0 || this.FeeRefunded) && (!this.HasTicket || this.TicketRefunded);

    /// <summary>Gets a value indicating whether any refund component has an unconfirmed claim.</summary>
    public bool HasUnconfirmedClaim => (this.Fee > 0 && !this.FeeRefunded && this.FeeClaiming) || (this.HasTicket && !this.TicketRefunded && this.TicketClaiming);
}

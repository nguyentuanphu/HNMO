// <copyright file="EscrowLatePayment.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

/// <summary>
/// A bank transfer to the host which carries the code of a contract but doesn't belong to its sale (it came too late, was
/// too small or came twice). The host owes it back; the sale's own payout isn't touched by it.
/// </summary>
public sealed class EscrowLatePayment
{
    /// <summary>Gets or sets the identifier.</summary>
    public string Id { get; set; } = "LP-" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

    /// <summary>Gets or sets the code which the transfer carried.</summary>
    public string PaymentReference { get; set; } = string.Empty;

    /// <summary>Gets or sets the account which had reserved the contract with this code; empty when unknown.</summary>
    public string BuyerLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the amount which arrived.</summary>
    public long AmountVnd { get; set; }

    /// <summary>Gets or sets the transaction id of the provider; empty when it sent none.</summary>
    public string TxId { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the host entered it by hand; the provider's own message about the same money may still come.</summary>
    public bool EnteredByHand { get; set; }

    /// <summary>Gets or sets when it was received.</summary>
    public DateTime ReceivedAtUtc { get; set; }

    /// <summary>Gets or sets when the host sent it back; <c>null</c> while it is owed.</summary>
    public DateTime? RefundedAtUtc { get; set; }

    /// <summary>Gets or sets the bank reference of the refund.</summary>
    public string RefundReference { get; set; } = string.Empty;
}

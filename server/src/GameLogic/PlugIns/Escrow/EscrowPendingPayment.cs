// <copyright file="EscrowPendingPayment.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

using System;

/// <summary>
/// A payment of a buyer which is being taken for a contract. It is written before anything is taken, so that a payment
/// which was saved in the database while the server stopped, or whose answer was lost, still completes the contract or
/// goes back to the buyer.
/// </summary>
public sealed class EscrowPendingPayment
{
    /// <summary>Gets or sets the scope of the accept attempt; the payment's receipt follows from it.</summary>
    public string Scope { get; set; } = string.Empty;

    /// <summary>Gets or sets the contract id.</summary>
    public string ContractId { get; set; } = string.Empty;

    /// <summary>Gets or sets the login name of the buyer.</summary>
    public string BuyerLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the character name of the buyer.</summary>
    public string BuyerCharacter { get; set; } = string.Empty;

    /// <summary>Gets or sets the currency.</summary>
    public EscrowCurrency Currency { get; set; }

    /// <summary>Gets or sets the amount.</summary>
    public long Amount { get; set; }

    /// <summary>Gets or sets the UTC time of the attempt.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Gets or sets the id of the attempt which is taking the payment (see <see cref="PayoutClaims"/>).</summary>
    public string AttemptId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the payment went back to the buyer. It is kept while the contract is open,
    /// so that a repeated request can't use the same payment again.
    /// </summary>
    public bool Refunded { get; set; }
}

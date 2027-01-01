// <copyright file="EscrowPayoutRequest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

/// <summary>Optional payout request record (read-only schema placeholder; real-money/credit payouts are OFF by default).</summary>
public sealed class EscrowPayoutRequest
{
    /// <summary>Gets or sets the request identifier.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the account login.</summary>
    public string AccountLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the requested amount.</summary>
    public long Amount { get; set; }

    /// <summary>Gets or sets the status label.</summary>
    public string Status { get; set; } = "pending";

    /// <summary>Gets or sets the UTC timestamp.</summary>
    public DateTime CreatedUtc { get; set; }
}

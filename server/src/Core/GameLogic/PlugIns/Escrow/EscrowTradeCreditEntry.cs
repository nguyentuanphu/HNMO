// <copyright file="EscrowTradeCreditEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

/// <summary>Optional trade-credit ledger entry (read-only schema placeholder; convertible credit is OFF by default).</summary>
public sealed class EscrowTradeCreditEntry
{
    /// <summary>Gets or sets the entry identifier.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the account login.</summary>
    public string AccountLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the signed credit delta.</summary>
    public long Delta { get; set; }

    /// <summary>Gets or sets the note or reference.</summary>
    public string Note { get; set; } = string.Empty;

    /// <summary>Gets or sets the UTC timestamp.</summary>
    public DateTime CreatedUtc { get; set; }
}

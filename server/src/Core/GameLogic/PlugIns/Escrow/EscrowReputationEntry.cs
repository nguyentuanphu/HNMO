// <copyright file="EscrowReputationEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

/// <summary>Account escrow reputation summary record.</summary>
public sealed class EscrowReputationEntry
{
    /// <summary>Gets or sets the account login.</summary>
    public string AccountLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the completed contract count.</summary>
    public int CompletedCount { get; set; }

    /// <summary>Gets or sets the cancelled contract count.</summary>
    public int CancelledCount { get; set; }

    /// <summary>Gets or sets the disputed contract count.</summary>
    public int DisputedCount { get; set; }

    /// <summary>Gets or sets the aggregate reputation score.</summary>
    public int Score { get; set; }
}

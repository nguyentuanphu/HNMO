// <copyright file="BankPaidEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>A bank transfer which arrived, for the season it belongs to (<see cref="BankTopUpOutbox"/>).</summary>
public sealed class BankPaidEntry
{
    /// <summary>Gets or sets the reference, which counts once.</summary>
    public string Reference { get; set; } = string.Empty;

    /// <summary>Gets or sets the season.</summary>
    public string Season { get; set; } = string.Empty;

    /// <summary>Gets or sets the login name of the account; empty for an escrow contract.</summary>
    public string Login { get; set; } = string.Empty;

    /// <summary>Gets or sets the amount.</summary>
    public long AmountVnd { get; set; }

    /// <summary>Gets or sets the message of the transfer or a note.</summary>
    public string Note { get; set; } = string.Empty;

    /// <summary>Gets or sets when it was paid (UTC).</summary>
    public DateTime PaidUtc { get; set; }
}

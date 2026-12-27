// <copyright file="BankTopUpParkedTransfer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Unmatched bank transfer parked for manual administrator review.</summary>
public sealed class BankTopUpParkedTransfer
{
    /// <summary>Gets or sets the unique parked transfer identifier.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Gets or sets the webhook provider name.</summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>Gets or sets the external transaction reference.</summary>
    public string TransactionReference { get; set; } = string.Empty;

    /// <summary>Gets or sets the transfer amount in VND.</summary>
    public long AmountVnd { get; set; }

    /// <summary>Gets or sets the raw or normalized bank transfer message.</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>Gets or sets the UTC timestamp when the transfer was received.</summary>
    public DateTime ReceivedUtc { get; set; }

    /// <summary>Gets or sets the administrator who resolved or dismissed the transfer.</summary>
    public string? ResolvedBy { get; set; }

    /// <summary>Gets or sets the login credited when resolved.</summary>
    public string? ResolvedLogin { get; set; }

    /// <summary>Gets or sets the coins credited when resolved.</summary>
    public int? ResolvedCoins { get; set; }

    /// <summary>Gets or sets the UTC timestamp when resolved or dismissed.</summary>
    public DateTime? ResolvedUtc { get; set; }

    /// <summary>Gets or sets a value indicating whether this parked transfer was dismissed.</summary>
    public bool Dismissed { get; set; }
}

// <copyright file="BankTopUpTransferReceipt.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Recorded bank webhook transfer receipt used for deduplication and cross-provider matching.</summary>
public sealed class BankTopUpTransferReceipt
{
    /// <summary>Gets or sets the external transaction reference.</summary>
    public string Reference { get; set; } = string.Empty;

    /// <summary>Gets or sets the webhook provider name (e.g. Casso, SePay).</summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>Gets or sets the transfer amount in VND.</summary>
    public long AmountVnd { get; set; }

    /// <summary>Gets or sets the matched transfer code, if any.</summary>
    public string? Code { get; set; }

    /// <summary>Gets or sets the UTC timestamp when the receipt was recorded.</summary>
    public DateTime ReceivedUtc { get; set; }
}

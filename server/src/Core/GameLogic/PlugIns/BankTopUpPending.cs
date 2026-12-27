// <copyright file="BankTopUpPending.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;

/// <summary>Persisted pending or finalized bank top-up intent stored in <c>hnmo-state.json</c>.</summary>
public class BankTopUpPending
{
    /// <summary>Gets or sets the unique pending request identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the account login name (normalized or original casing).</summary>
    public string Login { get; set; } = string.Empty;

    /// <summary>Gets or sets the generated unique transfer reference code (e.g., <c>HNMOK7M9P2</c>).</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Gets or sets the 6-digit beneficiary bank BIN.</summary>
    public string Bin { get; set; } = string.Empty;

    /// <summary>Gets or sets the trimmed beneficiary bank account number.</summary>
    public string Number { get; set; } = string.Empty;

    /// <summary>Gets or sets the expected VND transfer amount.</summary>
    public long AmountVnd { get; set; }

    /// <summary>Gets or sets the target CashShop coin currency.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.WCoinC;

    /// <summary>Gets or sets the lifecycle status.</summary>
    public BankTopUpPendingStatus Status { get; set; } = BankTopUpPendingStatus.Pending;

    /// <summary>Gets or sets the UTC creation timestamp.</summary>
    public DateTime CreatedUtc { get; set; }

    /// <summary>Gets or sets the UTC expiration timestamp.</summary>
    public DateTime ExpiresUtc { get; set; }

    /// <summary>Gets or sets the UTC timestamp when the intent reached a terminal or rejected state.</summary>
    public DateTime? FinishedUtc { get; set; }

    /// <summary>Gets or sets the optional external gateway transfer reference or admin resolution note.</summary>
    public string? ResolutionNote { get; set; }

    /// <summary>Gets or sets SHA-256 lowercase hex digests of browser tracking tickets (at most 5 entries; raw tickets are never stored).</summary>
    public List<string> TicketHashes { get; set; } = [];
}

// <copyright file="BankTopUpParkedTransfer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Resolution status of a parked incoming bank transfer.</summary>
public enum BankTopUpParkedStatus
{
    /// <summary>Needs manual administrator review on the Bank top-ups page.</summary>
    NeedsReview,

    /// <summary>Manually credited to an account by an administrator.</summary>
    Resolved,

    /// <summary>Dismissed by an administrator without crediting coins.</summary>
    Dismissed,
}

/// <summary>
/// A reported bank transfer that could not be automatically credited (e.g. reference conflict,
/// unknown account, missing account name, wrong recipient/currency, underpaid pending, or missing id),
/// persisted durably in <see cref="BankTopUpPendingStore"/> so providers can be acknowledged cleanly
/// and administrators can review or resolve it without losing funds.
/// </summary>
public sealed class BankTopUpParkedTransfer
{
    /// <summary>Gets or sets the unique parked record identifier.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the webhook provider (<c>casso</c> or <c>sepay</c>).</summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>Gets or sets the provider-specific transaction identifier.</summary>
    public string ProviderId { get; set; } = string.Empty;

    /// <summary>Gets or sets the bank transaction reference, when present.</summary>
    public string? BankReference { get; set; }

    /// <summary>Gets or sets the normalized transaction dedupe reference, or empty when missing.</summary>
    public string TransactionReference { get; set; } = string.Empty;

    /// <summary>Gets or sets the transfer amount in VND.</summary>
    public long AmountVnd { get; set; }

    /// <summary>Gets or sets the transfer currency code.</summary>
    public string Currency { get; set; } = "VND";

    /// <summary>Gets or sets the receiving bank account number reported by the provider.</summary>
    public string RecipientAccount { get; set; } = string.Empty;

    /// <summary>Gets or sets the raw transfer description/message.</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>Gets or sets the reason the transfer was parked (maps to <c>BankTopUpResult</c>).</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>Gets or sets the matched pending top-up identifier, if any.</summary>
    public string? PendingId { get; set; }

    /// <summary>Gets or sets the matched pending top-up transfer code, if any.</summary>
    public string? PendingCode { get; set; }

    /// <summary>Gets or sets the suggested login name extracted from the pending record or message.</summary>
    public string? SuggestedLogin { get; set; }

    /// <summary>Gets or sets the current review status.</summary>
    public BankTopUpParkedStatus Status { get; set; } = BankTopUpParkedStatus.NeedsReview;

    /// <summary>Gets or sets when the transfer was parked (UTC).</summary>
    public DateTime CreatedUtc { get; set; }

    /// <summary>Gets or sets when an administrator resolved or dismissed it (UTC).</summary>
    public DateTime? ResolvedUtc { get; set; }

    /// <summary>Gets or sets the administrator who resolved or dismissed it.</summary>
    public string ResolvedBy { get; set; } = string.Empty;

    /// <summary>Gets or sets the login name that received the manual credit, if resolved.</summary>
    public string? ResolvedLogin { get; set; }

    /// <summary>Gets or sets the coins granted when resolved, if any.</summary>
    public int? ResolvedCoins { get; set; }
}

/// <summary>
/// Provider-independent dedupe receipt recorded in <see cref="BankTopUpPendingStore"/> when a bank
/// transfer is credited, closing pending-vs-direct and cross-provider double-credit gaps.
/// </summary>
public sealed class BankTopUpTransferReceipt
{
    /// <summary>Gets or sets the database grant reference used (<c>topup:pending:...</c> or <c>topup:bank:...</c> or <c>topup:provider:...</c>).</summary>
    public string GrantReference { get; set; } = string.Empty;

    /// <summary>Gets or sets all known transaction references associated with this credited transfer.</summary>
    public List<string> References { get; set; } = [];

    /// <summary>Gets or sets the webhook provider or admin name that credited it first.</summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>Gets or sets whether the initial report carried an explicit bank reference.</summary>
    public bool HasBankReference { get; set; }

    /// <summary>Gets or sets the credited account login name (lower-case).</summary>
    public string Login { get; set; } = string.Empty;

    /// <summary>Gets or sets the credited amount in VND.</summary>
    public long AmountVnd { get; set; }

    /// <summary>Gets or sets the normalized recipient account number.</summary>
    public string RecipientAccount { get; set; } = string.Empty;

    /// <summary>Gets or sets the normalized transfer message for cross-provider no-bank-ref matching.</summary>
    public string NormalizedMessage { get; set; } = string.Empty;

    /// <summary>Gets or sets the linked pending top-up identifier, if any.</summary>
    public string? PendingId { get; set; }

    /// <summary>Gets or sets when the transfer was credited (UTC).</summary>
    public DateTime CreditedUtc { get; set; }
}

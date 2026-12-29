// <copyright file="BankTopUpPending.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Persisted pending or finalized bank top-up intent stored in <c>hnmo-state.json</c>.</summary>
public class BankTopUpPending
{
    /// <summary>Post-expiry grace window during which a pending intent may still be matched and credited.</summary>
    public static readonly TimeSpan GracePeriod = TimeSpan.FromHours(24);

    /// <summary>Gets or sets the unique pending request identifier.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the generated unique transfer reference code (e.g., <c>HNMOK7M9P2</c>).</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Gets or sets the account login name.</summary>
    public string Login { get; set; } = string.Empty;

    /// <summary>Gets or sets the expected VND transfer amount.</summary>
    public long AmountVnd { get; set; }

    /// <summary>Gets or sets the CashShop coin amount to credit.</summary>
    public int Coins { get; set; }

    /// <summary>Gets or sets the 6-digit beneficiary bank BIN.</summary>
    public string Bin { get; set; } = string.Empty;

    /// <summary>Gets or sets the trimmed beneficiary bank account number.</summary>
    public string Number { get; set; } = string.Empty;

    /// <summary>Gets or sets the UTC creation timestamp.</summary>
    public DateTime CreatedUtc { get; set; }

    /// <summary>Gets or sets the UTC expiration timestamp.</summary>
    public DateTime ExpiresUtc { get; set; }

    /// <summary>Gets or sets the lifecycle status.</summary>
    public BankTopUpPendingStatus Status { get; set; } = BankTopUpPendingStatus.Pending;

    /// <summary>Gets or sets the UTC timestamp when the intent reached a terminal or rejected state.</summary>
    public DateTime? DoneUtc { get; set; }

    /// <summary>Gets or sets the actor or provider that finalized the intent.</summary>
    public string DoneBy { get; set; } = string.Empty;

    /// <summary>Gets or sets the actual received VND amount.</summary>
    public long? ReceivedVnd { get; set; }

    /// <summary>Gets or sets the primary external gateway transaction reference.</summary>
    public string? TransactionReference { get; set; }

    /// <summary>Gets or sets additional gateway transaction references associated with this intent.</summary>
    public List<string> AdditionalTransactionReferences { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether the intent was created without verified account details.</summary>
    public bool Unverified { get; set; }

    /// <summary>Gets or sets SHA-256 lowercase hex digests of browser tracking tickets (at most 5 entries).</summary>
    public List<string> TicketHashes { get; set; } = [];

    /// <summary>Gets or sets the realm/season identifier.</summary>
    public string Season { get; set; } = string.Empty;

    /// <summary>Gets the deterministic CashShop grant idempotency reference.</summary>
    public string Reference => $"topup:pending:{this.Id}";

    /// <summary>Determines whether this intent is still open for matching at <paramref name="nowUtc"/>.</summary>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <returns><c>true</c> if status is <see cref="BankTopUpPendingStatus.Pending"/> and <paramref name="nowUtc"/> is before <see cref="ExpiresUtc"/>.</returns>
    public bool IsOpen(DateTime nowUtc)
        => this.Status == BankTopUpPendingStatus.Pending && nowUtc.ToUniversalTime() < this.ExpiresUtc;

    /// <summary>Determines whether this intent is within the <c>24 h</c> post-expiry grace window at <paramref name="nowUtc"/>.</summary>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <returns><c>true</c> if status is <see cref="BankTopUpPendingStatus.Pending"/> and <paramref name="nowUtc"/> is before <see cref="ExpiresUtc"/> plus <see cref="GracePeriod"/>.</returns>
    public bool IsWithinGrace(DateTime nowUtc)
        => this.Status == BankTopUpPendingStatus.Pending && nowUtc.ToUniversalTime() < this.ExpiresUtc + GracePeriod;
}

// <copyright file="EscrowContract.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

using System;
using System.Collections.Generic;

/// <summary>
/// Immutable-keyed escrow contract between seller and named or open buyer.
/// </summary>
public sealed class EscrowContract
{
    private string _boundAlertCode = string.Empty;

    /// <summary>Gets or sets contract identifier (<c>C-XXXXXXXX</c>).</summary>
    public string ContractId { get; set; } = string.Empty;

    /// <summary>Gets or sets mode tag (<c>InGame</c>).</summary>
    public string Mode { get; set; } = "InGame";

    /// <summary>Gets or sets current contract status.</summary>
    public EscrowContractStatus Status { get; set; } = EscrowContractStatus.Open;

    /// <summary>Gets or sets UTC creation timestamp.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Gets or sets Sydney local creation string.</summary>
    public string CreatedAtSydney { get; set; } = string.Empty;

    /// <summary>Gets or sets UTC expiration deadline.</summary>
    public DateTime ExpiresAtUtc { get; set; }

    /// <summary>Gets or sets Sydney local expiration string.</summary>
    public string ExpiresAtSydney { get; set; } = string.Empty;

    /// <summary>Gets or sets UTC completion or cancellation timestamp.</summary>
    public DateTime? ClosedAtUtc { get; set; }

    /// <summary>Gets or sets seller account login name.</summary>
    public string SellerLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets seller character name.</summary>
    public string SellerCharacter { get; set; } = string.Empty;

    /// <summary>Gets or sets optional named buyer login or character filter (empty = open offer).</summary>
    public string TargetBuyer { get; set; } = string.Empty;

    /// <summary>Gets or sets buyer account login name when accepted.</summary>
    public string AcceptedByLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets buyer character name when accepted.</summary>
    public string AcceptedByCharacter { get; set; } = string.Empty;

    /// <summary>Gets or sets escrowed item snapshots with options and origin summaries.</summary>
    public List<EscrowItemSnapshot> Items { get; set; } = [];

    /// <summary>Gets or sets Zen locked by seller inside escrow.</summary>
    public long EscrowedZen { get; set; }

    /// <summary>Gets or sets Jewel Bank balances locked by seller inside escrow.</summary>
    public List<EscrowJewelLine> EscrowedJewels { get; set; } = [];

    /// <summary>Gets or sets asking price currency.</summary>
    public EscrowCurrency PriceCurrency { get; set; } = EscrowCurrency.WCoinC;

    /// <summary>Gets or sets asking price amount.</summary>
    public long PriceAmount { get; set; }

    /// <summary>Gets or sets fee payer rule snapshotted at contract creation.</summary>
    public EscrowFeePayer FeePayer { get; set; }

    /// <summary>Gets or sets total host fee charged.</summary>
    public long FeeAmount { get; set; }

    /// <summary>Gets or sets buyer total debit including buyer fee share.</summary>
    public long BuyerTotalDebit { get; set; }

    /// <summary>Gets or sets net amount credited to seller after seller fee share.</summary>
    public long NetSellerProceeds { get; set; }

    /// <summary>Gets or sets optional seller note shown to counterparties.</summary>
    public string Note { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether an admin has frozen this contract.</summary>
    public bool FrozenByAdmin { get; set; }

    /// <summary>Gets or sets the contract status immediately prior to being frozen by admin or bound-item refusal.</summary>
    public EscrowContractStatus? StatusBeforeFreeze { get; set; }

    /// <summary>Gets or sets when the contract was frozen; <c>null</c> when it isn't, or was frozen before this was noted.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? FrozenAtUtc { get; set; }

    /// <summary>Gets or sets admin freeze/cancel reason.</summary>
    public string AdminReason { get; set; } = string.Empty;

    /// <summary>Gets or sets Direct P2P VND real-money settlement details when <see cref="Mode"/> is <c>DirectVnd</c>.</summary>
    public EscrowDirectVndDetails? DirectVnd { get; set; }

    /// <summary>Gets or sets Host-mediated VND settlement details when <see cref="Mode"/> is <c>HostVnd</c>.</summary>
    public EscrowHostVndDetails? HostVnd { get; set; }

    /// <summary>Gets or sets transfers with a code of this contract which don't belong to its sale and are owed back. For the host only: never sent to players.</summary>
    public List<EscrowLatePayment> LatePayments { get; set; } = [];

    /// <summary>Gets or sets the accounts whose reservation ran out, by their payment code. For the host only: never sent to players.</summary>
    public Dictionary<string, string> LapsedBuyers { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether the host confirmed the payment by hand; the provider's own message about the same money may still come.</summary>
    public bool PaymentConfirmedByHand { get; set; }

    /// <summary>Gets or sets the idempotent accept attempt scope that completed this contract (nullable for legacy records).</summary>
    public string? CompletedAttemptScope { get; set; }

    /// <summary>Gets or sets the idempotent create request scope that created this contract (nullable for legacy records).</summary>
    public string? CompletedCreateScope { get; set; }

    /// <summary>
    /// Gets or sets the code of the admin alert of a contract whose item turned out bound (K3); the admin page renders its
    /// text. <c>CompletionRefused</c>: a Direct/host VND or admin completion was refused; <c>CoinPrice</c>,
    /// <c>OffPlatformPrice</c>, <c>PartlyDelivered</c>, <c>PayoutClaimed</c>, <c>BoundAfterSale</c>, <c>BoundDuringClaim</c>: a
    /// paid sale whose item was found bound, frozen for an admin with nothing refunded (it is never undone automatically).
    /// Empty when there is none.
    /// </summary>
    public string BoundAlertCode
    {
        get => this._boundAlertCode.Length == 0 && !string.IsNullOrWhiteSpace(this.BoundAlert) ? "Legacy" : this._boundAlertCode;
        set => this._boundAlertCode = value ?? string.Empty;
    }

    /// <summary>
    /// Gets the English alert text of a contract stored before the alert codes (round 4); read only. A non-empty text
    /// shows as the code <c>Legacy</c> with this text on the admin page.
    /// </summary>
    [System.Text.Json.Serialization.JsonInclude]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? BoundAlert { get; private set; }

    /// <summary>Gets or sets when the bound alert was raised.</summary>
    public DateTime? BoundAlertAtUtc { get; set; }

    /// <summary>Gets or sets when an admin marked the bound alert settled; <c>null</c> while it is open.</summary>
    public DateTime? BoundAlertSettledAtUtc { get; set; }

    /// <summary>Gets or sets the admin who settled the bound alert.</summary>
    public string BoundAlertSettledBy { get; set; } = string.Empty;

    /// <summary>Gets or sets the login the frozen goods were returned to by an admin; empty while they are frozen.</summary>
    public string BoundGoodsReturnedTo { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether an admin released the frozen seller payout.</summary>
    public bool BoundPayoutReleased { get; set; }

    /// <summary>Gets or sets the login the frozen payout was released to; empty while it is frozen.</summary>
    public string BoundPayoutReleasedTo { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the login which has the payout of a frozen sale by its own claim (or, for a coin price, at the accept);
    /// empty when nobody has it. While the alert is open, the goods don't go back to that account (SF-B).
    /// </summary>
    public string BoundPayoutClaimedBy { get; set; } = string.Empty;

    /// <summary>
    /// A copy for a viewer without the other parties' login names (audit 2.8): a login name is half of an account's
    /// credentials, so a viewer sees only its own; the others are known by their character names.
    /// </summary>
    /// <param name="viewerLogin">The viewer's login name.</param>
    /// <returns>The copy.</returns>
    public EscrowContract WithoutOtherLogins(string viewerLogin)
    {
        var copy = (EscrowContract)this.MemberwiseClone();
        copy.CompletedAttemptScope = null;
        copy.CompletedCreateScope = null;
        copy.LatePayments = [];
        copy.LapsedBuyers = [];
        if (!string.Equals(this.SellerLogin, viewerLogin, StringComparison.OrdinalIgnoreCase))
        {
            copy.SellerLogin = string.Empty;
        }

        if (!string.Equals(this.AcceptedByLogin, viewerLogin, StringComparison.OrdinalIgnoreCase))
        {
            copy.AcceptedByLogin = string.Empty;
        }

        return copy;
    }
}

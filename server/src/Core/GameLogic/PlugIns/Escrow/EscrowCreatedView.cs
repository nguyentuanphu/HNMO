// <copyright file="EscrowCreatedView.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

/// <summary>Player-facing result view returned when an escrow contract is successfully created.</summary>
public sealed record EscrowCreatedView
{
    /// <summary>Gets the unique short contract identifier.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Gets the contract lifecycle status.</summary>
    public EscrowContractsPlugIn.EscrowContractStatus Status { get; init; }

    /// <summary>Gets the UTC creation timestamp.</summary>
    public DateTime CreatedUtc { get; init; }

    /// <summary>Gets the UTC expiry timestamp.</summary>
    public DateTime DeadlineUtc { get; init; }

    /// <summary>Gets the creation timestamp formatted in the host's configured time zone.</summary>
    public string CreatedDisplay { get; init; } = string.Empty;

    /// <summary>Gets the expiry timestamp formatted in the host's configured time zone.</summary>
    public string DeadlineDisplay { get; init; } = string.Empty;

    /// <summary>Gets the seller account login (visible only to the seller's own session).</summary>
    public string SellerLogin { get; init; } = string.Empty;

    /// <summary>Gets the seller character name.</summary>
    public string SellerCharacter { get; init; } = string.Empty;

    /// <summary>Gets the target buyer login/character, or empty string if public.</summary>
    public string TargetBuyer { get; init; } = string.Empty;

    /// <summary>Gets the offered goods summary.</summary>
    public string GoodsSummary { get; init; } = string.Empty;

    /// <summary>Gets the requested price currency.</summary>
    public string Currency { get; init; } = string.Empty;

    /// <summary>Gets the requested price amount.</summary>
    public long Price { get; init; }

    /// <summary>Gets the fee payer policy name.</summary>
    public string FeePayer { get; init; } = string.Empty;

    /// <summary>Gets the computed fee.</summary>
    public long FeeAmount { get; init; }

    /// <summary>Gets the total buyer debit.</summary>
    public long TotalBuyerDebit { get; init; }

    /// <summary>Gets the net seller proceeds.</summary>
    public long NetSellerProceeds { get; init; }
}

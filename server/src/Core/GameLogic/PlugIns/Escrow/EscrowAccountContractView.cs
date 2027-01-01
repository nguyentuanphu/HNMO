// <copyright file="EscrowAccountContractView.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

/// <summary>Account-scoped escrow contract view exposing a login name ONLY when it belongs to the viewer; counterparty is character name only.</summary>
public sealed record EscrowAccountContractView
{
    /// <summary>Gets the short contract identifier.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Gets the realm identifier.</summary>
    public string Realm { get; init; } = "s6";

    /// <summary>Gets the lifecycle status.</summary>
    public EscrowContractsPlugIn.EscrowContractStatus Status { get; init; }

    /// <summary>Gets the viewer's role (<c>seller</c> or <c>buyer</c>).</summary>
    public string Role { get; init; } = string.Empty;

    /// <summary>Gets the seller login ONLY when the viewer is the seller; otherwise <c>null</c>.</summary>
    public string? SellerLogin { get; init; }

    /// <summary>Gets the seller character name.</summary>
    public string SellerCharacter { get; init; } = string.Empty;

    /// <summary>Gets the buyer login ONLY when the viewer is the buyer; otherwise <c>null</c>.</summary>
    public string? BuyerLogin { get; init; }

    /// <summary>Gets the buyer character name (counterparty shown by character name only).</summary>
    public string BuyerCharacter { get; init; } = string.Empty;

    /// <summary>Gets the offered items.</summary>
    public IReadOnlyList<EscrowOfferedItem> OfferedItems { get; init; } = [];

    /// <summary>Gets the offered Zen amount.</summary>
    public long OfferedZen { get; init; }

    /// <summary>Gets the offered jewel stacks.</summary>
    public IReadOnlyDictionary<string, long> OfferedJewels { get; init; } = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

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

    /// <summary>Gets the UTC creation timestamp.</summary>
    public DateTime CreatedUtc { get; init; }

    /// <summary>Gets the UTC expiry timestamp.</summary>
    public DateTime DeadlineUtc { get; init; }

    /// <summary>Gets the creation timestamp formatted in the host's configured time zone.</summary>
    public string CreatedDisplay { get; init; } = string.Empty;

    /// <summary>Gets the expiry timestamp formatted in the host's configured time zone.</summary>
    public string DeadlineDisplay { get; init; } = string.Empty;
}

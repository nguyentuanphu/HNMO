// <copyright file="EscrowPublicContractView.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

/// <summary>Sanitized public-facing open escrow contract summary (NO account logins, NO private transfer details, NO raw item serials).</summary>
public sealed record EscrowPublicContractView
{
    /// <summary>Gets the short contract identifier.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Gets the realm identifier.</summary>
    public string Realm { get; init; } = "s6";

    /// <summary>Gets the seller character name (never the login name).</summary>
    public string SellerCharacter { get; init; } = string.Empty;

    /// <summary>Gets the offered item summaries (without raw serials).</summary>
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

    /// <summary>Gets the optional public bank name when mediated mode is active.</summary>
    public string? BankName { get; init; }

    /// <summary>Gets the optional seller bond amount when mediated mode is active.</summary>
    public long SellerBondAmount { get; init; }
}

// <copyright file="EscrowCreateRequest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

/// <summary>Request payload for creating a validated escrow contract.</summary>
public sealed record EscrowCreateRequest
{
    /// <summary>Gets a value indicating whether the caller is signed in to an authenticated player account.</summary>
    public bool IsAuthenticated { get; init; } = true;

    /// <summary>Gets the seller account login (from session).</summary>
    public string SellerLogin { get; init; } = string.Empty;

    /// <summary>Gets the seller character name (from session).</summary>
    public string SellerCharacter { get; init; } = string.Empty;

    /// <summary>Gets the account registration UTC timestamp used for minimum account age checks.</summary>
    public DateTime? AccountRegisteredUtc { get; init; }

    /// <summary>Gets the account's stored second password / security code.</summary>
    public string? AccountSecurityCode { get; init; }

    /// <summary>Gets the second password / PIN supplied by the caller.</summary>
    public string? ProvidedSecondPassword { get; init; }

    /// <summary>Gets the optional realm identifier (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</summary>
    public string Realm { get; init; } = "s6";

    /// <summary>Gets the optional target buyer login or character name (blank for open public contract).</summary>
    public string? TargetBuyer { get; init; }

    /// <summary>Gets the offered items list.</summary>
    public IReadOnlyList<EscrowOfferedItem> OfferedItems { get; init; } = [];

    /// <summary>Gets the offered Zen amount.</summary>
    public long OfferedZen { get; init; }

    /// <summary>Gets the offered jewel stacks keyed by currency name.</summary>
    public IReadOnlyDictionary<string, long> OfferedJewels { get; init; } = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the requested price currency.</summary>
    public string PriceCurrency { get; init; } = string.Empty;

    /// <summary>Gets the requested positive price amount.</summary>
    public long PriceAmount { get; init; }

    /// <summary>Gets the optional deadline in hours (default 24, clamped 1..host max).</summary>
    public int? DeadlineHours { get; init; }

    /// <summary>Gets a value indicating whether the caller explicitly confirmed a high-value contract.</summary>
    public bool ConfirmHighValue { get; init; }
}

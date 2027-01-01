// <copyright file="PublicItemTrailRequest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

/// <summary>Request parameters for the optional public item trail.</summary>
public sealed record PublicItemTrailRequest
{
    /// <summary>Gets the target realm name (defaults to <c>s6</c>; accepts <c>s6</c>/<c>SeasonSix</c>, <c>s9</c>/<c>SeasonNine</c>, <c>arena</c>, <c>classic</c>).</summary>
    public string? Realm { get; init; }

    /// <summary>Gets the optional inclusive start calendar date in strict <c>yyyy-MM-dd</c> format.</summary>
    public string? StartDate { get; init; }

    /// <summary>Gets the optional inclusive end calendar date in strict <c>yyyy-MM-dd</c> format.</summary>
    public string? EndDate { get; init; }

    /// <summary>Gets the optional event category (<c>pickup</c>, <c>drop</c>, <c>box</c>, <c>craft</c>, <c>upgrade</c>, <c>resonance</c>, <c>boss</c>, or <c>player-kill</c>).</summary>
    public string? EventCategory { get; init; }

    /// <summary>Gets the optional character filter (ignored server-side when name masking is enabled).</summary>
    public string? Character { get; init; }

    /// <summary>Gets the optional item search text (trimmed and capped at 60 characters).</summary>
    public string? ItemSearch { get; init; }

    /// <summary>Gets the 1-based page number (minimum <c>1</c>).</summary>
    public int Page { get; init; } = 1;

    /// <summary>Gets the page size (clamped to <c>1..100</c>, default <c>25</c>).</summary>
    public int Limit { get; init; } = 25;

    /// <summary>Gets the client address used for per-address rate limiting.</summary>
    public string ClientAddress { get; init; } = "unknown";
}

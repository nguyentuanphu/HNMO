// <copyright file="PublicItemTrailRequest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

/// <summary>Request parameters for the optional public item trail.</summary>
public sealed record PublicItemTrailRequest
{
    /// <summary>Gets the target realm name (e.g. s6, s9, arena, classic).</summary>
    public string Realm { get; init; } = string.Empty;

    /// <summary>Gets the optional inclusive UTC start timestamp.</summary>
    public DateTime? FromUtc { get; init; }

    /// <summary>Gets the optional inclusive UTC end timestamp.</summary>
    public DateTime? ToUtc { get; init; }

    /// <summary>Gets the optional event type name matching <see cref="ActivityEventKind"/>.</summary>
    public string? EventType { get; init; }

    /// <summary>Gets the optional item search text (capped at 60 characters).</summary>
    public string? ItemSearch { get; init; }

    /// <summary>Gets the optional character filter (ignored when masking is enabled).</summary>
    public string? Character { get; init; }

    /// <summary>Gets the 1-based page number.</summary>
    public int Page { get; init; } = 1;

    /// <summary>Gets the page size (<c>1..100</c>, default <c>25</c>).</summary>
    public int PageSize { get; init; } = 25;

    /// <summary>Gets the client address used for per-address rate limiting.</summary>
    public string ClientAddress { get; init; } = "unknown";
}

// <copyright file="PublicItemTrailResponse.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

/// <summary>Response returned by <see cref="PublicItemTrailService"/>.</summary>
public sealed record PublicItemTrailResponse
{
    /// <summary>Gets the HTTP-aligned status.</summary>
    public PublicItemTrailStatus Status { get; init; }

    /// <summary>Gets the optional error message.</summary>
    public string? Error { get; init; }

    /// <summary>Gets the retry delay when <see cref="Status"/> is <see cref="PublicItemTrailStatus.RateLimited"/>.</summary>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>Gets a value indicating whether this response was served from the 15-second cache.</summary>
    public bool FromCache { get; init; }

    /// <summary>Gets the 1-based page number.</summary>
    public int Page { get; init; } = 1;

    /// <summary>Gets the effective page size (<c>1..100</c>).</summary>
    public int PageSize { get; init; } = 25;

    /// <summary>Gets the returned public trail entries.</summary>
    public IReadOnlyList<PublicItemTrailEntry> Entries { get; init; } = [];
}

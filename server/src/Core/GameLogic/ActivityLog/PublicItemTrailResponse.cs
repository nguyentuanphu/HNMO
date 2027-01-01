// <copyright file="PublicItemTrailResponse.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

/// <summary>Schema v1 response returned by <see cref="PublicItemTrailService"/>.</summary>
public sealed record PublicItemTrailResponse
{
    /// <summary>Current public item trail response schema version.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Gets the HTTP-aligned outcome status.</summary>
    public PublicItemTrailStatus Status { get; init; }

    /// <summary>Gets the schema version (<c>1</c>).</summary>
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary>Gets the normalized realm key.</summary>
    public string Realm { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether character names are masked for this realm.</summary>
    public bool NamesMasked { get; init; }

    /// <summary>Gets the 1-based page number.</summary>
    public int Page { get; init; } = 1;

    /// <summary>Gets the effective page size (<c>1..100</c>).</summary>
    public int Limit { get; init; } = 25;

    /// <summary>Gets the total number of matching entries across all pages.</summary>
    public int Total { get; init; }

    /// <summary>Gets the returned public trail entries.</summary>
    public IReadOnlyList<PublicItemTrailEntry> Entries { get; init; } = [];

    /// <summary>Gets the optional error message.</summary>
    public string? Error { get; init; }

    /// <summary>Gets the retry delay when <see cref="Status"/> is <see cref="PublicItemTrailStatus.RateLimited"/>.</summary>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>Gets the retry delay in milliseconds when rate limited.</summary>
    public long? RetryAfterMs => this.RetryAfter is { } retry ? Math.Max(1L, (long)Math.Ceiling(retry.TotalMilliseconds)) : null;

    /// <summary>Gets a value indicating whether this response was served from the 15-second cache.</summary>
    public bool FromCache { get; init; }
}

// <copyright file="ActivityLogQuery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

/// <summary>Filter and paging options for querying <see cref="ActivityLogService"/>.</summary>
public sealed record ActivityLogQuery
{
    /// <summary>Gets the single account substring filter (matches primary or partner account).</summary>
    public string? Account { get; init; }

    /// <summary>Gets the optional second account filter paired with <see cref="Account"/> (strictly unordered pair; ignored when <see cref="Account"/> is blank).</summary>
    public string? PartnerAccount { get; init; }

    /// <summary>Gets the unordered pair of accounts (matches events between A and B in either direction).</summary>
    public (string First, string Second)? AccountPair { get; init; }

    /// <summary>Gets the character filter (matches primary or partner character).</summary>
    public string? Character { get; init; }

    /// <summary>Gets the case-insensitive item text filter (matches summary, snapshot descriptions, or serial strings).</summary>
    public string? ItemText { get; init; }

    /// <summary>Gets the exact permanent origin serial filter.</summary>
    public Guid? OriginSerial { get; init; }

    /// <summary>Gets the single event kind filter.</summary>
    public ActivityEventKind? Kind { get; init; }

    /// <summary>Gets the allowed event kind set filter.</summary>
    public IReadOnlySet<ActivityEventKind>? AllowedKinds { get; init; }

    /// <summary>Gets the combat mode filter (case-insensitive).</summary>
    public string? CombatMode { get; init; }

    /// <summary>Gets the inclusive UTC start timestamp filter.</summary>
    public DateTime? FromUtc { get; init; }

    /// <summary>Gets the inclusive UTC end timestamp filter.</summary>
    public DateTime? ToUtc { get; init; }

    /// <summary>Gets a value indicating whether bot events are excluded before applying limits. Defaults to <c>true</c>.</summary>
    public bool ExcludeBots { get; init; } = true;

    /// <summary>Gets accounts excluded from results (case-insensitive).</summary>
    public IReadOnlySet<string>? ExcludedAccounts { get; init; }

    /// <summary>Gets characters excluded from results (case-insensitive).</summary>
    public IReadOnlySet<string>? ExcludedCharacters { get; init; }

    /// <summary>Gets a value indicating whether entries with blank primary accounts are excluded.</summary>
    public bool RequireNonBlankAccount { get; init; }

    /// <summary>Gets the result limit (<c>1..2,000</c>, default <c>200</c>). Ignored when <see cref="Unlimited"/> is <c>true</c>.</summary>
    public int? Limit { get; init; }

    /// <summary>Gets a value indicating whether internal callers waive the maximum result limit.</summary>
    public bool Unlimited { get; init; }

    /// <summary>Gets the zero-based offset for paged queries.</summary>
    public int Offset { get; init; }
}

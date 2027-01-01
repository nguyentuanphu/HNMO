// <copyright file="PublicItemTrailEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

/// <summary>
/// Sanitized schema v1 public item trail entry.
/// Never exposes account login names, internal account identifiers, or raw item serials.
/// </summary>
public sealed record PublicItemTrailEntry
{
    /// <summary>Gets the event timestamp in UTC (ISO-8601 when serialized).</summary>
    public DateTime TimestampUtc { get; init; }

    /// <summary>Gets the event category (<c>pickup</c>, <c>drop</c>, <c>box</c>, <c>craft</c>, <c>upgrade</c>, <c>resonance</c>, <c>boss</c>, or <c>player-kill</c>).</summary>
    public string EventCategory { get; init; } = string.Empty;

    /// <summary>Gets the character name (masked when host masking is enabled).</summary>
    public string Character { get; init; } = string.Empty;

    /// <summary>Gets the sanitized source label.</summary>
    public string SourceLabel { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether the item is flagged as a fun-mode copy (<c>false</c> in Core today).</summary>
    public bool IsFunModeCopy { get; init; }

    /// <summary>Gets the sanitized item summary (never includes raw item serials).</summary>
    public PublicItemTrailItemSummary Item { get; init; } = new();
}

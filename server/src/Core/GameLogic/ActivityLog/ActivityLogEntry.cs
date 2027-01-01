// <copyright file="ActivityLogEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

/// <summary>A single immutable activity log record.</summary>
public sealed record ActivityLogEntry
{
    /// <summary>Gets the unique monotonic row ID (preserved across retries).</summary>
    public long RowId { get; init; }

    /// <summary>Gets the event timestamp in UTC.</summary>
    public DateTime TimestampUtc { get; init; }

    /// <summary>Gets the computed expiry timestamp in UTC.</summary>
    public DateTime ExpiresAtUtc { get; init; }

    /// <summary>Gets the event kind.</summary>
    public ActivityEventKind Kind { get; init; }

    /// <summary>Gets the primary account login name.</summary>
    public string Account { get; init; } = string.Empty;

    /// <summary>Gets the primary character name.</summary>
    public string Character { get; init; } = string.Empty;

    /// <summary>Gets the partner account login name, if applicable.</summary>
    public string? PartnerAccount { get; init; }

    /// <summary>Gets the partner character name, if applicable.</summary>
    public string? PartnerCharacter { get; init; }

    /// <summary>Gets the concise item summary text.</summary>
    public string ItemSummary { get; init; } = string.Empty;

    /// <summary>Gets optional legacy item identifiers retained from imported/older logs.</summary>
    public string? LegacyItemIds { get; init; }

    /// <summary>Gets the permanent item origin serials involved in this event.</summary>
    public IReadOnlyList<Guid> OriginSerials { get; init; } = [];

    /// <summary>Gets the before-event item snapshots (capped at 64 items).</summary>
    public IReadOnlyList<ActivityItemSnapshot> BeforeItems { get; init; } = [];

    /// <summary>Gets the after-event item snapshots (capped at 64 items).</summary>
    public IReadOnlyList<ActivityItemSnapshot> AfterItems { get; init; } = [];

    /// <summary>Gets the game server ID.</summary>
    public int ServerId { get; init; }

    /// <summary>Gets the map number, if applicable.</summary>
    public short? MapNumber { get; init; }

    /// <summary>Gets the combat mode (e.g., field, duel, arena, castle siege, mini-game, guild war).</summary>
    public string? CombatMode { get; init; }

    /// <summary>Gets the pickup quantity (for floor pickups and partial stack merges).</summary>
    public int? PickupQuantity { get; init; }

    /// <summary>Gets the Zen delta.</summary>
    public long ZenChange { get; init; }

    /// <summary>Gets optional extra event details.</summary>
    public string? Details { get; init; }

    /// <summary>Gets a value indicating whether the event originated from a bot.</summary>
    public bool IsBot { get; init; }
}

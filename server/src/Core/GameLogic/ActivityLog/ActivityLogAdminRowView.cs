// <copyright file="ActivityLogAdminRowView.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

/// <summary>Admin viewer projection of an <see cref="ActivityLogEntry"/> with host-timezone timestamp and CSV origin serials.</summary>
public sealed record ActivityLogAdminRowView
{
    /// <summary>Gets the sortable monotonic row ID.</summary>
    public long RowId { get; init; }

    /// <summary>Gets the UTC timestamp.</summary>
    public DateTime TimestampUtc { get; init; }

    /// <summary>Gets the timestamp converted to the host's configured time zone.</summary>
    public DateTime TimestampHost { get; init; }

    /// <summary>Gets the host time zone identifier used for <see cref="TimestampHost"/>.</summary>
    public string HostTimeZoneId { get; init; } = string.Empty;

    /// <summary>Gets the activity event kind.</summary>
    public ActivityEventKind Kind { get; init; }

    /// <summary>Gets the primary account login name.</summary>
    public string Account { get; init; } = string.Empty;

    /// <summary>Gets the primary character name.</summary>
    public string Character { get; init; } = string.Empty;

    /// <summary>Gets the optional partner account login name.</summary>
    public string? PartnerAccount { get; init; }

    /// <summary>Gets the optional partner character or NPC name.</summary>
    public string? PartnerCharacter { get; init; }

    /// <summary>Gets the readable item summary.</summary>
    public string ItemSummary { get; init; } = string.Empty;

    /// <summary>Gets optional older/legacy item identifiers.</summary>
    public string? LegacyItemIds { get; init; }

    /// <summary>Gets the comma-separated permanent origin serials.</summary>
    public string OriginSerialsCsv { get; init; } = string.Empty;

    /// <summary>Gets optional before-event item snapshots.</summary>
    public IReadOnlyList<ActivityItemSnapshot> BeforeItems { get; init; } = [];

    /// <summary>Gets optional after-event item snapshots.</summary>
    public IReadOnlyList<ActivityItemSnapshot> AfterItems { get; init; } = [];

    /// <summary>Gets the sub-server ID.</summary>
    public int ServerId { get; init; }

    /// <summary>Gets the map number, if applicable.</summary>
    public short? MapNumber { get; init; }

    /// <summary>Gets the player-kill combat mode, if applicable.</summary>
    public string? CombatMode { get; init; }

    /// <summary>Gets the optional pickup quantity.</summary>
    public int? PickupQuantity { get; init; }

    /// <summary>Gets the Zen delta.</summary>
    public long ZenChange { get; init; }

    /// <summary>Gets optional extra context text.</summary>
    public string? Details { get; init; }

    /// <summary>Gets a value indicating whether a bot was involved.</summary>
    public bool IsBot { get; init; }
}

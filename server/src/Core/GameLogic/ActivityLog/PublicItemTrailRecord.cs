// <copyright file="PublicItemTrailRecord.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

/// <summary>
/// Sanitized record persisted by <see cref="PublicItemTrailStore"/>.
/// Account logins, internal account identifiers, and raw item serials are stripped before ingest.
/// </summary>
public sealed record PublicItemTrailRecord
{
    /// <summary>Gets the event timestamp in UTC.</summary>
    public DateTime TimestampUtc { get; init; }

    /// <summary>Gets the normalized realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</summary>
    public string Realm { get; init; } = "s6";

    /// <summary>Gets the public event category.</summary>
    public string EventCategory { get; init; } = string.Empty;

    /// <summary>Gets the unmasked character name (masked at query time when masking is enabled).</summary>
    public string Character { get; init; } = string.Empty;

    /// <summary>Gets the sanitized source label.</summary>
    public string SourceLabel { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether the item is flagged as a fun-mode copy (<c>false</c> in Core today).</summary>
    public bool IsFunModeCopy { get; init; }

    /// <summary>Gets the sanitized item summary (never includes raw serials).</summary>
    public PublicItemTrailItemSummary Item { get; init; } = new();

    /// <summary>Attempts to project an internal <see cref="ActivityLogEntry"/> onto a sanitized <see cref="PublicItemTrailRecord"/>.</summary>
    /// <param name="entry">The internal activity entry.</param>
    /// <param name="realm">The normalized realm key.</param>
    /// <param name="record">The sanitized public record when eligible.</param>
    /// <returns><c>true</c> if eligible for the public trail; otherwise <c>false</c>.</returns>
    public static bool TryFromActivityEntry(ActivityLogEntry entry, string realm, out PublicItemTrailRecord record)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.IsBot || !PublicItemTrailCategories.TryMapFromActivityEntry(entry, out var category, out var sourceLabel))
        {
            record = null!;
            return false;
        }

        var snapshot = entry.AfterItems.Count > 0
            ? entry.AfterItems[0]
            : entry.BeforeItems.Count > 0
                ? entry.BeforeItems[0]
                : null;

        var itemSummary = snapshot is not null
            ? PublicItemTrailItemSummary.FromSnapshot(snapshot)
            : new PublicItemTrailItemSummary
            {
                NameEn = entry.ItemSummary ?? string.Empty,
            };

        var ts = entry.TimestampUtc.Kind switch
        {
            DateTimeKind.Utc => entry.TimestampUtc,
            DateTimeKind.Local => entry.TimestampUtc.ToUniversalTime(),
            _ => DateTime.SpecifyKind(entry.TimestampUtc, DateTimeKind.Utc),
        };

        record = new PublicItemTrailRecord
        {
            TimestampUtc = ts,
            Realm = realm,
            EventCategory = category,
            Character = entry.Character ?? string.Empty,
            SourceLabel = sourceLabel,
            IsFunModeCopy = false,
            Item = itemSummary,
        };
        return true;
    }
}

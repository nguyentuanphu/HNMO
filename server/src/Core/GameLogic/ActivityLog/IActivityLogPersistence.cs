// <copyright file="IActivityLogPersistence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

/// <summary>Persistence seam for storing, reading, and archiving individual activity log rows.</summary>
public interface IActivityLogPersistence
{
    /// <summary>Appends a batch of activity log rows as individual persisted records.</summary>
    /// <param name="storageKey">The active storage key.</param>
    /// <param name="rows">The rows to append.</param>
    void AppendRows(string storageKey, IReadOnlyList<ActivityLogEntry> rows);

    /// <summary>Reads all valid rows from <paramref name="storageKey"/>, skipping any individually corrupted rows.</summary>
    /// <param name="storageKey">The active storage key.</param>
    /// <param name="corruptRowsSkipped">Receives the count of corrupt rows skipped during deserialization.</param>
    /// <returns>The deserialized valid rows.</returns>
    IReadOnlyList<ActivityLogEntry> ReadRows(string storageKey, out int corruptRowsSkipped);

    /// <summary>Moves rows past retention cutoff or explicit expiry from active storage to archive storage.</summary>
    /// <param name="storageKey">The active storage key.</param>
    /// <param name="archiveKey">The archive storage key.</param>
    /// <param name="nowUtc">The current UTC timestamp (compared against <see cref="ActivityLogEntry.ExpiresAtUtc"/>).</param>
    /// <param name="retentionCutoffUtc">The UTC retention cutoff (compared against <see cref="ActivityLogEntry.TimestampUtc"/>).</param>
    /// <returns>The number of rows archived.</returns>
    int ArchiveExpired(string storageKey, string archiveKey, DateTime nowUtc, DateTime retentionCutoffUtc);

    /// <summary>Counts archived rows whose event timestamp is strictly older than <paramref name="cutoffUtc"/>.</summary>
    /// <param name="archiveKey">The archive storage key.</param>
    /// <param name="cutoffUtc">The UTC cutoff timestamp.</param>
    /// <returns>The count of matching archived rows.</returns>
    int CountArchivedOlderThan(string archiveKey, DateTime cutoffUtc) => 0;

    /// <summary>Deletes archived rows whose event timestamp is strictly older than <paramref name="cutoffUtc"/>.</summary>
    /// <param name="archiveKey">The archive storage key.</param>
    /// <param name="cutoffUtc">The UTC cutoff timestamp.</param>
    /// <returns>The count of deleted archived rows.</returns>
    int DeleteArchivedOlderThan(string archiveKey, DateTime cutoffUtc) => 0;
}

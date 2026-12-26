// <copyright file="IArchivedActivityCleanupBackend.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Preview summary for cleaning up archived activity log records in a season database.
/// </summary>
/// <param name="SeasonName">Display name of the target season database.</param>
/// <param name="RowCount">Number of eligible archived activity rows.</param>
/// <param name="EstimatedBytes">Estimated storage size in bytes.</param>
public sealed record ArchivedActivityCleanupPreview(string SeasonName, int RowCount, long EstimatedBytes);

/// <summary>
/// Outcome of an archived activity log backup-and-delete run.
/// </summary>
/// <param name="DeletedRows">Number of deleted archived activity rows.</param>
/// <param name="BackupFileName">Name of the compressed backup file in the backup folder.</param>
/// <param name="BackupPath">Full path of the compressed backup file.</param>
public sealed record ArchivedActivityCleanupResult(int DeletedRows, string BackupFileName, string BackupPath);

/// <summary>
/// Backend capability for safely previewing, backing up, verifying, and deleting old archived activity records.
/// </summary>
public interface IArchivedActivityCleanupBackend
{
    /// <summary>Counts eligible archived activity rows and estimates their storage size.</summary>
    Task<ArchivedActivityCleanupPreview> PreviewArchivedActivityAsync(
        string seasonName,
        int olderThanDays,
        CancellationToken cancellationToken = default);

    /// <summary>Exports, verifies, and deletes eligible archived activity rows in small batches.</summary>
    Task<ArchivedActivityCleanupResult> CleanupArchivedActivityAsync(
        string seasonName,
        string backupDirectory,
        int olderThanDays,
        int batchSize = 500,
        CancellationToken cancellationToken = default);
}

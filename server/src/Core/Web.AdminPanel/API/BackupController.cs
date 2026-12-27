// <copyright file="BackupController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Threading;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>Provides database backup and snapshot downloads (§2.6, §6).</summary>
[ApiController]
[Route("admin/backup")]
[Authorize(Policy = AdminPolicies.Administrator)]
public sealed class BackupController(
    BackupController.IDatabaseBackupService? backupService = null,
    BackupController.IDatabaseSnapshotService? snapshotService = null) : ControllerBase
{
    /// <summary>Abstraction for creating a full database backup.</summary>
    public interface IDatabaseBackupService
    {
        /// <summary>Creates a backup archive.</summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The archive bytes.</returns>
        Task<byte[]> CreateBackupAsync(CancellationToken cancellationToken);
    }

    /// <summary>Abstraction for creating a database snapshot.</summary>
    public interface IDatabaseSnapshotService
    {
        /// <summary>Creates a snapshot archive.</summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The archive bytes.</returns>
        Task<byte[]> CreateSnapshotAsync(CancellationToken cancellationToken);
    }

    /// <summary>Downloads a full database backup archive.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The backup archive or 404.</returns>
    [HttpGet("full")]
    public async Task<IActionResult> DownloadBackupAsync(CancellationToken cancellationToken)
    {
        if (backupService is null)
        {
            return this.NotFound();
        }

        var bytes = await backupService.CreateBackupAsync(cancellationToken).ConfigureAwait(false);
        return this.File(bytes, "application/zip", $"hnmo-backup-{DateTime.UtcNow:yyyy-MM-dd_HH-mm-ss}.zip");
    }

    /// <summary>Downloads a database snapshot archive, or 404 when snapshot service is unavailable (§6).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The snapshot archive or 404.</returns>
    [HttpGet("snapshot")]
    public async Task<IActionResult> DownloadSnapshotAsync(CancellationToken cancellationToken)
    {
        if (snapshotService is null)
        {
            return this.NotFound();
        }

        var bytes = await snapshotService.CreateSnapshotAsync(cancellationToken).ConfigureAwait(false);
        return this.File(bytes, "application/zip", $"hnmo-snapshot-{DateTime.UtcNow:yyyy-MM-dd_HH-mm-ss}.zip");
    }
}

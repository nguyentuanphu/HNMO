// <copyright file="RestoreSnapshotInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;

/// <summary>
/// Public metadata for a leftover crash-recovery snapshot inside <c>save/restore-snapshots/</c>.
/// </summary>
/// <param name="Id">Sanitized snapshot directory identifier.</param>
/// <param name="CreatedSydney">Creation time formatted in Sydney local time.</param>
/// <param name="CreatedUtc">Creation timestamp in UTC.</param>
/// <param name="BackupFileName">Optional backup archive filename being restored when the snapshot was taken.</param>
/// <param name="HasSaveFiles">Whether pre-restore <c>save/</c> files were captured.</param>
/// <param name="Databases">Allowlisted databases captured in the snapshot.</param>
/// <param name="PreExistingDatabases">Allowlisted databases that existed before the restore started.</param>
/// <param name="TargetDatabases">Allowlisted databases targeted by the interrupted restore.</param>
/// <param name="CanRollback">Whether this snapshot holds an <c>in-progress</c> manifest permitting rollback.</param>
/// <param name="State">Persisted manifest state when present (e.g., <c>in-progress</c>); <c>null</c> when incomplete without a manifest.</param>
public sealed record RestoreSnapshotInfo(
    string Id,
    string CreatedSydney,
    DateTimeOffset CreatedUtc,
    string? BackupFileName,
    bool HasSaveFiles,
    IReadOnlyList<string> Databases,
    IReadOnlyList<string> PreExistingDatabases,
    IReadOnlyList<string> TargetDatabases,
    bool CanRollback = true,
    string? State = null);

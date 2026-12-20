// <copyright file="ClientUpdateJournalFile.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>
/// Per-file update transaction entry recorded in <see cref="ClientUpdateJournal"/>.
/// </summary>
/// <param name="RelativePath">Normalized slash-separated relative path under client root.</param>
/// <param name="StagingFilePath">Full path to verified staged file.</param>
/// <param name="TargetFilePath">Full destination path in client root.</param>
/// <param name="ExpectedSha256">Expected lowercase hex SHA-256 digest.</param>
/// <param name="ExpectedSize">Expected payload byte length.</param>
/// <param name="BackupPath">Backup file path used if rollback is triggered.</param>
/// <param name="TargetExistedBefore">Whether <paramref name="TargetFilePath"/> existed prior to apply.</param>
/// <param name="AppliedToTarget">Whether the new file has been written to target.</param>
/// <param name="RolledBack">Whether backup restoration or cleanup has been completed.</param>
public sealed record ClientUpdateJournalFile(
    string RelativePath,
    string StagingFilePath,
    string TargetFilePath,
    string ExpectedSha256,
    long ExpectedSize,
    string BackupPath,
    bool TargetExistedBefore,
    bool AppliedToTarget,
    bool RolledBack);

// <copyright file="BackupRestoreResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

/// <summary>Result of a backup restore attempt.</summary>
/// <param name="Succeeded">Whether the restore completed and swapped into place.</param>
/// <param name="RolledBack">Whether a partial failure occurred and the original database was restored and accepting connections again.</param>
/// <param name="Error">Error summary when <paramref name="Succeeded"/> is <c>false</c>.</param>
/// <param name="CleanupSucceeded">Whether temporary/old copy cleanup succeeded (reported separately from <paramref name="RolledBack"/>).</param>
/// <param name="CleanupError">Cleanup error message if removing the temporary or old copy failed.</param>
public sealed record BackupRestoreResult(
    bool Succeeded,
    bool RolledBack,
    string? Error,
    bool CleanupSucceeded = true,
    string? CleanupError = null);

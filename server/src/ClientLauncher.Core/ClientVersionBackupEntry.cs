// <copyright file="ClientVersionBackupEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>
/// Tracks backed-up <c>version.txt</c> / <c>release-version.txt</c> files for update rollback.
/// </summary>
/// <param name="TargetPath">Full path to the version marker file.</param>
/// <param name="BackupPath">Backup copy path.</param>
/// <param name="ExistedBefore">Whether the marker existed prior to update.</param>
public sealed record ClientVersionBackupEntry(
    string TargetPath,
    string BackupPath,
    bool ExistedBefore);

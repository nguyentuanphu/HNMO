// <copyright file="EncryptedBackupImportResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Result of decrypting and importing an encrypted backup file into <c>save/backups</c>.</summary>
/// <param name="Backup">The imported backup metadata.</param>
/// <param name="Origin">Whether the backup came from this HNMO folder or another computer.</param>
/// <param name="IsLegacyUnverified">True when the inner zip lacks format 2 SHA-256 checksums.</param>
public sealed record EncryptedBackupImportResult(BackupInfo Backup, BackupOrigin Origin, bool IsLegacyUnverified);

// <copyright file="BackupInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

/// <summary>
/// Information about a backup archive in <c>save/backups</c>.
/// </summary>
/// <param name="FileName">Archive file name.</param>
/// <param name="SizeBytes">Archive size in bytes.</param>
/// <param name="CreatedSydney">Creation timestamp formatted in Sydney time.</param>
/// <param name="HasDatabaseDump">Whether the archive contains a database dump (<c>database.sql</c>).</param>
/// <param name="Databases">
/// The realm databases inside (<c>hnmo</c> is Season 6.3 and the shared accounts, or only the shared accounts when
/// Season 6.3 has its own <c>hnmo_s6</c>; <c>hnmo_s9</c>, <c>hnmo_arena</c>,
/// <c>hnmo_classic</c>): empty when the backup has no database dump, null for a backup made before HNMO recorded it.
/// </param>
/// <param name="IsEncrypted">Whether the archive is encrypted with AES-256-GCM using an external backup key.</param>
/// <param name="HasChecksums">Whether the archive records SHA-256 checksums for verification before restore (format 2).</param>
/// <param name="IsLegacyFormat">Whether the archive uses an older unhashed format (format 1 or missing manifest).</param>
/// <param name="SeparateSeasonSix">
/// The mode the backup was made in: <c>true</c> when Season 6.3 had its own database, <c>false</c> when it shared one with
/// the accounts, null when the backup doesn't say it. A restore brings this mode back.
/// </param>
public sealed record BackupInfo(
    string FileName,
    long SizeBytes,
    string CreatedSydney,
    bool HasDatabaseDump = false,
    IReadOnlyList<string>? Databases = null,
    bool IsEncrypted = false,
    bool HasChecksums = false,
    bool IsLegacyFormat = false,
    bool? SeparateSeasonSix = null);

/// <summary>The <c>backup-contents.json</c> entry of a backup (i273, extended in format 2 with SHA-256 checksums).</summary>
/// <param name="Format">The entry's format: 1 (legacy, unhashed) or 2 (with per-entry SHA-256 checksums).</param>
/// <param name="Databases">The databases, empty without a dump.</param>
/// <param name="EntrySha256">Optional lowercase hex SHA-256 checksums keyed by archive entry full name (format 2).</param>
/// <param name="Manual">Whether the backup was created manually; manual backups are never pruned by automatic retention.</param>
/// <param name="SeparateSeasonSix">The mode, as in <see cref="BackupInfo"/>; null in a backup of an older HNMO.</param>
public sealed record BackupContents(
    int Format,
    IReadOnlyList<string> Databases,
    IReadOnlyDictionary<string, string>? EntrySha256 = null,
    bool Manual = false,
    bool? SeparateSeasonSix = null)
{
    /// <summary>Legacy backup manifest format without SHA-256 checksums.</summary>
    public const int LegacyFormatVersion = 1;

    /// <summary>Current backup manifest format carrying per-entry SHA-256 checksums.</summary>
    public const int CurrentFormatVersion = 2;
}

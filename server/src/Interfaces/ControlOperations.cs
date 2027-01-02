// <copyright file="ControlOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Shared helper operations for the HNMO Control page (backups, Sydney time formatting,
/// update release parsing, and log tailing).
/// </summary>
public static class ControlOperations
{
    /// <summary>
    /// The host secret of the running launcher (bridge HostSetupSecret: a new one at every start). It is never backed up or
    /// restored: a restore while HNMO runs (the updater's rollback) put the older secret back, and the tray and the host
    /// commands, which read this file, were refused (HTTP 403) until the next start.
    /// </summary>
    public const string HostSetupTokenFileName = "host-setup.token";

    /// <summary>
    /// Paired management device credentials (<c>save/paired-devices.json</c>). Never included in backups or restores.
    /// </summary>
    public const string PairedDevicesFileName = "paired-devices.json";

    /// <summary>The emergency lock of the launcher in the save folder; there while HNMO is locked. Never in a backup.</summary>
    public const string HostLockFileName = "host-lock.json";

    /// <summary>
    /// The files of the save folder that make up the server's identity: the install id (the folder code for the hub and the
    /// licence's folder limit) and the hub's state for this server (<c>developer-hub.json</c>: report times, the last licence
    /// request with the host's name and contact, withdrawn licences, the error-report key, the folder-limit switch). A
    /// restore from another folder writes them only when the host takes the backup's identity
    /// (<see cref="InstallIdChoice.TakeBackup"/>).
    /// </summary>
    public static readonly IReadOnlyList<string> IdentityFileNames = [FolderIdentity.InstallIdFileName, HubFolderLimits.StateFileName];

    /// <summary>How paths in the save folder compare: without case on Windows, as the file system does.</summary>
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>Environment variable overriding the client-update private signing key file path.</summary>
    public const string ClientUpdateSigningKeyFileVariableName = "HNMO_CLIENT_UPDATE_SIGNING_KEY_FILE";

    /// <summary>Subfolder inside <c>save/</c> storing pre-restore crash/rollback snapshots.</summary>
    public const string RestoreSnapshotDirectoryName = "restore-snapshots";

    /// <summary>Manifest filename inside a pre-restore snapshot folder.</summary>
    public const string RestoreSnapshotManifestFileName = "snapshot-manifest.json";

    /// <summary>The restore log in the save folder (<c>save/logs/restore.log</c>): one line per restore.</summary>
    public const string RestoreLogRelativePath = "logs/restore.log";

    private static readonly object BackupRestoreGate = new();
    private static readonly AsyncLocal<bool> CurrentFlowHoldsRestoreLease = new();
    private static int _activeBackupCount;
    private static int _activeRestoreCount;

    /// <summary>Gets a value indicating whether a coordinated backup operation is currently active.</summary>
    public static bool IsBackupInProgress => Volatile.Read(ref _activeBackupCount) > 0;

    /// <summary>Gets a value indicating whether a coordinated restore operation is currently active.</summary>
    public static bool IsRestoreInProgress => Volatile.Read(ref _activeRestoreCount) > 0;

    /// <summary>
    /// Atomically acquires the shared backup lease when no backup or restore is currently in progress.
    /// </summary>
    /// <param name="lease">The lease to dispose when the backup completes.</param>
    /// <returns><see langword="true"/> if acquired; otherwise <see langword="false"/>.</returns>
    public static bool TryBeginBackup(out IDisposable lease)
    {
        lock (BackupRestoreGate)
        {
            if (_activeBackupCount > 0 || _activeRestoreCount > 0)
            {
                lease = NoOpLease.Instance;
                return false;
            }

            _activeBackupCount++;
            lease = new CoordinationLease(isBackup: true);
            return true;
        }
    }

    /// <summary>
    /// Atomically acquires the shared restore lease when no backup or restore is currently in progress.
    /// </summary>
    /// <param name="lease">The lease to dispose when the restore completes.</param>
    /// <returns><see langword="true"/> if acquired; otherwise <see langword="false"/>.</returns>
    public static bool TryBeginRestore(out IDisposable lease)
    {
        lock (BackupRestoreGate)
        {
            if (_activeBackupCount > 0 || _activeRestoreCount > 0)
            {
                lease = NoOpLease.Instance;
                return false;
            }

            _activeRestoreCount++;
            CurrentFlowHoldsRestoreLease.Value = true;
            lease = new CoordinationLease(isBackup: false);
            return true;
        }
    }

    /// <summary>
    /// Formats a UTC timestamp in Sydney local time (<c>yyyy-MM-dd HH:mm:ss</c>).
    /// </summary>
    /// <param name="utcTime">The UTC timestamp.</param>
    /// <returns>The formatted Sydney time string.</returns>
    public static string FormatSydneyTime(DateTimeOffset utcTime)
    {
        var tz = GetSydneyTimeZone();
        var sydney = TimeZoneInfo.ConvertTime(utcTime, tz);
        return sydney.ToString("yyyy-MM-dd HH:mm:ss");
    }

    /// <summary>
    /// Gets a backup file name stamped with current Sydney time (<c>hnmo-backup-yyyyMMdd-HHmmss.zip</c>).
    /// </summary>
    /// <param name="utcNow">Optional UTC timestamp override for tests.</param>
    /// <returns>The backup file name.</returns>
    public static string CreateBackupFileName(DateTimeOffset? utcNow = null)
    {
        var tz = GetSydneyTimeZone();
        var sydney = TimeZoneInfo.ConvertTime(utcNow ?? DateTimeOffset.UtcNow, tz);
        return $"hnmo-backup-{sydney:yyyyMMdd-HHmmss}.zip";
    }

    private const long MaxBackupContentsBytes = 4 * 1024 * 1024;

    /// <summary>Database credential property names redacted from <c>hnmo-settings.json</c> inside backup archives.</summary>
    private static readonly HashSet<string> RedactedSettingsPropertyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "DatabasePassword",
        "DbPassword",
        "PgPassword",
        "ConnectionString",
        "DatabaseConnectionString",
        "PostgresUrl",
        "PostgresUri",
        "PostgresDsn",
    };

    /// <summary>The start of the name of the folder in <c>save/</c> which holds the copied files of a running backup.</summary>
    public const string BackupFilesCopyPrefix = "backup-files-";

    private static readonly Regex PostgresUriPasswordRegex = new(
        @"(?i)(postgres(?:ql)?://[^/\s:@]+):([^@\s/]+)@",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex PostgresUriEmptyPasswordRegex = new(
        @"(?i)postgres(?:ql)?://[^/\s:@]+:@",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex NpgsqlPasswordKvRegex = new(
        @"(?i)\b(Password|Pwd)\s*=\s*(?:""(?:[^""]|"""")*""|'(?:[^']|'')*'|[^;\s]*)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex NpgsqlEmptyPasswordKvRegex = new(
        @"(?i)\b(?:Password|Pwd)\s*=\s*(?:;|$|\s)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Creates a backup <c>.zip</c> in <c>save/backups</c> containing <c>save/</c> JSON/settings files
    /// (with database credentials redacted from <c>hnmo-settings.json</c>), per-entry SHA-256 checksums
    /// (format 2), and an optional SQL database dump. Always encrypts with AES-256-GCM using an external
    /// backup key resolved or created via <see cref="BackupCrypto.ResolveOrCreateKey"/> (fails closed if
    /// no key can be resolved or persisted).
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="databaseDumpSqlPath">Optional path to a <c>pg_dump</c> SQL file.</param>
    /// <param name="utcNow">Optional UTC timestamp override for tests.</param>
    /// <param name="isManual">True for a manual backup so automatic retention never prunes it.</param>
    /// <param name="filesDirectory">The copy of <see cref="CopyBackupFiles"/> to take the files from; <c>null</c> for the files of now.</param>
    /// <returns>The created backup info.</returns>
    public static BackupInfo CreateBackupZip(string saveDirectory, string? databaseDumpSqlPath = null, DateTimeOffset? utcNow = null, bool isManual = false, string? filesDirectory = null) =>
        CreateBackupZip(saveDirectory, databaseDumpSqlPath, utcNow, encrypt: true, encryptionKey: null, isManual: isManual, filesDirectory: filesDirectory);

    /// <summary>
    /// Copies the files which belong into a backup, so that they are as old as the databases in it, however long the
    /// dumps take. A file which can't be read ends it with the same error as the backup itself.
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="targetDirectory">The folder for the copies.</param>
    public static void CopyBackupFiles(string saveDirectory, string targetDirectory)
    {
        var fullSaveDir = Path.GetFullPath(saveDirectory);
        foreach (var (file, rel) in BackupFilesOf(fullSaveDir, fullSaveDir))
        {
            var target = Path.Combine(targetDirectory, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var source = File.OpenRead(file);
            using var copy = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            source.CopyTo(copy);
        }
    }

    /// <summary>
    /// Creates a backup <c>.zip</c> in <c>save/backups</c> with format 2 SHA-256 checksums, redacted database
    /// credentials, and AES-256-GCM encryption using an external key never stored inside the archive.
    /// </summary>
    /// <remarks>
    /// Passing <paramref name="encrypt"/> as <see langword="false"/> (with <paramref name="encryptionKey"/> set to
    /// <see langword="null"/>) explicitly opts into an unencrypted plaintext archive that may still bundle
    /// <c>save/keys/data-protection</c>. Use that opt-out only for unit tests or explicit unencrypted exports.
    /// </remarks>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="databaseDumpSqlPath">Optional path to a <c>pg_dump</c> SQL file.</param>
    /// <param name="utcNow">Optional UTC timestamp override for tests.</param>
    /// <param name="encrypt">When <see langword="true"/>, resolves or creates the external key via <see cref="BackupCrypto.ResolveOrCreateKey"/>. When <see langword="false"/> and <paramref name="encryptionKey"/> is <see langword="null"/>, explicitly writes an unencrypted archive.</param>
    /// <param name="encryptionKey">Optional explicit 32-byte AES-256 key (never written inside the archive).</param>
    /// <param name="isManual">True for a manual backup so automatic retention never prunes it.</param>
    /// <param name="filesDirectory">The copy of <see cref="CopyBackupFiles"/> to take the files from; <c>null</c> for the files of now.</param>
    /// <returns>The created backup info.</returns>
    public static BackupInfo CreateBackupZip(
        string saveDirectory,
        string? databaseDumpSqlPath,
        DateTimeOffset? utcNow,
        bool encrypt,
        byte[]? encryptionKey = null,
        bool isManual = false,
        string? filesDirectory = null)
    {
        var effectiveKey = encryptionKey is not null
            ? (byte[])encryptionKey.Clone()
            : (encrypt ? BackupCrypto.ResolveOrCreateKey() : null);

        var fullSaveDir = Path.GetFullPath(saveDirectory);
        var filesRoot = filesDirectory is null ? fullSaveDir : Path.GetFullPath(filesDirectory);
        var backupsDir = Path.Combine(fullSaveDir, "backups");
        Directory.CreateDirectory(backupsDir);
        var fileName = CreateBackupFileName(utcNow);
        var zipPath = Path.Combine(backupsDir, fileName);
        var tempZip = zipPath + ".tmp";
        if (File.Exists(tempZip))
        {
            File.Delete(tempZip);
        }

        var hasDatabaseDump = !string.IsNullOrWhiteSpace(databaseDumpSqlPath) && File.Exists(databaseDumpSqlPath);
        IReadOnlyList<string> databases = [];
        var separateSeasonSix = ReadSeparateSeasonSix(() => File.OpenRead(Path.Combine(fullSaveDir, HostSettingsStore.FileName)));
        var checksums = new Dictionary<string, string>(StringComparer.Ordinal);
        var isEncrypted = false;
        byte[]? plaintext = null;
        byte[]? encrypted = null;

        string keyFingerprint = string.Empty;
        try
        {
            if (effectiveKey is not null)
            {
                keyFingerprint = ComputeKeyFingerprint(effectiveKey);
                using var memory = new MemoryStream();
                try
                {
                    WriteBackupArchive(memory, fullSaveDir, filesRoot, databaseDumpSqlPath, hasDatabaseDump, isManual, separateSeasonSix, out databases, checksums);
                    plaintext = memory.ToArray();
                    encrypted = BackupCrypto.Encrypt(plaintext, effectiveKey, BackupCrypto.BackupZipContext);
                    using var fs = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None);
                    fs.Write(encrypted);
                    fs.Flush(flushToDisk: true);
                }
                finally
                {
                    if (memory.TryGetBuffer(out var seg) && seg.Array is not null)
                    {
                        CryptographicOperations.ZeroMemory(seg.Array.AsSpan(seg.Offset, seg.Count));
                    }
                }

                isEncrypted = true;
            }
            else
            {
                using (var fs = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    WriteBackupArchive(fs, fullSaveDir, filesRoot, databaseDumpSqlPath, hasDatabaseDump, isManual, separateSeasonSix, out databases, checksums);
                    fs.Flush(flushToDisk: true);
                }
            }

            File.Move(tempZip, zipPath, overwrite: true);
        }
        finally
        {
            if (plaintext is not null)
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }

            if (encrypted is not null)
            {
                CryptographicOperations.ZeroMemory(encrypted);
            }

            if (effectiveKey is not null)
            {
                CryptographicOperations.ZeroMemory(effectiveKey);
            }

            if (File.Exists(tempZip))
            {
                try
                {
                    File.Delete(tempZip);
                }
                catch (IOException)
                {
                }
            }
        }

        var info = new FileInfo(zipPath);
        var backupInfo = new BackupInfo(
            fileName,
            info.Length,
            FormatSydneyTime(utcNow ?? DateTimeOffset.UtcNow),
            hasDatabaseDump,
            databases,
            IsEncrypted: isEncrypted,
            HasChecksums: true,
            IsLegacyFormat: false,
            SeparateSeasonSix: separateSeasonSix);
        BackupDumpCache[Path.GetFullPath(zipPath)] = new CachedBackupInfo(info.Length, info.LastWriteTimeUtc.Ticks, keyFingerprint, backupInfo);
        return backupInfo;
    }

    /// <summary>
    /// Whether a file inside <c>save/</c> stays in backups with database credentials redacted on write
    /// (and preserved from the live file on restore when the backup value is empty).
    /// </summary>
    /// <param name="relativePath">Path inside <c>save/</c>, with forward or back slashes.</param>
    /// <returns><see langword="true"/> for <c>hnmo-settings.json</c>.</returns>
    public static bool IsRedactedInBackup(string relativePath)
    {
        var rel = relativePath.Replace('\\', '/');
        return PathComparer.Equals(rel, HostSettingsStore.FileName);
    }

    /// <summary>
    /// Whether a file of the <c>save/</c> folder stays out of a backup (and is never written back by a restore): the
    /// backups themselves, the logs, the database files (the backup holds a dump instead), pre-restore crash snapshots
    /// (<c>restore-snapshots/</c>), the single-file bundle extraction cache (<c>bundle-extract/</c>), the updater's downloads and helper (<c>updates/</c>), the per-host client-update cache
    /// and unencrypted signing key (<c>client-update/</c>), the recovery key of the backups on another computer, the launcher's host secret, the changes of login names which
    /// wait (a restored one would be carried out again), process ids, lock files (a restore
    /// over a held one stopped half-way), unfinished files and the copies kept of damaged ones
    /// (<see cref="SharedStateFile.DamagedCopyExtension"/>; the hub state's belongs to its own server only). The admin panel's key ring (<see cref="DataProtectionKeyFolder.RelativePath"/>) is
    /// backed up on purpose: without it a restore onto another folder couldn't read the values it protects. So a backup
    /// holds secrets and has to be kept private.
    /// </summary>
    /// <param name="relativePath">The path inside <c>save/</c>, with forward slashes.</param>
    /// <returns><c>true</c> if the file is left out.</returns>
    public static bool IsLeftOutOfBackup(string relativePath) =>
        IsLeftOutOfBackup(relativePath, saveDirectory: null, signingKeyFilePath: null);

    /// <summary>
    /// Whether a file inside <c>save/</c> stays out of backups and restores, including any custom private signing key
    /// referenced by <c>HNMO_CLIENT_UPDATE_SIGNING_KEY_FILE</c> when that path sits inside <paramref name="saveDirectory"/>.
    /// </summary>
    /// <param name="relativePath">The path inside <c>save/</c>, with forward or back slashes.</param>
    /// <param name="saveDirectory">Optional <c>save/</c> directory to resolve <c>HNMO_CLIENT_UPDATE_SIGNING_KEY_FILE</c> against.</param>
    /// <param name="signingKeyFilePath">Optional explicit override of <c>HNMO_CLIENT_UPDATE_SIGNING_KEY_FILE</c>.</param>
    /// <returns><c>true</c> if the file is left out.</returns>
    public static bool IsLeftOutOfBackup(string relativePath, string? saveDirectory, string? signingKeyFilePath = null)
    {
        var rel = relativePath.Replace('\\', '/');
        if (rel.StartsWith("backups/", StringComparison.OrdinalIgnoreCase)
            || rel.StartsWith("logs/", StringComparison.OrdinalIgnoreCase)
            || rel.StartsWith("database/", StringComparison.OrdinalIgnoreCase)
            || rel.StartsWith("updates/", StringComparison.OrdinalIgnoreCase)
            || rel.StartsWith("client-update/", StringComparison.OrdinalIgnoreCase)
            || rel.StartsWith("restore-snapshots/", StringComparison.OrdinalIgnoreCase)
            || rel.StartsWith(BackupFilesCopyPrefix, StringComparison.OrdinalIgnoreCase)
            || rel.StartsWith("bundle-extract/", StringComparison.OrdinalIgnoreCase)
            || rel.Equals("bundle-extract", StringComparison.OrdinalIgnoreCase)
            || rel.Equals(HostSetupTokenFileName, StringComparison.OrdinalIgnoreCase)
            || rel.Equals(PairedDevicesFileName, StringComparison.OrdinalIgnoreCase)
            || rel.Equals(HostLockFileName, StringComparison.OrdinalIgnoreCase)
            || rel.StartsWith(RemoteBackup.KeyFileName, StringComparison.OrdinalIgnoreCase)
            || rel.Equals(LoginRenameRequests.FileName, StringComparison.OrdinalIgnoreCase)
            || rel.Equals(SeasonDatabaseLoginStore.RelativePath, StringComparison.OrdinalIgnoreCase)
            || rel.Equals(SeasonDatabaseLoginStore.PreparedStampRelativePath, StringComparison.OrdinalIgnoreCase)
            || rel.Equals(SeasonDatabaseLoginStore.FallbackNoticeRelativePath, StringComparison.OrdinalIgnoreCase)
            || rel.EndsWith(".pid", StringComparison.OrdinalIgnoreCase)
            || rel.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)
            || rel.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
            || rel.EndsWith(SharedStateFile.DamagedCopyExtension, StringComparison.OrdinalIgnoreCase)
            || rel.EndsWith(FolderLicenceFiles.CopyExtension, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var keySetting = signingKeyFilePath ?? Environment.GetEnvironmentVariable(ClientUpdateSigningKeyFileVariableName);
        if (string.IsNullOrWhiteSpace(keySetting) || string.IsNullOrWhiteSpace(saveDirectory))
        {
            return false;
        }

        try
        {
            var fullSaveDir = Path.GetFullPath(saveDirectory);
            var trimmed = keySetting.Trim();
            var keyFull = Path.IsPathRooted(trimmed)
                ? Path.GetFullPath(trimmed)
                : Path.GetFullPath(Path.Combine(fullSaveDir, trimmed));
            var savePrefix = fullSaveDir.EndsWith(Path.DirectorySeparatorChar)
                ? fullSaveDir
                : fullSaveDir + Path.DirectorySeparatorChar;
            if (keyFull.StartsWith(savePrefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                var keyRel = Path.GetRelativePath(fullSaveDir, keyFull).Replace('\\', '/');
                return PathComparer.Equals(rel, keyRel);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
        }

        return false;
    }

    /// <summary>
    /// Inspects whether a backup archive contains a <c>database.sql</c> dump entry.
    /// Results are cached by file path, byte length, and last-write timestamp.
    /// </summary>
    /// <param name="zipPath">Full path to the backup archive.</param>
    /// <returns><c>true</c> if a <c>database.sql</c> entry exists; otherwise <c>false</c>.</returns>
    public static bool BackupHasDatabaseDump(string zipPath)
    {
        if (string.IsNullOrWhiteSpace(zipPath))
        {
            return false;
        }

        try
        {
            var info = new FileInfo(Path.GetFullPath(zipPath));
            if (!info.Exists)
            {
                return false;
            }

            return InspectBackupFileInfo(info, encryptionKey: null).HasDatabaseDump;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or CryptographicException)
        {
            return false;
        }
    }

    /// <summary>
    /// Lists backup archives in <c>save/backups</c>, newest first.
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <returns>The list of backups.</returns>
    public static IReadOnlyList<BackupInfo> ListBackups(string saveDirectory) =>
        ListBackups(saveDirectory, encryptionKey: null);

    /// <summary>
    /// Lists backup archives in <c>save/backups</c>, newest first, inspecting encrypted archives when a key is available.
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="encryptionKey">Optional explicit 32-byte key for inspecting encrypted archives.</param>
    /// <returns>The list of backups.</returns>
    public static IReadOnlyList<BackupInfo> ListBackups(string saveDirectory, byte[]? encryptionKey)
    {
        var fullSaveDir = Path.GetFullPath(saveDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var backupsDir = Path.Combine(fullSaveDir, "backups");
        if (!Directory.Exists(backupsDir))
        {
            return Array.Empty<BackupInfo>();
        }

        EnsureNoReparsePointAlongPath(fullSaveDir, backupsDir);
        return EnumerateBackupsNewestFirst(backupsDir)
            .Select(f => InspectBackupFileInfo(f, encryptionKey))
            .ToArray();
    }

    private static IEnumerable<FileInfo> EnumerateBackupsNewestFirst(string backupsDir) =>
        Directory.GetFiles(backupsDir, "*.zip", SearchOption.TopDirectoryOnly)
            .Select(path => new FileInfo(path))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .ThenByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>The name of the small entry in a backup that lists its realm databases (i273).</summary>
    public const string BackupContentsEntryName = "backup-contents.json";

    /// <summary>
    /// The realm databases in a database dump the backup takes: the names of its <c>-- HNMO_DB_BEGIN</c> sections, or
    /// <c>hnmo</c> alone for a dump of one database (the format before Season 9 and Arena had their own).
    /// </summary>
    /// <param name="dumpPath">The dump file.</param>
    /// <returns>The databases, in the dump's order.</returns>
    public static IReadOnlyList<string> ReadDumpDatabases(string dumpPath)
    {
        const string Begin = "-- HNMO_DB_BEGIN ";
        var names = new List<string>();
        using (var reader = new StreamReader(dumpPath))
        {
            while (reader.ReadLine() is { } line)
            {
                if (line.StartsWith(Begin, StringComparison.Ordinal))
                {
                    var name = line[Begin.Length..].Trim();
                    if (name.Length > 0 && !names.Contains(name, StringComparer.Ordinal))
                    {
                        names.Add(name);
                    }
                }
            }
        }

        return names.Count > 0 ? names : ["hnmo"];
    }

    /// <summary>
    /// The realm databases a backup holds, from its <see cref="BackupContentsEntryName"/>: empty without a database dump,
    /// null when the backup is older than that entry or cannot be read.
    /// </summary>
    /// <param name="zipPath">The backup archive.</param>
    /// <returns>The databases, or null when not recorded.</returns>
    public static IReadOnlyList<string>? ReadBackupDatabases(string zipPath)
    {
        try
        {
            return ReadBackupContents(zipPath)?.Databases;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or JsonException or UnauthorizedAccessException or CryptographicException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads the <see cref="BackupContentsEntryName"/> of a backup file, plain or encrypted. This is the one way to look into
    /// a backup file for it. An unreadable backup (damaged, or encrypted with a key which isn't here) throws instead of
    /// returning null, so that a caller which decides about keeping or deleting it can tell the difference.
    /// </summary>
    /// <param name="zipPath">The backup archive.</param>
    /// <param name="encryptionKey">Optional explicit 32-byte key; by default the key of this computer.</param>
    /// <returns>The contents, or null when the backup is older than that entry.</returns>
    internal static BackupContents? ReadBackupContents(string zipPath, byte[]? encryptionKey = null)
    {
        using var zip = OpenBackupArchive(zipPath, out _, encryptionKey);
        return ReadBackupContents(zip);
    }

    /// <summary>
    /// The mode a backup was made in (see <see cref="BackupInfo"/>), from its <see cref="BackupContentsEntryName"/>, or from
    /// the settings file inside for a backup of an older HNMO.
    /// </summary>
    /// <param name="zipPath">The backup archive.</param>
    /// <returns>Whether Season 6.3 had its own database, or null when the backup doesn't say it.</returns>
    public static bool? ReadBackupSeparateSeasonSix(string zipPath)
        => InspectBackupFileInfo(new FileInfo(zipPath), encryptionKey: null).SeparateSeasonSix;

    private static bool? ReadSeparateSeasonSix(ZipArchive zip, BackupContents? contents)
        => contents?.SeparateSeasonSix
            ?? (zip.GetEntry($"save/{HostSettingsStore.FileName}") is { Length: <= 1024 * 1024 } settings ? ReadSeparateSeasonSix(settings.Open) : null);

    // Reads only this one setting: loading the settings file properly could migrate and rewrite it.
    private static bool? ReadSeparateSeasonSix(Func<Stream> openSettings)
    {
        try
        {
            using var stream = openSettings();
            using var document = JsonDocument.Parse(stream);
            return document.RootElement.ValueKind == JsonValueKind.Object
                ? document.RootElement.TryGetProperty(nameof(HostSettings.StandaloneSharedHostMode), out var value) && value.ValueKind == JsonValueKind.True
                : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Tells where a backup comes from: this HNMO folder, or another one (its install id differs from this folder's, or
    /// this folder has none yet). Only a backup from another folder needs the host's <see cref="InstallIdChoice"/>.
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="backupFileName">The backup archive file name inside <c>save/backups</c>.</param>
    /// <returns>The backup's origin.</returns>
    public static BackupOrigin InspectBackupOrigin(string saveDirectory, string backupFileName) =>
        InspectBackupOrigin(saveDirectory, backupFileName, encryptionKey: null);

    /// <summary>
    /// Tells where a backup comes from using an optional explicit encryption key for encrypted archives.
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="backupFileName">The backup archive file name inside <c>save/backups</c>.</param>
    /// <param name="encryptionKey">Optional explicit 32-byte key.</param>
    /// <returns>The backup's origin.</returns>
    public static BackupOrigin InspectBackupOrigin(string saveDirectory, string backupFileName, byte[]? encryptionKey)
    {
        var zipPath = BackupPath(saveDirectory, backupFileName);
        using var zip = OpenBackupArchive(zipPath, out _, encryptionKey);
        return OriginOf(saveDirectory, zip);
    }

    /// <summary>
    /// Decrypts an <c>.enc</c> encrypted backup file with <paramref name="recoveryKey"/>, verifies its archive integrity,
    /// and saves a copy protected with this computer's local backup key into <c>save/backups</c> for restore.
    /// Leaves all live <c>save/</c> files and databases untouched.
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="encryptedFilePath">Path to the uploaded <c>.enc</c> file.</param>
    /// <param name="recoveryKey">The recovery key shown on the original computer.</param>
    /// <param name="utcNow">Optional timestamp override for deterministic filenames in tests.</param>
    /// <returns>The imported archive metadata and origin info.</returns>
    public static EncryptedBackupImportResult ImportEncryptedBackup(
        string saveDirectory,
        string encryptedFilePath,
        string recoveryKey,
        DateTimeOffset? utcNow = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(saveDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedFilePath);
        if (RemoteBackup.ParseKey(recoveryKey) is null)
        {
            throw new ArgumentException("Invalid recovery key format.", nameof(recoveryKey));
        }

        var fullSaveDir = Path.GetFullPath(saveDirectory);
        var backupsDir = Path.Combine(fullSaveDir, "backups");
        Directory.CreateDirectory(backupsDir);
        EnsureNoReparsePointAlongPath(fullSaveDir, backupsDir);

        var tempDecrypted = Path.Combine(backupsDir, $".hnmo-enc-import-{Guid.NewGuid():N}.zip.tmp");
        try
        {
            RemoteBackup.DecryptFile(encryptedFilePath, tempDecrypted, recoveryKey);

            BackupOrigin origin;
            var isLegacyUnverified = false;
            using (var zip = ZipFile.OpenRead(tempDecrypted))
            {
                try
                {
                    VerifyBackupChecksums(zip, allowLegacyUnverified: false);
                }
                catch (LegacyBackupUnverifiedException)
                {
                    if (!zip.Entries.Any(e => e.FullName.StartsWith("save/", StringComparison.OrdinalIgnoreCase) || string.Equals(e.FullName, "database.sql", StringComparison.OrdinalIgnoreCase)))
                    {
                        throw new InvalidDataException("This archive is not a valid HNMO backup.");
                    }

                    isLegacyUnverified = true;
                }

                origin = OriginOf(fullSaveDir, zip);
            }

            var fileName = CreateBackupFileName(utcNow);
            var targetPath = Path.Combine(backupsDir, fileName);
            if (File.Exists(targetPath))
            {
                var stem = Path.GetFileNameWithoutExtension(fileName);
                fileName = $"{stem}-{Guid.NewGuid().ToString("N")[..6]}.zip";
                targetPath = Path.Combine(backupsDir, fileName);
            }

            var tempOut = targetPath + ".tmp";
            var computerKey = BackupCrypto.ResolveOrCreateKey();
            byte[]? plaintext = null;
            byte[]? encrypted = null;
            try
            {
                plaintext = File.ReadAllBytes(tempDecrypted);
                encrypted = BackupCrypto.Encrypt(plaintext, computerKey, BackupCrypto.BackupZipContext);
                using (var fs = new FileStream(tempOut, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    fs.Write(encrypted);
                    fs.Flush(flushToDisk: true);
                }

                File.Move(tempOut, targetPath, overwrite: false);
            }
            catch
            {
                try
                {
                    if (File.Exists(tempOut))
                    {
                        File.Delete(tempOut);
                    }
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }

                throw;
            }
            finally
            {
                if (plaintext is not null)
                {
                    CryptographicOperations.ZeroMemory(plaintext);
                }

                if (encrypted is not null)
                {
                    CryptographicOperations.ZeroMemory(encrypted);
                }

                CryptographicOperations.ZeroMemory(computerKey);
            }

            var info = InspectBackupFileInfo(new FileInfo(targetPath), encryptionKey: null);
            return new EncryptedBackupImportResult(info, origin, isLegacyUnverified);
        }
        finally
        {
            try
            {
                if (File.Exists(tempDecrypted))
                {
                    File.Delete(tempDecrypted);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// Restores <c>save/</c> files from a backup archive and returns the path to an extracted
    /// <c>database.sql</c> file if one was included. The admin panel's key ring (<c>save/keys/data-protection</c>) comes
    /// back with the other files, before the server is started again. A backup from another HNMO folder
    /// (<see cref="InspectBackupOrigin(string, string)"/>) needs the host's choice of install id; every restore writes a line to
    /// <see cref="RestoreLogRelativePath"/>. Verifies SHA-256 checksums before mutating any file on disk.
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="backupFileName">The backup archive file name inside <c>save/backups</c>.</param>
    /// <param name="installId">The host's choice for a backup from another folder; ignored for one of this folder.</param>
    /// <returns>Path to extracted <c>database.sql</c>, or <c>null</c> if none.</returns>
    /// <exception cref="InstallIdChoiceRequiredException">The backup comes from another folder and no choice was given.</exception>
    public static string? RestoreBackupZip(string saveDirectory, string backupFileName, InstallIdChoice installId = InstallIdChoice.NotGiven) =>
        RestoreBackupZip(saveDirectory, backupFileName, installId, encryptionKey: null);

    /// <summary>
    /// Restores <c>save/</c> files from a backup archive using an optional explicit encryption key for encrypted archives.
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="backupFileName">The backup archive file name inside <c>save/backups</c>.</param>
    /// <param name="installId">The host's choice for a backup from another folder; ignored for one of this folder.</param>
    /// <param name="encryptionKey">Optional explicit 32-byte key.</param>
    /// <returns>Path to extracted <c>database.sql</c>, or <c>null</c> if none.</returns>
    public static string? RestoreBackupZip(string saveDirectory, string backupFileName, InstallIdChoice installId, byte[]? encryptionKey) =>
        RestoreBackupZip(saveDirectory, backupFileName, installId, encryptionKey, allowLegacyUnverified: false);

    /// <summary>
    /// Restores <c>save/</c> files from a backup archive using an optional explicit encryption key and optional legacy unverified opt-in.
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="backupFileName">The backup archive file name inside <c>save/backups</c>.</param>
    /// <param name="installId">The host's choice for a backup from another folder; ignored for one of this folder.</param>
    /// <param name="encryptionKey">Optional explicit 32-byte key.</param>
    /// <param name="allowLegacyUnverified">When <see langword="true"/>, permits pre-manifest or format 1 archives lacking SHA-256 checksums.</param>
    /// <returns>Path to extracted <c>database.sql</c>, or <c>null</c> if none.</returns>
    public static string? RestoreBackupZip(string saveDirectory, string backupFileName, InstallIdChoice installId, byte[]? encryptionKey, bool allowLegacyUnverified)
    {
        var fullSaveDir = Path.GetFullPath(saveDirectory);
        var zipPath = BackupPath(fullSaveDir, backupFileName);
        using var zip = OpenBackupArchive(zipPath, out _, encryptionKey);
        VerifyBackupChecksums(zip, allowLegacyUnverified);
        var dbEntry = RestoreBackupFilesCore(fullSaveDir, backupFileName, installId, zip);
        if (dbEntry is null)
        {
            return null;
        }

        var restoredSqlPath = Path.Combine(fullSaveDir, "restore-database.sql");
        EnsureNoReparsePointAlongPath(fullSaveDir, restoredSqlPath);
        dbEntry.ExtractToFile(restoredSqlPath, overwrite: true);
        return restoredSqlPath;
    }

    /// <summary>
    /// Restores <c>save/</c> files from a backup archive and passes a multi-pass stream opener for <c>database.sql</c>
    /// directly from the archive without writing any plaintext SQL file to disk or buffering the dump in memory.
    /// When <paramref name="externalSnapshotRunDirectory"/> is omitted, live <c>save/</c> files are automatically snapshotted
    /// and rolled back cleanly on failure.
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="backupFileName">The backup archive file name inside <c>save/backups</c>.</param>
    /// <param name="installId">The host's choice for a backup from another folder; ignored for one of this folder.</param>
    /// <param name="onOpenDatabaseSql">Optional async handler given a factory to open sequential read streams for <c>database.sql</c>.</param>
    /// <param name="externalSnapshotRunDirectory">Optional caller-owned snapshot directory covering both live saves and live databases.</param>
    /// <returns><c>true</c> if <c>database.sql</c> was present and processed.</returns>
    public static Task<bool> RestoreBackupFilesAndStreamSqlAsync(
        string saveDirectory,
        string backupFileName,
        InstallIdChoice installId = InstallIdChoice.NotGiven,
        Func<Func<Stream>, Task>? onOpenDatabaseSql = null,
        string? externalSnapshotRunDirectory = null) =>
        RestoreBackupFilesAndStreamSqlAsync(
            saveDirectory,
            backupFileName,
            installId,
            onOpenDatabaseSql,
            externalSnapshotRunDirectory,
            encryptionKey: null,
            allowLegacyUnverified: false);

    /// <summary>
    /// Restores <c>save/</c> files from a backup archive and streams <c>database.sql</c> using an optional explicit encryption key
    /// and optional legacy unverified opt-in.
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="backupFileName">The backup archive file name inside <c>save/backups</c>.</param>
    /// <param name="installId">The host's choice for a backup from another folder; ignored for one of this folder.</param>
    /// <param name="onOpenDatabaseSql">Optional async handler given a factory to open sequential read streams for <c>database.sql</c>.</param>
    /// <param name="externalSnapshotRunDirectory">Optional caller-owned snapshot directory covering both live saves and live databases.</param>
    /// <param name="encryptionKey">Optional explicit 32-byte key for encrypted archives.</param>
    /// <param name="allowLegacyUnverified">When <see langword="true"/>, permits pre-manifest or format 1 archives lacking SHA-256 checksums.</param>
    /// <returns><c>true</c> if <c>database.sql</c> was present and processed.</returns>
    public static async Task<bool> RestoreBackupFilesAndStreamSqlAsync(
        string saveDirectory,
        string backupFileName,
        InstallIdChoice installId,
        Func<Func<Stream>, Task>? onOpenDatabaseSql,
        string? externalSnapshotRunDirectory,
        byte[]? encryptionKey,
        bool allowLegacyUnverified = false,
        bool preserveLiveDatabaseSettings = false)
    {
        var fullSaveDir = Path.GetFullPath(saveDirectory);
        var zipPath = BackupPath(fullSaveDir, backupFileName);
        using var restoreLease = EnterRestore();
        using var zip = OpenBackupArchive(zipPath, out _, encryptionKey);
        VerifyBackupChecksums(zip, allowLegacyUnverified);
        var origin = OriginOf(fullSaveDir, zip);
        if (origin.FromOtherFolder && installId == InstallIdChoice.NotGiven)
        {
            throw new InstallIdChoiceRequiredException();
        }

        string? ownRunDir = null;
        if (externalSnapshotRunDirectory is null)
        {
            ownRunDir = CreateRestoreSnapshotRunDirectory(fullSaveDir, out _);
            SnapshotLiveSaveFiles(fullSaveDir, ownRunDir);
        }

        var failed = true;
        var rolledBackCleanly = false;
        try
        {
            var dbEntry = RestoreBackupFilesCore(fullSaveDir, backupFileName, installId, zip, preserveLiveDatabaseSettings);
            if (dbEntry is null || onOpenDatabaseSql is null)
            {
                failed = false;
                return false;
            }

            await onOpenDatabaseSql(dbEntry.Open).ConfigureAwait(false);
            failed = false;
            return true;
        }
        catch
        {
            if (ownRunDir is not null)
            {
                try
                {
                    RollbackLiveSaveFilesFromSnapshot(fullSaveDir, ownRunDir);
                    rolledBackCleanly = true;
                }
                catch
                {
                }
            }

            throw;
        }
        finally
        {
            if (ownRunDir is not null && (!failed || rolledBackCleanly))
            {
                try
                {
                    Directory.Delete(ownRunDir, recursive: true);
                }
                catch
                {
                }
            }
        }
    }

    /// <summary>Returns whether a backup archive contains a <c>database.sql</c> entry.</summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="backupFileName">The backup archive file name.</param>
    /// <returns><c>true</c> if <c>database.sql</c> is present.</returns>
    public static bool BackupArchiveContainsDatabaseSql(string saveDirectory, string backupFileName)
    {
        var fullSaveDir = Path.GetFullPath(saveDirectory);
        var zipPath = BackupPath(fullSaveDir, backupFileName);
        using var zip = OpenBackupArchive(zipPath, out _, encryptionKey: null);
        return zip.Entries.Any(e => e.FullName.Equals("database.sql", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Validates backup archive checksums before stopping live services or modifying files.
    /// Genuine pre-manifest and format-1 archives without <c>EntrySha256</c> throw
    /// <see cref="LegacyBackupUnverifiedException"/> unless <paramref name="allowLegacyUnverified"/> is <see langword="true"/>;
    /// forged downgraded archives carrying partial checksums always throw <see cref="InvalidDataException"/>.
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="backupFileName">The backup archive file name inside <c>save/backups</c>.</param>
    /// <param name="allowLegacyUnverified">When <see langword="true"/>, permits genuine pre-manifest or format-1 backups without checksums.</param>
    /// <param name="encryptionKey">Optional explicit 32-byte key for encrypted archives.</param>
    public static void VerifyBackupArchiveChecksums(
        string saveDirectory,
        string backupFileName,
        bool allowLegacyUnverified = false,
        byte[]? encryptionKey = null)
    {
        var fullSaveDir = Path.GetFullPath(saveDirectory);
        var zipPath = BackupPath(fullSaveDir, backupFileName);
        using var zip = OpenBackupArchive(zipPath, out _, encryptionKey);
        VerifyBackupChecksums(zip, allowLegacyUnverified);
    }

    /// <summary>Runs a read-only pass over <c>database.sql</c> inside a backup archive before any files or DBs are mutated.</summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="backupFileName">The backup archive file name.</param>
    /// <param name="inspectAsync">Async inspector accepting a freshly opened read stream for <c>database.sql</c>.</param>
    /// <returns><c>true</c> if <c>database.sql</c> was present and inspected.</returns>
    public static Task<bool> InspectBackupDatabaseSqlAsync(string saveDirectory, string backupFileName, Func<Func<Stream>, Task> inspectAsync) =>
        InspectBackupDatabaseSqlAsync(saveDirectory, backupFileName, inspectAsync, encryptionKey: null, allowLegacyUnverified: false);

    /// <summary>Runs a read-only pass over <c>database.sql</c> inside a backup archive using an optional explicit encryption key and legacy opt-in.</summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="backupFileName">The backup archive file name.</param>
    /// <param name="inspectAsync">Async inspector accepting a freshly opened read stream for <c>database.sql</c>.</param>
    /// <param name="encryptionKey">Optional explicit 32-byte key for encrypted archives.</param>
    /// <param name="allowLegacyUnverified">When <see langword="true"/>, permits pre-manifest or format 1 archives lacking SHA-256 checksums.</param>
    /// <returns><c>true</c> if <c>database.sql</c> was present and inspected.</returns>
    public static async Task<bool> InspectBackupDatabaseSqlAsync(
        string saveDirectory,
        string backupFileName,
        Func<Func<Stream>, Task> inspectAsync,
        byte[]? encryptionKey,
        bool allowLegacyUnverified = false)
    {
        var fullSaveDir = Path.GetFullPath(saveDirectory);
        var zipPath = BackupPath(fullSaveDir, backupFileName);
        using var zip = OpenBackupArchive(zipPath, out _, encryptionKey);
        VerifyBackupChecksums(zip, allowLegacyUnverified);
        var dbEntry = zip.Entries.FirstOrDefault(e => e.FullName.Equals("database.sql", StringComparison.OrdinalIgnoreCase));
        if (dbEntry is null)
        {
            return false;
        }

        await inspectAsync(dbEntry.Open).ConfigureAwait(false);
        return true;
    }

    /// <summary>Creates a restricted run folder inside <c>save/restore-snapshots/</c>.</summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="runId">Receives the sanitized snapshot ID.</param>
    /// <param name="restrictDirectory">Optional permission-restriction callback.</param>
    /// <returns>Full path to the snapshot run directory.</returns>
    public static string CreateRestoreSnapshotRunDirectory(string saveDirectory, out string runId, Action<string>? restrictDirectory = null)
    {
        var fullSaveDir = Path.GetFullPath(saveDirectory);
        var snapshotsRoot = Path.Combine(fullSaveDir, RestoreSnapshotDirectoryName);
        Directory.CreateDirectory(snapshotsRoot);
        restrictDirectory?.Invoke(snapshotsRoot);

        runId = $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}"[..27];
        var runDir = Path.Combine(snapshotsRoot, runId);
        Directory.CreateDirectory(runDir);
        restrictDirectory?.Invoke(runDir);
        return runDir;
    }

    /// <summary>Copies all currently backed-up live files inside <paramref name="saveDirectory"/> into <c>{runDirectory}/save/</c>.</summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="runDirectory">The run folder created by <see cref="CreateRestoreSnapshotRunDirectory"/>.</param>
    /// <param name="restrictDirectory">Optional permission-restriction callback for created directories.</param>
    /// <param name="restrictFile">Optional permission-restriction callback for copied files.</param>
    /// <returns>Count of snapshotted live files.</returns>
    public static int SnapshotLiveSaveFiles(
        string saveDirectory,
        string runDirectory,
        Action<string>? restrictDirectory = null,
        Action<string>? restrictFile = null)
    {
        var fullSaveDir = Path.GetFullPath(saveDirectory);
        var snapSaveDir = Path.Combine(runDirectory, "save");
        Directory.CreateDirectory(snapSaveDir);
        restrictDirectory?.Invoke(snapSaveDir);

        var count = 0;
        if (!Directory.Exists(fullSaveDir))
        {
            return 0;
        }

        foreach (var file in Directory.EnumerateFiles(fullSaveDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(fullSaveDir, file).Replace('\\', '/');
            if (IsLeftOutOfBackup(rel, fullSaveDir))
            {
                continue;
            }

            var dest = Path.Combine(snapSaveDir, rel);
            var destDir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
            {
                Directory.CreateDirectory(destDir);
                restrictDirectory?.Invoke(destDir);
            }

            File.Copy(file, dest, overwrite: true);
            restrictFile?.Invoke(dest);
            count++;
        }

        return count;
    }

    /// <summary>
    /// Restores live <c>save/</c> files atomically from <c>{runDirectory}/save/</c>, removing any files introduced after
    /// the snapshot was taken while preserving excluded folders (<c>backups/</c>, <c>logs/</c>, <c>database/</c>, etc.).
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="runDirectory">The snapshot run folder.</param>
    public static void RollbackLiveSaveFilesFromSnapshot(string saveDirectory, string runDirectory)
    {
        var fullSaveDir = Path.GetFullPath(saveDirectory);
        var snapSaveDir = Path.Combine(runDirectory, "save");
        if (!Directory.Exists(snapSaveDir))
        {
            return;
        }

        if (Directory.Exists(fullSaveDir))
        {
            foreach (var currentFile in Directory.EnumerateFiles(fullSaveDir, "*", SearchOption.AllDirectories).ToList())
            {
                var rel = Path.GetRelativePath(fullSaveDir, currentFile).Replace('\\', '/');
                if (IsLeftOutOfBackup(rel, fullSaveDir))
                {
                    continue;
                }

                File.Delete(currentFile);
            }

            foreach (var dir in Directory.EnumerateDirectories(fullSaveDir, "*", SearchOption.AllDirectories)
                         .OrderByDescending(static d => d.Length))
            {
                var relDir = Path.GetRelativePath(fullSaveDir, dir).Replace('\\', '/') + "/";
                if (IsLeftOutOfBackup(relDir, fullSaveDir))
                {
                    continue;
                }

                if (!Directory.EnumerateFileSystemEntries(dir).Any())
                {
                    Directory.Delete(dir, recursive: false);
                }
            }
        }

        foreach (var snapFile in Directory.EnumerateFiles(snapSaveDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(snapSaveDir, snapFile).Replace('\\', '/');
            if (IsLeftOutOfBackup(rel, fullSaveDir))
            {
                continue;
            }

            var dest = Path.Combine(fullSaveDir, rel);
            var destDir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(destDir))
            {
                Directory.CreateDirectory(destDir);
            }

            WriteWhole(dest, File.ReadAllBytes(snapFile));
        }
    }

    /// <summary>Writes <c>snapshot-manifest.json</c> atomically inside <paramref name="runDirectory"/>.</summary>
    /// <param name="runDirectory">The snapshot run directory.</param>
    /// <param name="manifest">Manifest metadata.</param>
    /// <param name="restrictFile">Optional permission-restriction callback.</param>
    public static void WriteRestoreSnapshotManifest(string runDirectory, RestoreSnapshotManifest manifest, Action<string>? restrictFile = null)
    {
        var manifestPath = Path.Combine(runDirectory, RestoreSnapshotManifestFileName);
        var bytes = System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(manifest));

        // The permissions are set before the rename: when anything fails here, the previous state stays recorded.
        WriteWhole(manifestPath, bytes, restrictFile);
    }

    /// <summary>Reads <c>snapshot-manifest.json</c> from a snapshot directory if valid.</summary>
    /// <param name="runDirectory">The snapshot run directory.</param>
    /// <returns>The parsed manifest or <c>null</c>.</returns>
    public static RestoreSnapshotManifest? TryReadRestoreSnapshotManifest(string runDirectory)
    {
        var manifestPath = Path.Combine(runDirectory, RestoreSnapshotManifestFileName);
        if (!File.Exists(manifestPath))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<RestoreSnapshotManifest>(File.ReadAllText(manifestPath), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Resolves a validated snapshot folder inside <c>save/restore-snapshots</c>, returning <c>null</c> on invalid ID or traversal attempt.</summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="snapshotId">Requested snapshot identifier.</param>
    /// <returns>Full path to the existing snapshot folder, or <c>null</c>.</returns>
    public static string? ResolveRestoreSnapshotDirectory(string saveDirectory, string? snapshotId)
    {
        if (string.IsNullOrWhiteSpace(snapshotId))
        {
            return null;
        }

        var trimmed = snapshotId.Trim();
        if (trimmed.Length is < 1 or > 80 || trimmed.Any(static c => !(char.IsLetterOrDigit(c) || c == '-' || c == '_')))
        {
            return null;
        }

        var root = Path.GetFullPath(Path.Combine(saveDirectory, RestoreSnapshotDirectoryName));
        var candidate = Path.GetFullPath(Path.Combine(root, trimmed));
        var rootPrefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(rootPrefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            return null;
        }

        return Directory.Exists(candidate) ? candidate : null;
    }

    /// <summary>
    /// Prunes stale temp streams (<c>stream-*.sql.gz</c>), completed snapshots, and empty unreferenced snapshot folders,
    /// then lists remaining incomplete crash-recovery snapshots newest first.
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="activeRunId">Currently running restore ID to leave untouched.</param>
    /// <param name="pruneTempStreams">True only when no restore is in flight.</param>
    /// <returns>Remaining incomplete snapshots sorted newest first.</returns>
    public static IReadOnlyList<RestoreSnapshotInfo> PruneAndListPendingRestoreSnapshots(
        string saveDirectory,
        string? activeRunId = null,
        bool pruneTempStreams = true)
    {
        var fullSaveDir = Path.GetFullPath(saveDirectory);
        var root = Path.Combine(fullSaveDir, RestoreSnapshotDirectoryName);
        if (!Directory.Exists(root))
        {
            return [];
        }

        if (pruneTempStreams)
        {
            foreach (var tempFile in Directory.EnumerateFiles(root, "stream-*.sql.gz", SearchOption.TopDirectoryOnly).ToList())
            {
                try
                {
                    File.Delete(tempFile);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        var pending = new List<RestoreSnapshotInfo>();
        foreach (var dir in Directory.EnumerateDirectories(root, "*", SearchOption.TopDirectoryOnly).ToList())
        {
            var id = Path.GetFileName(dir);
            if (!string.IsNullOrEmpty(activeRunId) && string.Equals(id, activeRunId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var manifest = TryReadRestoreSnapshotManifest(dir);
            if (manifest is not null && string.Equals(manifest.State, "completed", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Directory.Delete(dir, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }

                continue;
            }

            var saveSubdir = Path.Combine(dir, "save");
            var hasSaveDir = Directory.Exists(saveSubdir) && Directory.EnumerateFiles(saveSubdir, "*", SearchOption.AllDirectories).Any();
            var dbFiles = FindSnapshotDatabaseFiles(dir);
            var hasAnyFile = hasSaveDir || dbFiles.Count > 0 || Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Any();
            if (manifest is null && !hasAnyFile)
            {
                if (pruneTempStreams)
                {
                    try
                    {
                        Directory.Delete(dir, recursive: true);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                    }
                }

                continue;
            }

            var createdUtc = manifest?.CreatedUtc ?? Directory.GetCreationTimeUtc(dir);
            var dbs = manifest?.Databases is { Count: > 0 } ? manifest.Databases : dbFiles;
            var canRollback = IsRollbackEligibleManifest(manifest);
            pending.Add(new RestoreSnapshotInfo(
                id,
                FormatSydneyTime(createdUtc),
                createdUtc,
                manifest?.BackupFileName,
                manifest?.HasSaveFiles ?? hasSaveDir,
                dbs,
                manifest?.PreExistingDatabases ?? dbs,
                manifest?.TargetDatabases ?? dbs,
                canRollback,
                manifest?.State));
        }

        return pending.OrderByDescending(static p => p.CreatedUtc).ToList();
    }

    /// <summary>Returns whether a snapshot manifest represents an interrupted restore eligible for rollback.</summary>
    /// <param name="manifest">Parsed snapshot manifest, or <c>null</c> when missing or corrupt.</param>
    /// <returns><c>true</c> only when <paramref name="manifest"/> exists with <c>State == "in-progress"</c>.</returns>
    public static bool IsRollbackEligibleManifest(RestoreSnapshotManifest? manifest) =>
        manifest is not null && string.Equals(manifest.State, "in-progress", StringComparison.OrdinalIgnoreCase);

    /// <summary>Safely removes a leftover snapshot directory.</summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="snapshotId">Snapshot ID.</param>
    /// <returns><c>true</c> if removed.</returns>
    public static bool DiscardRestoreSnapshot(string saveDirectory, string snapshotId)
    {
        var dir = ResolveRestoreSnapshotDirectory(saveDirectory, snapshotId);
        if (dir is null)
        {
            return false;
        }

        Directory.Delete(dir, recursive: true);
        return true;
    }

    private static IReadOnlyList<string> FindSnapshotDatabaseFiles(string runDirectory)
    {
        var result = new List<string>();
        foreach (var sub in new[] { Path.Combine(runDirectory, "db"), runDirectory })
        {
            if (!Directory.Exists(sub))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(sub, "*.sql.gz", SearchOption.TopDirectoryOnly))
            {
                var name = Path.GetFileName(file);
                if (name.StartsWith("stream-", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var dbName = name[..^".sql.gz".Length];
                if (!result.Contains(dbName, StringComparer.Ordinal))
                {
                    result.Add(dbName);
                }
            }
        }

        return result;
    }

    private static ZipArchiveEntry? RestoreBackupFilesCore(
        string fullSaveDir,
        string backupFileName,
        InstallIdChoice installId,
        ZipArchive zip,
        bool preserveLiveDatabaseSettings = false)
    {
        var origin = OriginOf(fullSaveDir, zip);
        if (origin.FromOtherFolder && installId == InstallIdChoice.NotGiven)
        {
            throw new InstallIdChoiceRequiredException();
        }

        var takeIdentity = !origin.FromOtherFolder || installId == InstallIdChoice.TakeBackup;
        ZipArchiveEntry? databaseEntry = null;
        var identity = IdentityEntries(fullSaveDir, zip);
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name))
            {
                continue;
            }

            if (entry.FullName.Equals("database.sql", StringComparison.OrdinalIgnoreCase))
            {
                databaseEntry = entry;
                continue;
            }

            if (SaveRelativePath(fullSaveDir, entry) is not { } rel)
            {
                continue;
            }

            if (IsLeftOutOfBackup(rel, fullSaveDir))
            {
                // Older backups held the updater's folder; restoring it would overwrite the running update helper.
                continue;
            }

            if (PathComparer.Equals(rel, HostAgreementLog.FileName))
            {
                // The evidence of the host agreement: a restore adds to it and never replaces it. Another folder's
                // evidence comes only together with that folder's identity.
                if (takeIdentity)
                {
                    AddHostAgreements(fullSaveDir, entry);
                }

                continue;
            }

            if (IdentityFileNames.Contains(rel, PathComparer))
            {
                // Written last, below, together (or not at all when the host keeps this folder's identity).
                continue;
            }

            var dest = Path.Combine(fullSaveDir, rel);
            EnsureNoReparsePointAlongPath(fullSaveDir, dest);
            var dir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            if (IsRedactedInBackup(rel))
            {
                var entryBytes = ReadAll(entry);
                byte[]? merged = null;
                try
                {
                    merged = MergePreservedLiveCredentials(entryBytes, dest, preserveLiveDatabaseSettings);
                    WriteWhole(dest, merged);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(entryBytes);
                    if (merged is not null && !ReferenceEquals(merged, entryBytes))
                    {
                        CryptographicOperations.ZeroMemory(merged);
                    }
                }
            }
            else
            {
                entry.ExtractToFile(dest, overwrite: true);
            }
        }

        if (takeIdentity && origin.BackupHasInstallId)
        {
            // The identity pair goes last, each file whole (temporary file, flushed, renamed): the hub state first, then the
            // install id, which makes the folder the backup's server. A backup without a valid install id brings neither:
            // its hub state would belong to no known server.
            if (identity.TryGetValue(HubFolderLimits.StateFileName, out var hubState))
            {
                var hubDest = Path.Combine(fullSaveDir, HubFolderLimits.StateFileName);
                EnsureNoReparsePointAlongPath(fullSaveDir, hubDest);
                var hubBytes = ReadAll(hubState);
                try
                {
                    WriteWhole(hubDest, FolderLicenceFiles.KeepLicenceOf(hubDest, hubBytes));
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(hubBytes);
                }
            }

            if (identity.TryGetValue(FolderIdentity.InstallIdFileName, out var installIdEntry))
            {
                var idBytes = ReadAll(installIdEntry);
                try
                {
                    var id = System.Text.Encoding.UTF8.GetString(idBytes).Trim();
                    if (FolderIdentity.IsInstallId(id))
                    {
                        var idDest = Path.Combine(fullSaveDir, FolderIdentity.InstallIdFileName);
                        EnsureNoReparsePointAlongPath(fullSaveDir, idDest);
                        WriteWhole(idDest, System.Text.Encoding.UTF8.GetBytes(id));
                    }
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(idBytes);
                }
            }
        }

        WriteRestoreLog(fullSaveDir, backupFileName, origin, installId);
        return databaseEntry;
    }

    /// <summary>
    /// Parses the newest release's details (from the developer's hub, <see cref="DeveloperHubAddress.LatestRelease"/>)
    /// and compares it to the local build stamp.
    /// </summary>
    /// <param name="releaseJson">Raw JSON: tag_name, published_at, body, html_url (the download link).</param>
    /// <param name="localBuildStamp">Local <c>.hnmo-build</c> stamp, if present.</param>
    /// <returns>Parsed update check result.</returns>
    public static UpdateCheckResult ParseRelease(string releaseJson, string? localBuildStamp)
    {
        using var doc = JsonDocument.Parse(releaseJson);
        var root = doc.RootElement;
        var tag = root.TryGetProperty("tag_name", out var t) ? (t.GetString() ?? "latest") : "latest";
        var body = root.TryGetProperty("body", out var b) ? (b.GetString() ?? string.Empty) : string.Empty;
        var htmlUrl = root.TryGetProperty("html_url", out var u) ? (u.GetString() ?? string.Empty) : string.Empty;
        var published = string.Empty;
        var isNewer = false;

        if (root.TryGetProperty("published_at", out var p) && DateTimeOffset.TryParse(p.GetString(), out var publishedUtc))
        {
            published = FormatSydneyTime(publishedUtc);
            if (!string.IsNullOrWhiteSpace(localBuildStamp))
            {
                var parts = localBuildStamp.Trim().Split('-');
                var datePart = parts.LastOrDefault();
                if (datePart is { Length: 8 } && DateOnly.TryParseExact(datePart, "yyyyMMdd", out var localDate))
                {
                    var localUtc = new DateTimeOffset(localDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
                    isNewer = publishedUtc > localUtc.AddDays(1);
                }
            }
            else
            {
                isNewer = true;
            }
        }

        return new UpdateCheckResult(tag, published, body, htmlUrl, isNewer);
    }

    /// <summary>
    /// Reads the last <paramref name="maxLines"/> lines from a log file safely while it is being written.
    /// </summary>
    /// <param name="logFilePath">The log file path.</param>
    /// <param name="maxLines">Maximum number of trailing lines to return.</param>
    /// <returns>The trailing log lines.</returns>
    public static IReadOnlyList<string> ReadTailLines(string logFilePath, int maxLines = 120)
    {
        if (!File.Exists(logFilePath))
        {
            return Array.Empty<string>();
        }

        var lines = new Queue<string>(maxLines);
        using var stream = new FileStream(logFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            if (lines.Count == maxLines)
            {
                lines.Dequeue();
            }

            lines.Enqueue(line);
        }

        return lines.ToArray();
    }

    /// <summary>
    /// Returns whether <paramref name="zipPath"/> was created as a manual backup (<c>Manual: true</c> in
    /// <see cref="BackupContentsEntryName"/>), plain or encrypted.
    /// </summary>
    /// <param name="zipPath">Full path to the backup archive.</param>
    /// <returns><c>true</c> for a manual backup; <c>false</c> for another one, or when it can't be read. So this must not decide about deleting a backup.</returns>
    public static bool IsManualBackup(string zipPath) => TryReadKind(zipPath)?.IsManual ?? false;

    /// <summary>
    /// Enforces daily/weekly/monthly retention across <c>save/backups/*.zip</c> (keeping the newest backup per
    /// calendar day, ISO week, and month up to the configured limits) while preserving all manual backups, and returns
    /// the remaining total size. A backup which can't be read (its key isn't here, it's in use, damaged, or of an unknown
    /// format) may be a manual one, so it's kept, too, like the one an unsettled update needs for its way back. None of the
    /// kept ones takes the place of an automatic backup.
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="keepDaily">Daily backups to keep (default 7).</param>
    /// <param name="keepWeekly">Weekly backups to keep (default 4).</param>
    /// <param name="keepMonthly">Monthly backups to keep (default 3).</param>
    /// <returns>Summary of kept and removed archives.</returns>
    public static BackupRetentionSummary ApplyBackupRetention(
        string saveDirectory,
        int keepDaily = 7,
        int keepWeekly = 4,
        int keepMonthly = 3)
    {
        var backupsDir = Path.Combine(saveDirectory, "backups");
        if (!Directory.Exists(backupsDir))
        {
            return new BackupRetentionSummary(0, 0, 0);
        }

        var files = EnumerateBackupsNewestFirst(backupsDir).ToList();
        if (files.Count == 0)
        {
            return new BackupRetentionSummary(0, 0, 0);
        }

        var tz = GetSydneyTimeZone();
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Backups with the players' data and those without it (the database could not be saved) are counted apart, so that one
        // without it never takes the place of one with it.
        var seenDays = new HashSet<(bool HasPlayerData, DateOnly Day)>();
        var seenWeeks = new HashSet<(bool HasPlayerData, int Year, int Week)>();
        var seenMonths = new HashSet<(bool HasPlayerData, int Year, int Month)>();
        var keptDays = new int[2];
        var keptWeeks = new int[2];
        var keptMonths = new int[2];

        var neededByUpdates = FindBackupsNeededByUpdates(saveDirectory);
        foreach (var file in files)
        {
            if (neededByUpdates is null || neededByUpdates.Contains(file.Name) || TryReadKind(file.FullName) is not { IsManual: false } kind)
            {
                keep.Add(file.FullName);
                continue;
            }

            var local = TimeZoneInfo.ConvertTime(new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero), tz).DateTime;
            var day = DateOnly.FromDateTime(local);
            var week = (kind.HasPlayerData, System.Globalization.ISOWeek.GetYear(local), System.Globalization.ISOWeek.GetWeekOfYear(local));
            var month = (kind.HasPlayerData, local.Year, local.Month);
            var count = kind.HasPlayerData ? 1 : 0;

            var isNewDay = seenDays.Add((kind.HasPlayerData, day));
            var isNewWeek = seenWeeks.Add(week);
            var isNewMonth = seenMonths.Add(month);

            var selected = false;
            if (isNewDay && keptDays[count] < Math.Max(1, keepDaily))
            {
                keptDays[count]++;
                selected = true;
            }

            if (isNewWeek && keptWeeks[count] < keepWeekly)
            {
                keptWeeks[count]++;
                selected = true;
            }

            if (isNewMonth && keptMonths[count] < keepMonthly)
            {
                keptMonths[count]++;
                selected = true;
            }

            if (selected)
            {
                keep.Add(file.FullName);
            }
        }

        var removed = 0;
        long totalBytes = 0;
        foreach (var file in files)
        {
            if (!keep.Contains(file.FullName))
            {
                try
                {
                    file.Delete();
                    removed++;
                }
                catch (IOException)
                {
                    totalBytes += file.Length;
                }
            }
            else
            {
                totalBytes += file.Length;
            }
        }

        return new BackupRetentionSummary(keep.Count, totalBytes, removed);
    }

    /// <summary>Computes drive free space and save/logs/backups/database sizes.</summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="lowDiskWarningMb">Threshold (MB) below which <see cref="DiskUsageReport.IsLowDisk"/> is true.</param>
    /// <returns>Disk usage report.</returns>
    public static DiskUsageReport GetDiskUsage(string saveDirectory, int lowDiskWarningMb = 2048) =>
        GetDiskUsage(saveDirectory, lowDiskWarningMb, driveInfoProvider: null);

    /// <summary>Computes drive free space and save/logs/backups/database sizes with an optional test drive probe.</summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="lowDiskWarningMb">Threshold (MB) below which <see cref="DiskUsageReport.IsLowDisk"/> is true.</param>
    /// <param name="driveInfoProvider">Optional drive-probe callback receiving the resolved query directory (tests only).</param>
    /// <returns>Disk usage report.</returns>
    internal static DiskUsageReport GetDiskUsage(
        string saveDirectory,
        int lowDiskWarningMb,
        Func<string, (string DriveRoot, long TotalBytes, long FreeBytes)>? driveInfoProvider)
    {
        var fullSave = Path.GetFullPath(saveDirectory);
        var queryDir = DiskSpaceHelper.ResolveDriveQueryDirectory(fullSave) ?? fullSave;
        var root = DiskSpaceHelper.ResolveDriveRoot(queryDir) ?? Path.GetPathRoot(fullSave) ?? fullSave;
        long totalDrive = 0;
        long freeDrive = 0;
        try
        {
            if (driveInfoProvider is not null)
            {
                (root, totalDrive, freeDrive) = driveInfoProvider(queryDir);
            }
            else
            {
                // Query the resolved target/ancestor directory rather than Path.GetPathRoot so Linux mounted volumes aren't masked by '/'.
                var drive = new DriveInfo(queryDir);
                if (drive.IsReady)
                {
                    totalDrive = drive.TotalSize;
                    freeDrive = drive.AvailableFreeSpace;
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
        }

        var saveBytes = SumDirectoryBytes(fullSave);
        var logsBytes = SumDirectoryBytes(Path.Combine(fullSave, "logs"));
        var backupsBytes = SumDirectoryBytes(Path.Combine(fullSave, "backups"));
        var databaseBytes = SumDirectoryBytes(Path.Combine(fullSave, "database"));
        var thresholdBytes = Math.Max(1L, lowDiskWarningMb) * 1024L * 1024L;
        var isLow = totalDrive > 0 && (freeDrive < thresholdBytes || (freeDrive * 20L) < totalDrive);
        return new DiskUsageReport(root, totalDrive, freeDrive, saveBytes, logsBytes, backupsBytes, databaseBytes, lowDiskWarningMb, isLow);
    }

    private static long? SumDirectoryBytes(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.Directory) == 0)
            {
                return 0;
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return 0;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return null;
        }

        long sum = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                try
                {
                    sum += new FileInfo(file).Length;
                }
                catch (IOException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException)
        {
            return 0;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return null;
        }

        return sum;
    }

    private static TimeZoneInfo GetSydneyTimeZone() => HnmoTime.ResolveZone(null);

    private static string BackupPath(string saveDirectory, string backupFileName)
    {
        if (string.IsNullOrWhiteSpace(backupFileName)
            || Path.IsPathRooted(backupFileName)
            || backupFileName.Contains('/')
            || backupFileName.Contains('\\')
            || backupFileName.Contains(':')
            || backupFileName.Contains("..", StringComparison.Ordinal)
            || backupFileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || string.Equals(backupFileName, ".", StringComparison.Ordinal))
        {
            throw new ArgumentException("Invalid backup file name.", nameof(backupFileName));
        }

        var fullSaveDir = Path.GetFullPath(saveDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var backupsDir = Path.GetFullPath(Path.Combine(fullSaveDir, "backups")).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var zipPath = Path.GetFullPath(Path.Combine(backupsDir, backupFileName));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!zipPath.StartsWith(backupsDir + Path.DirectorySeparatorChar, comparison))
        {
            throw new ArgumentException("Invalid backup file name.", nameof(backupFileName));
        }

        EnsureNoReparsePointAlongPath(fullSaveDir, zipPath);
        if (!File.Exists(zipPath))
        {
            throw new FileNotFoundException("Backup archive not found.", zipPath);
        }

        return zipPath;
    }

    private static BackupOrigin OriginOf(string saveDirectory, ZipArchive zip)
    {
        // The same entry the restore would write as save/install-id (any spelling: SAVE/install-id, save/Install-Id on
        // Windows, save/./install-id...), so no other spelling slips past the question or past "keep this folder's".
        string? backupId = null;
        if (IdentityEntries(Path.GetFullPath(saveDirectory), zip).TryGetValue(FolderIdentity.InstallIdFileName, out var entry))
        {
            var text = System.Text.Encoding.UTF8.GetString(ReadAll(entry)).Trim();
            backupId = FolderIdentity.IsInstallId(text) ? text : null;
        }

        var thisId = FolderIdentity.ReadInstallId(saveDirectory);
        var fromOther = backupId is not null && !string.Equals(backupId, thisId, StringComparison.OrdinalIgnoreCase);
        return new BackupOrigin(fromOther, backupId is not null, thisId is not null);
    }

    /// <summary>
    /// The path inside the save folder an archive entry would be written to (forward slashes), from the resolved
    /// destination; <c>null</c> for an entry outside <c>save/</c> or one that resolves outside the save folder.
    /// </summary>
    private static string? SaveRelativePath(string fullSaveDir, ZipArchiveEntry entry)
    {
        if (string.IsNullOrEmpty(entry.Name) || !entry.FullName.StartsWith("save/", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var entryRel = entry.FullName["save/".Length..];
        if (entryRel.Contains(':') || Path.IsPathRooted(entryRel))
        {
            return null;
        }

        var trimmedRoot = fullSaveDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var dest = Path.GetFullPath(Path.Combine(trimmedRoot, entryRel));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!dest.StartsWith(trimmedRoot + Path.DirectorySeparatorChar, comparison))
        {
            return null;
        }

        var rel = Path.GetRelativePath(trimmedRoot, dest).Replace(Path.DirectorySeparatorChar, '/');
        return rel.Contains(':') ? null : rel;
    }

    /// <summary>The archive's entries that resolve to an identity file (<see cref="IdentityFileNames"/>); the last one wins.</summary>
    private static Dictionary<string, ZipArchiveEntry> IdentityEntries(string fullSaveDir, ZipArchive zip)
    {
        var found = new Dictionary<string, ZipArchiveEntry>(PathComparer);
        foreach (var entry in zip.Entries)
        {
            if (SaveRelativePath(fullSaveDir, entry) is { } rel && IdentityFileNames.FirstOrDefault(n => PathComparer.Equals(n, rel)) is { } name)
            {
                found[name] = entry;
            }
        }

        return found;
    }

    private static byte[] ReadAll(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    /// <summary>Adds the host agreement's acceptances of a backup to the ones here.</summary>
    private static void AddHostAgreements(string fullSaveDir, ZipArchiveEntry entry)
    {
        EnsureNoReparsePointAlongPath(fullSaveDir, HostAgreementLog.PathIn(fullSaveDir));
        try
        {
            HostAgreementLog.AddMissing(fullSaveDir, ReadAll(entry));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // What is here stays as it is, and the host is asked again if nothing is: no reason to stop a restore half-way.
        }
    }

    /// <summary>Writes a file whole: a temporary file beside it, flushed to the disk, then renamed over it.</summary>
    private static void WriteWhole(string path, byte[] bytes, Action<string>? restrictFile = null)
    {
        var temporary = path + ".restoring.tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            restrictFile?.Invoke(temporary);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    private static void WriteRestoreLog(string saveDirectory, string backupFileName, BackupOrigin origin, InstallIdChoice choice)
    {
        var what = !origin.FromOtherFolder
            ? "backup of this folder; install id unchanged"
            : choice == InstallIdChoice.TakeBackup
                ? "backup from another HNMO folder; the host chose to take the backup's install id and hub state (the server moved here)"
                : "backup from another HNMO folder; the host chose to keep this folder's install id and hub state (only the data came over)";
        var line = $"{FormatSydneyTime(DateTimeOffset.UtcNow)} (Sydney) restored {backupFileName}: {what}.{Environment.NewLine}";
        try
        {
            var log = Path.Combine(saveDirectory, RestoreLogRelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            File.AppendAllText(log, line);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The restore itself is done; a log that can't be written doesn't undo it.
        }
    }

    /// <summary>Gets the files which belong into a backup, with their paths inside <c>save/</c>.</summary>
    /// <param name="fullSaveDir">The <c>save/</c> directory.</param>
    /// <param name="filesRoot">The folder to read: <paramref name="fullSaveDir"/>, or a copy of its files.</param>
    private static IEnumerable<(string File, string RelativePath)> BackupFilesOf(string fullSaveDir, string filesRoot)
    {
        if (!Directory.Exists(filesRoot))
        {
            yield break;
        }

        RejectLeafReparsePoint(filesRoot, "save directory");
        foreach (var file in Directory.EnumerateFiles(filesRoot, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(filesRoot, file).Replace('\\', '/');
            if (IsLeftOutOfBackup(rel, fullSaveDir))
            {
                continue;
            }

            if (rel.Contains(':'))
            {
                throw new InvalidDataException($"Refusing to archive file with disallowed ':' in path '{rel}'.");
            }

            EnsureNoReparsePointAlongPath(filesRoot, file);
            yield return (file, rel);
        }
    }

    /// <summary>
    /// Takes the restore lease unless the caller holds it already.
    /// </summary>
    /// <returns>The lease to dispose when the restore ends.</returns>
    private static IDisposable EnterRestore()
    {
        if (CurrentFlowHoldsRestoreLease.Value)
        {
            return NoOpLease.Instance;
        }

        return TryBeginRestore(out var lease)
            ? lease
            : throw new InvalidOperationException("Cannot restore while another backup or restore operation is in progress.");
    }

    private sealed class NoOpLease : IDisposable
    {
        public static readonly NoOpLease Instance = new();

        public void Dispose()
        {
        }
    }

    private sealed class CoordinationLease(bool isBackup) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this._disposed, 1) != 0)
            {
                return;
            }

            lock (BackupRestoreGate)
            {
                if (isBackup)
                {
                    _activeBackupCount = Math.Max(0, _activeBackupCount - 1);
                }
                else
                {
                    _activeRestoreCount = Math.Max(0, _activeRestoreCount - 1);
                    CurrentFlowHoldsRestoreLease.Value = false;
                }
            }
        }
    }

    private static void WriteBackupArchive(
        Stream outputStream,
        string fullSaveDir,
        string filesRoot,
        string? databaseDumpSqlPath,
        bool hasDatabaseDump,
        bool isManual,
        bool? separateSeasonSix,
        out IReadOnlyList<string> databases,
        Dictionary<string, string> checksums)
    {
        databases = [];
        using var zip = new ZipArchive(outputStream, ZipArchiveMode.Create, leaveOpen: true);
        foreach (var (file, rel) in BackupFilesOf(fullSaveDir, filesRoot))
        {
            var entryName = $"save/{rel}";
            if (IsRedactedInBackup(rel))
            {
                var rawBytes = File.ReadAllBytes(file);
                byte[]? redacted = null;
                try
                {
                    redacted = RedactSettingsCredentials(rawBytes);
                    var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
                    using (var entryStream = entry.Open())
                    {
                        entryStream.Write(redacted);
                    }

                    checksums[entryName] = Convert.ToHexStringLower(SHA256.HashData(redacted));
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(rawBytes);
                    if (redacted is not null)
                    {
                        CryptographicOperations.ZeroMemory(redacted);
                    }
                }
            }
            else
            {
                var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
                using var entryStream = entry.Open();
                using var sourceStream = File.OpenRead(file);
                checksums[entryName] = CopyAndHashSha256(sourceStream, entryStream);
            }
        }

        if (hasDatabaseDump && databaseDumpSqlPath is not null)
        {
            if (Path.GetFileName(databaseDumpSqlPath).Contains(':'))
            {
                throw new InvalidDataException("Refusing to archive database dump with disallowed ':' in file name.");
            }

            RejectLeafReparsePoint(databaseDumpSqlPath, "database dump");
            var entry = zip.CreateEntry("database.sql", CompressionLevel.Optimal);
            using (var entryStream = entry.Open())
            using (var dumpStream = File.OpenRead(databaseDumpSqlPath))
            {
                checksums["database.sql"] = CopyAndHashSha256(dumpStream, entryStream);
            }

            databases = ReadDumpDatabases(databaseDumpSqlPath);
        }

        // i273 + D1 format 2: realm databases and per-entry SHA-256 checksums, verified before restore.
        var contents = zip.CreateEntry(BackupContentsEntryName, CompressionLevel.Optimal);
        using (var stream = contents.Open())
        {
            JsonSerializer.Serialize(
                stream,
                new BackupContents(BackupContents.CurrentFormatVersion, databases, checksums, isManual, separateSeasonSix));
        }
    }

    private static byte[] RedactSettingsCredentials(byte[] rawBytes)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(rawBytes) as JsonObject
                ?? throw new InvalidDataException("hnmo-settings.json must contain a JSON object to be safely redacted for backup.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("hnmo-settings.json could not be parsed to redact database credentials before backup.", ex);
        }

        RedactObjectCredentials(root, insideConnectionStrings: false);
        return Encoding.UTF8.GetBytes(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static bool IsRedactedSettingsPropertyName(string key)
    {
        if (RedactedSettingsPropertyNames.Contains(key))
        {
            return true;
        }

        // Avoid false positives on unrelated non-database fields such as Admin* settings.
        if (key.StartsWith("Admin", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (key.Contains("ConnectionString", StringComparison.OrdinalIgnoreCase)
            || key.Contains("DatabaseUrl", StringComparison.OrdinalIgnoreCase)
            || key.Contains("DatabaseUri", StringComparison.OrdinalIgnoreCase)
            || key.Contains("Password", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return key.StartsWith("Postgres", StringComparison.OrdinalIgnoreCase)
            && (key.Contains("Pass", StringComparison.OrdinalIgnoreCase)
                || key.Contains("Pwd", StringComparison.OrdinalIgnoreCase)
                || key.Contains("Secret", StringComparison.OrdinalIgnoreCase)
                || key.Contains("Token", StringComparison.OrdinalIgnoreCase)
                || key.Contains("Conn", StringComparison.OrdinalIgnoreCase)
                || key.Contains("Url", StringComparison.OrdinalIgnoreCase)
                || key.Contains("Uri", StringComparison.OrdinalIgnoreCase)
                || key.Contains("Dsn", StringComparison.OrdinalIgnoreCase));
    }

    private static string RedactInlineCredentials(string value)
    {
        var result = PostgresUriPasswordRegex.Replace(value, "$1:@");
        result = NpgsqlPasswordKvRegex.Replace(result, "$1=");
        return result;
    }

    private static bool ContainsRedactedInlineCredential(string value) =>
        PostgresUriEmptyPasswordRegex.IsMatch(value) || NpgsqlEmptyPasswordKvRegex.IsMatch(value);

    private static void RedactObjectCredentials(JsonObject obj, bool insideConnectionStrings)
    {
        foreach (var key in obj.Select(kv => kv.Key).ToList())
        {
            var value = obj[key];
            var isConnectionStringsSection = insideConnectionStrings || string.Equals(key, "ConnectionStrings", StringComparison.OrdinalIgnoreCase);
            if ((insideConnectionStrings || IsRedactedSettingsPropertyName(key)) && value is not JsonObject and not JsonArray)
            {
                obj[key] = string.Empty;
            }
            else if (value is JsonObject child)
            {
                RedactObjectCredentials(child, isConnectionStringsSection);
            }
            else if (value is JsonArray array)
            {
                RedactArrayCredentials(array, isConnectionStringsSection);
            }
            else if (value is JsonValue jsonVal && jsonVal.TryGetValue<string>(out var text) && !string.IsNullOrEmpty(text))
            {
                var redactedText = RedactInlineCredentials(text);
                if (!string.Equals(redactedText, text, StringComparison.Ordinal))
                {
                    obj[key] = redactedText;
                }
            }
        }
    }

    private static void RedactArrayCredentials(JsonArray array, bool insideConnectionStrings)
    {
        for (var i = 0; i < array.Count; i++)
        {
            var item = array[i];
            if (item is JsonObject itemObj)
            {
                RedactObjectCredentials(itemObj, insideConnectionStrings);
            }
            else if (item is JsonArray nestedArray)
            {
                RedactArrayCredentials(nestedArray, insideConnectionStrings);
            }
            else if (item is JsonValue jsonVal && jsonVal.TryGetValue<string>(out var text) && !string.IsNullOrEmpty(text))
            {
                if (insideConnectionStrings)
                {
                    array[i] = string.Empty;
                }
                else
                {
                    var redactedText = RedactInlineCredentials(text);
                    if (!string.Equals(redactedText, text, StringComparison.Ordinal))
                    {
                        array[i] = redactedText;
                    }
                }
            }
        }
    }

    private static readonly string[] LiveDatabaseAndPortPropertyNames =
    [
        "DatabaseName",
        "SharedHostDatabaseName",
        "StandaloneSharedHostMode",
        "DatabaseHost",
        "DatabasePort",
        "DatabaseUser",
        "DatabasePassword",
        "WebPort",
        "AdminPort",
        "ConnectServerPort",
        "ManagementControlPort",
        "WebUrls",
        "OpenBrowserUrl",
        "PublicAddress",
        "GameAddress",
        "PublicDomainUrl",
        "PostgresPath",
        "SavePath",
        "ServerPath",
        "DataPath",
    ];

    private static byte[] MergePreservedLiveCredentials(byte[] restoredBytes, string liveSettingsPath, bool preserveLiveDatabaseSettings = false)
    {
        // The credentials are the live file's. When it is damaged or gone, HNMO still knows the ones it last read.
        var lastRead = HostSettingsStore.GetLastRead(liveSettingsPath) is { } text ? JsonNode.Parse(text) as JsonObject : null;
        var hasLiveFile = File.Exists(liveSettingsPath);
        JsonObject restoredObj;
        try
        {
            restoredObj = JsonNode.Parse(restoredBytes) as JsonObject
                ?? throw new InvalidDataException("Backup hnmo-settings.json must contain a JSON object; refusing to overwrite live settings.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Backup hnmo-settings.json is malformed JSON; refusing to overwrite live settings.", ex);
        }

        if (!HostSettingsStore.IsReadable(Encoding.UTF8.GetString(restoredBytes)))
        {
            throw new InvalidDataException("The settings in this backup (hnmo-settings.json) are damaged; refusing to overwrite live settings. Choose another backup. / Cài đặt trong bản sao lưu này (hnmo-settings.json) bị hỏng nên không ghi đè cài đặt hiện tại. Hãy chọn bản sao lưu khác.");
        }

        if (!hasLiveFile && lastRead is null)
        {
            if (!preserveLiveDatabaseSettings)
            {
                return restoredBytes;
            }

            var stripped = false;
            foreach (var propName in LiveDatabaseAndPortPropertyNames)
            {
                var restoredKey = restoredObj.Select(kv => kv.Key)
                    .FirstOrDefault(k => string.Equals(k, propName, StringComparison.OrdinalIgnoreCase));
                if (restoredKey is not null)
                {
                    restoredObj.Remove(restoredKey);
                    stripped = true;
                }
            }

            return stripped
                ? Encoding.UTF8.GetBytes(restoredObj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }))
                : restoredBytes;
        }

        byte[] liveBytes = [];
        try
        {
            if (hasLiveFile)
            {
                liveBytes = File.ReadAllBytes(liveSettingsPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException("Could not read live hnmo-settings.json to preserve credentials; refusing to overwrite live settings.", ex);
        }

        JsonObject? liveObj = null;
        JsonException? damage = null;
        try
        {
            liveObj = hasLiveFile ? JsonNode.Parse(liveBytes) as JsonObject : null;
        }
        catch (JsonException ex)
        {
            damage = ex;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(liveBytes);
        }

        // A damaged file is what the host repairs with this restore. It can also be a JSON object in which a value has the
        // wrong type: what it still tells counts, the rest comes from what HNMO last read.
        var liveIsReadable = liveObj is not null && !HostSettingsStore.IsUnreadable(liveSettingsPath);
        if (!liveIsReadable && lastRead is null)
        {
            throw new InvalidDataException("Live hnmo-settings.json is damaged; refusing to overwrite live credentials.", damage);
        }

        var changed = liveObj is not null && RestoreEmptyCredentials(restoredObj, liveObj, insideConnectionStrings: false);
        if (!liveIsReadable)
        {
            changed |= RestoreEmptyCredentials(restoredObj, lastRead!, insideConnectionStrings: false);
        }

        if (preserveLiveDatabaseSettings)
        {
            var sourceObj = liveObj ?? lastRead;
            if (sourceObj is not null)
            {
                foreach (var propName in LiveDatabaseAndPortPropertyNames)
                {
                    var liveKey = sourceObj.Select(kv => kv.Key)
                        .FirstOrDefault(k => string.Equals(k, propName, StringComparison.OrdinalIgnoreCase));
                    var restoredKey = restoredObj.Select(kv => kv.Key)
                        .FirstOrDefault(k => string.Equals(k, propName, StringComparison.OrdinalIgnoreCase));
                    if (liveKey is null || sourceObj[liveKey] is not { } liveVal)
                    {
                        if (restoredKey is not null)
                        {
                            restoredObj.Remove(restoredKey);
                            changed = true;
                        }

                        continue;
                    }

                    restoredObj[restoredKey ?? propName] = liveVal.DeepClone();
                    changed = true;
                }
            }
        }

        if (changed)
        {
            return Encoding.UTF8.GetBytes(restoredObj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }

        return restoredBytes;
    }

    private static bool RestoreEmptyCredentials(JsonObject restoredObj, JsonObject liveObj, bool insideConnectionStrings)
    {
        var changed = false;
        foreach (var (key, liveValue) in liveObj)
        {
            var isConnectionStringsSection = insideConnectionStrings || string.Equals(key, "ConnectionStrings", StringComparison.OrdinalIgnoreCase);
            var restoredKey = restoredObj.Select(kv => kv.Key)
                .FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));

            if (insideConnectionStrings || IsRedactedSettingsPropertyName(key))
            {
                if (liveValue is JsonValue lv && lv.TryGetValue<string>(out var liveText) && !string.IsNullOrEmpty(liveText))
                {
                    var restoredText = restoredKey is not null
                        && restoredObj[restoredKey] is JsonValue rv
                        && rv.TryGetValue<string>(out var rs)
                            ? rs
                            : null;
                    if (string.IsNullOrEmpty(restoredText))
                    {
                        restoredObj[restoredKey ?? key] = liveText;
                        changed = true;
                    }
                }
                else if (liveValue is JsonObject liveChildObj && restoredKey is not null && restoredObj[restoredKey] is JsonObject restoredChildObj)
                {
                    changed |= RestoreEmptyCredentials(restoredChildObj, liveChildObj, isConnectionStringsSection);
                }
                else if (liveValue is JsonArray liveChildArr && restoredKey is not null && restoredObj[restoredKey] is JsonArray restoredChildArr)
                {
                    changed |= RestoreArrayCredentials(restoredChildArr, liveChildArr, isConnectionStringsSection);
                }
            }
            else if (liveValue is JsonObject liveChild)
            {
                if (restoredKey is not null && restoredObj[restoredKey] is JsonObject restoredChild)
                {
                    changed |= RestoreEmptyCredentials(restoredChild, liveChild, isConnectionStringsSection);
                }
            }
            else if (liveValue is JsonArray liveArray)
            {
                if (restoredKey is not null && restoredObj[restoredKey] is JsonArray restoredArray)
                {
                    changed |= RestoreArrayCredentials(restoredArray, liveArray, isConnectionStringsSection);
                }
            }
            else if (liveValue is JsonValue liveInline && liveInline.TryGetValue<string>(out var liveInlineText)
                && restoredKey is not null
                && restoredObj[restoredKey] is JsonValue restoredInline
                && restoredInline.TryGetValue<string>(out var restoredInlineText)
                && ShouldRestoreInlineCredential(restoredInlineText, liveInlineText))
            {
                restoredObj[restoredKey] = liveInlineText;
                changed = true;
            }
        }

        return changed;
    }

    private static bool RestoreArrayCredentials(JsonArray restoredArray, JsonArray liveArray, bool insideConnectionStrings)
    {
        var changed = false;
        var count = Math.Min(restoredArray.Count, liveArray.Count);
        for (var i = 0; i < count; i++)
        {
            var liveItem = liveArray[i];
            var restoredItem = restoredArray[i];
            if (liveItem is JsonObject liveObj && restoredItem is JsonObject restoredObj)
            {
                changed |= RestoreEmptyCredentials(restoredObj, liveObj, insideConnectionStrings);
            }
            else if (liveItem is JsonArray liveNested && restoredItem is JsonArray restoredNested)
            {
                changed |= RestoreArrayCredentials(restoredNested, liveNested, insideConnectionStrings);
            }
            else if (liveItem is JsonValue lv && lv.TryGetValue<string>(out var liveText) && !string.IsNullOrEmpty(liveText)
                && restoredItem is JsonValue rv && rv.TryGetValue<string>(out var restoredText))
            {
                if ((insideConnectionStrings && string.IsNullOrEmpty(restoredText))
                    || ShouldRestoreInlineCredential(restoredText, liveText))
                {
                    restoredArray[i] = liveText;
                    changed = true;
                }
            }
        }

        return changed;
    }

    private static bool ShouldRestoreInlineCredential(string restoredText, string liveText)
    {
        var redactedLive = RedactInlineCredentials(liveText);
        if (string.Equals(redactedLive, liveText, StringComparison.Ordinal))
        {
            return false;
        }

        return ContainsRedactedInlineCredential(restoredText)
            && string.Equals(RedactInlineCredentials(restoredText), redactedLive, StringComparison.Ordinal);
    }

    private static string CopyAndHashSha256(Stream source, Stream destination)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            hasher.AppendData(buffer, 0, read);
            destination.Write(buffer, 0, read);
        }

        return Convert.ToHexStringLower(hasher.GetHashAndReset());
    }

    private static string ComputeEntrySha256Hex(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            hasher.AppendData(buffer, 0, read);
        }

        return Convert.ToHexStringLower(hasher.GetHashAndReset());
    }

    /// <summary>
    /// Whether a backup is a manual one and holds the players' data; null when that can't be told: its key isn't here, the file is in use or damaged,
    /// or its manifest is missing, unreadable or of an unknown format. What decides about deleting a backup has to keep
    /// it then.
    /// </summary>
    private static BackupKind? TryReadKind(string zipPath)
    {
        try
        {
            if (!BackupCrypto.IsEncryptedFile(zipPath))
            {
                return GetKind(ReadBackupContents(zipPath));
            }

            if (BackupCrypto.TryResolveKey() is not { } key)
            {
                return null;
            }

            try
            {
                // Reading an encrypted backup decrypts all of it, so the answer is remembered, but only for this key and
                // this file: the start of the file holds the nonce and the tag, which differ for every encrypted file.
                var file = new FileInfo(zipPath);
                var identity = $"{file.Length}|{file.LastWriteTimeUtc.Ticks}|{BackupCrypto.ReadEnvelopeStart(zipPath)}|{ComputeKeyFingerprint(key)}";
                if (KindCache.TryGetValue(file.FullName, out var cached) && cached.Identity == identity)
                {
                    return cached.Kind;
                }

                var kind = GetKind(ReadBackupContents(zipPath, key));
                if (kind is { } known)
                {
                    KindCache[file.FullName] = (identity, known);
                }

                return kind;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
            }
        }
        catch (Exception)
        {
            // Whatever it is, the backup couldn't be read.
            return null;
        }
    }

    private static BackupKind? GetKind(BackupContents? contents) =>
        contents is { Format: BackupContents.LegacyFormatVersion or BackupContents.CurrentFormatVersion }
            ? new BackupKind(contents.Manual, contents.Databases is { Count: > 0 } || contents.EntrySha256?.ContainsKey("database.sql") is true)
            : null;

    /// <summary>
    /// The backups which an update may still need for its way back: the one its plan names, until the update is settled.
    /// The names are those of the launcher's updater.
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <returns>The file names, or null when that can't be told.</returns>
    private static HashSet<string>? FindBackupsNeededByUpdates(string saveDirectory)
    {
        var needed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var updates = Path.Combine(saveDirectory, "updates");
        try
        {
            if (!Directory.Exists(updates))
            {
                return needed;
            }

            foreach (var folder in Directory.EnumerateDirectories(updates))
            {
                // Its marker and its journal go when the update is confirmed or undone. A new plan has neither yet.
                var plan = new FileInfo(Path.Combine(folder, "plan.json"));
                var isUnsettled = File.Exists(Path.Combine(folder, "verify.json")) || File.Exists(Path.Combine(folder, "journal.jsonl"));
                if (!isUnsettled && (!plan.Exists || plan.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1)))
                {
                    continue;
                }

                using var document = JsonDocument.Parse(File.ReadAllBytes(plan.FullName));
                if (document.RootElement.TryGetProperty("BackupZip", out var backup) && backup.GetString() is { Length: > 0 } name)
                {
                    needed.Add(Path.GetFileName(name));
                }
            }

            return needed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static BackupContents? ReadBackupContents(ZipArchive zip)
    {
        var matches = zip.Entries
            .Where(e => e.FullName.Equals(BackupContentsEntryName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (matches.Count == 0)
        {
            return null;
        }

        if (matches.Count > 1)
        {
            throw new InvalidDataException($"Backup archive contains duplicate manifest entries for '{BackupContentsEntryName}'.");
        }

        var entry = matches[0];

        if (entry.Length > MaxBackupContentsBytes)
        {
            throw new InvalidDataException($"Backup manifest '{BackupContentsEntryName}' exceeds the maximum allowed size of {MaxBackupContentsBytes} bytes.");
        }

        using var stream = entry.Open();
        using var bounded = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (bounded.Length + read > MaxBackupContentsBytes)
            {
                throw new InvalidDataException($"Backup manifest '{BackupContentsEntryName}' exceeds the maximum allowed size of {MaxBackupContentsBytes} bytes.");
            }

            bounded.Write(buffer, 0, read);
        }

        bounded.Position = 0;
        return JsonSerializer.Deserialize<BackupContents>(bounded);
    }

    internal static void VerifyBackupChecksums(ZipArchive zip, bool allowLegacyUnverified = false)
    {
        var contents = ReadBackupContents(zip);
        if (contents is null)
        {
            if (allowLegacyUnverified)
            {
                return;
            }

            throw new LegacyBackupUnverifiedException(
                $"This is an older backup, not checksum-verified (missing manifest '{BackupContentsEntryName}'). Confirm to restore it anyway. / Đây là bản sao lưu cũ, chưa được xác minh mã kiểm tra (thiếu tệp kê khai '{BackupContentsEntryName}'). Hãy xác nhận nếu bạn vẫn muốn khôi phục.");
        }

        if (contents.Format == BackupContents.LegacyFormatVersion)
        {
            // Genuine 1.0.7 format-1 backups never carry EntrySha256; a downgraded format carrying partial or forged hashes is always rejected.
            if (contents.EntrySha256 is not null)
            {
                throw new InvalidDataException(
                    $"Backup archive uses downgraded format {contents.Format} with unexpected SHA-256 checksum entries and cannot be restored.");
            }

            if (allowLegacyUnverified)
            {
                return;
            }

            throw new LegacyBackupUnverifiedException(
                $"This is an older backup, not checksum-verified (format {contents.Format}). Confirm to restore it anyway. / Đây là bản sao lưu cũ, chưa được xác minh mã kiểm tra (định dạng {contents.Format}). Hãy xác nhận nếu bạn vẫn muốn khôi phục.");
        }

        if (contents.Format != BackupContents.CurrentFormatVersion)
        {
            throw new InvalidDataException(
                $"Backup archive uses unsupported manifest format {contents.Format} (expected {BackupContents.CurrentFormatVersion} or legacy {BackupContents.LegacyFormatVersion}).");
        }

        if (contents.EntrySha256 is null || contents.EntrySha256.Count == 0)
        {
            if (zip.Entries.Any(e => !string.IsNullOrEmpty(e.Name) && !e.FullName.Equals(BackupContentsEntryName, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidDataException($"Backup manifest format {contents.Format} is missing required SHA-256 checksums.");
            }

            return;
        }

        var entriesByName = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name) || entry.FullName.Equals(BackupContentsEntryName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!entriesByName.TryAdd(entry.FullName, entry))
            {
                throw new InvalidDataException($"Backup archive contains duplicate entry '{entry.FullName}'.");
            }
        }

        var expectedByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (entryName, expectedHex) in contents.EntrySha256)
        {
            if (!expectedByName.TryAdd(entryName, expectedHex))
            {
                throw new InvalidDataException($"Backup manifest contains duplicate checksum entry '{entryName}'.");
            }
        }

        foreach (var (entryName, expectedHex) in expectedByName)
        {
            if (string.IsNullOrWhiteSpace(entryName))
            {
                throw new InvalidDataException("Backup manifest contains an empty checksum entry name.");
            }

            if (!entriesByName.TryGetValue(entryName, out var entry))
            {
                throw new InvalidDataException($"Backup integrity check failed: missing entry '{entryName}'.");
            }

            if (string.IsNullOrWhiteSpace(expectedHex))
            {
                throw new InvalidDataException($"Backup integrity check failed: missing checksum for '{entryName}'.");
            }

            byte[] expectedBytes;
            try
            {
                expectedBytes = Convert.FromHexString(expectedHex.Trim());
            }
            catch (FormatException ex)
            {
                throw new InvalidDataException($"Backup integrity check failed: invalid checksum for '{entryName}'.", ex);
            }

            var actualBytes = Convert.FromHexString(ComputeEntrySha256Hex(entry));
            if (expectedBytes.Length != 32 || !CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes))
            {
                throw new InvalidDataException($"Backup integrity check failed: SHA-256 mismatch for '{entryName}'.");
            }
        }

        foreach (var entryName in entriesByName.Keys)
        {
            if (!expectedByName.ContainsKey(entryName))
            {
                throw new InvalidDataException($"Backup integrity check failed: unhashed entry '{entryName}' in format {contents.Format} archive.");
            }
        }
    }

    internal static void EnsureNoReparsePointAlongPath(string rootDirectory, string targetPath)
    {
        var fullRoot = Path.GetFullPath(rootDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var fullTarget = Path.GetFullPath(targetPath);
        RejectLeafReparsePoint(fullRoot, "root directory");
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!fullTarget.StartsWith(fullRoot + Path.DirectorySeparatorChar, comparison))
        {
            if (!string.Equals(fullTarget, fullRoot, comparison))
            {
                throw new InvalidDataException($"Refusing to extract archive entry outside '{fullRoot}'.");
            }

            return;
        }

        var relative = Path.GetRelativePath(fullRoot, fullTarget);
        if (relative.StartsWith("..", StringComparison.Ordinal)
            || Path.IsPathRooted(relative)
            || relative.Contains(':'))
        {
            throw new InvalidDataException($"Refusing to extract archive entry outside '{fullRoot}'.");
        }

        var current = fullRoot;
        foreach (var segment in relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            RejectLeafReparsePoint(current, "path");
        }
    }

    private static void RejectLeafReparsePoint(string path, string description)
    {
        var fileInfo = new FileInfo(path);
        var dirInfo = new DirectoryInfo(path);
        var attrs = fileInfo.Attributes;
        if (attrs == (FileAttributes)(-1))
        {
            if (fileInfo.LinkTarget is not null || dirInfo.LinkTarget is not null)
            {
                throw new InvalidDataException($"Refusing to access symlink or reparse point {description} '{path}'.");
            }

            return;
        }

        if ((attrs & FileAttributes.ReparsePoint) != 0
            || fileInfo.LinkTarget is not null
            || dirInfo.LinkTarget is not null)
        {
            throw new InvalidDataException($"Refusing to access symlink or reparse point {description} '{path}'.");
        }
    }

    private static string ComputeKeyFingerprint(ReadOnlySpan<byte> key)
    {
        var prefix = "hnmo-backup-key-fp-v1|"u8;
        var input = new byte[prefix.Length + key.Length];
        prefix.CopyTo(input);
        key.CopyTo(input.AsSpan(prefix.Length));
        try
        {
            return Convert.ToHexStringLower(SHA256.HashData(input));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(input);
        }
    }

    private static BackupInfo InspectBackupFileInfo(FileInfo file, byte[]? encryptionKey)
    {
        var created = FormatSydneyTime(new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero));
        var fullPath = Path.GetFullPath(file.FullName);
        if (file.Name.Contains(':'))
        {
            return new BackupInfo(file.Name, file.Length, created, HasDatabaseDump: false, Databases: null, IsEncrypted: false, HasChecksums: false, IsLegacyFormat: false);
        }

        try
        {
            RejectLeafReparsePoint(fullPath, "backup archive");
        }
        catch (InvalidDataException)
        {
            return new BackupInfo(file.Name, file.Length, created, HasDatabaseDump: false, Databases: null, IsEncrypted: false, HasChecksums: false, IsLegacyFormat: false);
        }

        var isEncrypted = BackupCrypto.IsEncryptedFile(fullPath);
        byte[]? resolvedKey = null;
        var keyFingerprint = string.Empty;
        if (isEncrypted)
        {
            try
            {
                resolvedKey = encryptionKey is not null ? (byte[])encryptionKey.Clone() : BackupCrypto.TryResolveKey();
            }
            catch (InvalidOperationException)
            {
                return new BackupInfo(file.Name, file.Length, created, HasDatabaseDump: false, Databases: null, IsEncrypted: true, HasChecksums: false, IsLegacyFormat: false);
            }

            if (resolvedKey is null)
            {
                return new BackupInfo(file.Name, file.Length, created, HasDatabaseDump: false, Databases: null, IsEncrypted: true, HasChecksums: false, IsLegacyFormat: false);
            }

            keyFingerprint = ComputeKeyFingerprint(resolvedKey);
        }

        if (BackupDumpCache.TryGetValue(fullPath, out var cached)
            && cached.Length == file.Length
            && cached.LastWriteTicks == file.LastWriteTimeUtc.Ticks
            && string.Equals(cached.KeyFingerprint, keyFingerprint, StringComparison.Ordinal))
        {
            if (resolvedKey is not null)
            {
                CryptographicOperations.ZeroMemory(resolvedKey);
            }

            return cached.Info;
        }

        try
        {
            using var zip = OpenBackupArchive(fullPath, out _, resolvedKey ?? encryptionKey);
            var hasDump = zip.Entries.Any(e => e.FullName.Equals("database.sql", StringComparison.OrdinalIgnoreCase));
            var contents = ReadBackupContents(zip);
            var isLegacy = contents is null || (contents.Format == BackupContents.LegacyFormatVersion && contents.EntrySha256 is null);
            var hasChecksums = contents is { Format: BackupContents.CurrentFormatVersion, EntrySha256: { Count: > 0 } entryChecksums }
                && AllArchiveEntriesCovered(zip, entryChecksums);
            var result = new BackupInfo(
                file.Name,
                file.Length,
                created,
                hasDump,
                contents?.Databases,
                IsEncrypted: isEncrypted,
                HasChecksums: hasChecksums,
                IsLegacyFormat: isLegacy,
                SeparateSeasonSix: ReadSeparateSeasonSix(zip, contents));
            BackupDumpCache[fullPath] = new CachedBackupInfo(file.Length, file.LastWriteTimeUtc.Ticks, keyFingerprint, result);
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or JsonException or CryptographicException)
        {
            return new BackupInfo(file.Name, file.Length, created, HasDatabaseDump: false, Databases: null, IsEncrypted: isEncrypted, HasChecksums: false, IsLegacyFormat: false);
        }
        finally
        {
            if (resolvedKey is not null)
            {
                CryptographicOperations.ZeroMemory(resolvedKey);
            }
        }
    }

    private static bool AllArchiveEntriesCovered(ZipArchive zip, IReadOnlyDictionary<string, string> entryChecksums)
    {
        var hashedNames = new HashSet<string>(entryChecksums.Keys, StringComparer.OrdinalIgnoreCase);
        var seenEntries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name) || entry.FullName.Equals(BackupContentsEntryName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!seenEntries.Add(entry.FullName) || !hashedNames.Contains(entry.FullName))
            {
                return false;
            }
        }

        return true;
    }

    private static ZipArchive OpenBackupArchive(string zipPath, out bool isEncrypted, byte[]? encryptionKey)
    {
        if (!BackupCrypto.IsEncryptedFile(zipPath))
        {
            isEncrypted = false;
            return ZipFile.OpenRead(zipPath);
        }

        isEncrypted = true;
        var key = encryptionKey is not null
            ? (byte[])encryptionKey.Clone()
            : (BackupCrypto.TryResolveKey()
                ?? throw new InvalidOperationException(
                    $"Backup archive '{Path.GetFileName(zipPath)}' is encrypted, but no external backup key is configured ({BackupCrypto.KeyEnvironmentVariableName} or machine key file)."));
        byte[]? envelope = null;
        byte[]? decrypted = null;
        try
        {
            envelope = File.ReadAllBytes(zipPath);
            decrypted = BackupCrypto.Decrypt(envelope, key, BackupCrypto.BackupZipContext);
            var memory = new ZeroingMemoryStream(decrypted);
            decrypted = null;
            try
            {
                return new ZipArchive(memory, ZipArchiveMode.Read, leaveOpen: false);
            }
            catch
            {
                memory.Dispose();
                throw;
            }
        }
        finally
        {
            if (envelope is not null)
            {
                CryptographicOperations.ZeroMemory(envelope);
            }

            if (decrypted is not null)
            {
                CryptographicOperations.ZeroMemory(decrypted);
            }

            CryptographicOperations.ZeroMemory(key);
        }
    }

    private sealed class ZeroingMemoryStream(byte[] buffer) : MemoryStream(buffer, writable: false)
    {
        private byte[]? _buffer = buffer;

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (this._buffer is { } buf)
            {
                CryptographicOperations.ZeroMemory(buf);
                this._buffer = null;
            }
        }
    }

    private sealed record CachedBackupInfo(long Length, long LastWriteTicks, string KeyFingerprint, BackupInfo Info);

    private static readonly ConcurrentDictionary<string, CachedBackupInfo> BackupDumpCache = new(PathComparer);

    private static readonly ConcurrentDictionary<string, (string Identity, BackupKind Kind)> KindCache = new(PathComparer);

    private readonly record struct BackupKind(bool IsManual, bool HasPlayerData);
}

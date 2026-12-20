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
using System.Text.Json;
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

    /// <summary>
    /// Creates a backup <c>.zip</c> in <c>save/backups</c> containing <c>save/</c> JSON/settings files
    /// and an optional SQL database dump.
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="databaseDumpSqlPath">Optional path to a <c>pg_dump</c> SQL file.</param>
    /// <param name="utcNow">Optional UTC timestamp override for tests.</param>
    /// <returns>The created backup info.</returns>
    public static BackupInfo CreateBackupZip(string saveDirectory, string? databaseDumpSqlPath = null, DateTimeOffset? utcNow = null)
    {
        var fullSaveDir = Path.GetFullPath(saveDirectory);
        var backupsDir = Path.Combine(fullSaveDir, "backups");
        Directory.CreateDirectory(backupsDir);
        var fileName = CreateBackupFileName(utcNow);
        var zipPath = Path.Combine(backupsDir, fileName);
        var tempZip = $"{zipPath}.{Guid.NewGuid().ToString("N")[..8]}.tmp";
        try
        {
            IReadOnlyList<string> databases = [];
            using (var zip = ZipFile.Open(tempZip, ZipArchiveMode.Create))
            {
                if (Directory.Exists(fullSaveDir))
                {
                    foreach (var file in Directory.EnumerateFiles(fullSaveDir, "*", SearchOption.AllDirectories))
                    {
                        var rel = Path.GetRelativePath(fullSaveDir, file).Replace('\\', '/');
                        if (IsLeftOutOfBackup(rel, fullSaveDir))
                        {
                            continue;
                        }

                        zip.CreateEntryFromFile(file, $"save/{rel}", CompressionLevel.Optimal);
                    }
                }

                if (!string.IsNullOrWhiteSpace(databaseDumpSqlPath) && File.Exists(databaseDumpSqlPath))
                {
                    zip.CreateEntryFromFile(databaseDumpSqlPath, "database.sql", CompressionLevel.Optimal);
                    databases = ReadDumpDatabases(databaseDumpSqlPath);
                }

                // i273: which realm databases the backup holds, read by the backup list without opening database.sql.
                var contents = zip.CreateEntry(BackupContentsEntryName, CompressionLevel.Optimal);
                using (var stream = contents.Open())
                {
                    JsonSerializer.Serialize(stream, new BackupContents(1, databases));
                }
            }

            var (finalFileName, finalZipPath) = MoveTempBackupToUniqueDestination(tempZip, backupsDir, fileName);
            var info = new FileInfo(finalZipPath);
            var hasDatabaseDump = !string.IsNullOrWhiteSpace(databaseDumpSqlPath) && File.Exists(databaseDumpSqlPath);
            BackupDumpCache[Path.GetFullPath(finalZipPath)] = (info.Length, info.LastWriteTimeUtc.Ticks, hasDatabaseDump);
            return new BackupInfo(finalFileName, info.Length, FormatSydneyTime(utcNow ?? DateTimeOffset.UtcNow), hasDatabaseDump, databases);
        }
        finally
        {
            try
            {
                if (File.Exists(tempZip))
                {
                    File.Delete(tempZip);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// Whether a file of the <c>save/</c> folder stays out of a backup (and is never written back by a restore): the
    /// backups themselves, the logs, the database files (the backup holds a dump instead), pre-restore crash snapshots
    /// (<c>restore-snapshots/</c>), the updater's downloads and helper (<c>updates/</c>), the per-host client-update cache
    /// and unencrypted signing key (<c>client-update/</c>), the launcher's host secret, process ids, lock files (a restore
    /// over a held one stopped half-way) and unfinished files. The admin panel's key ring (<see cref="DataProtectionKeyFolder.RelativePath"/>) is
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
            || rel.Equals(HostSetupTokenFileName, StringComparison.OrdinalIgnoreCase)
            || rel.Equals(PairedDevicesFileName, StringComparison.OrdinalIgnoreCase)
            || rel.EndsWith(".pid", StringComparison.OrdinalIgnoreCase)
            || rel.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)
            || rel.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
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
            var fullPath = Path.GetFullPath(zipPath);
            var info = new FileInfo(fullPath);
            if (!info.Exists)
            {
                return false;
            }

            var ticks = info.LastWriteTimeUtc.Ticks;
            if (BackupDumpCache.TryGetValue(fullPath, out var cached)
                && cached.Length == info.Length
                && cached.LastWriteTicks == ticks)
            {
                return cached.HasDump;
            }

            using var zip = ZipFile.OpenRead(fullPath);
            var hasDump = zip.Entries.Any(e => e.FullName.Equals("database.sql", StringComparison.OrdinalIgnoreCase));
            BackupDumpCache[fullPath] = (info.Length, ticks, hasDump);
            return hasDump;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>
    /// Lists backup archives in <c>save/backups</c>, newest first.
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <returns>The list of backups.</returns>
    public static IReadOnlyList<BackupInfo> ListBackups(string saveDirectory)
    {
        var backupsDir = Path.Combine(saveDirectory, "backups");
        if (!Directory.Exists(backupsDir))
        {
            return Array.Empty<BackupInfo>();
        }

        return Directory.GetFiles(backupsDir, "*.zip", SearchOption.TopDirectoryOnly)
            .Select(path => new FileInfo(path))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Select(f => new BackupInfo(
                f.Name,
                f.Length,
                FormatSydneyTime(new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero)),
                BackupHasDatabaseDump(f.FullName),
                ReadBackupDatabases(f.FullName)))
            .ToArray();
    }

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
            using var zip = ZipFile.OpenRead(zipPath);
            var entry = zip.GetEntry(BackupContentsEntryName);
            if (entry is null || entry.Length > 64 * 1024)
            {
                return null;
            }

            using var stream = entry.Open();
            return JsonSerializer.Deserialize<BackupContents>(stream)?.Databases;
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
    public static BackupOrigin InspectBackupOrigin(string saveDirectory, string backupFileName)
    {
        var zipPath = BackupPath(saveDirectory, backupFileName);
        using var zip = ZipFile.OpenRead(zipPath);
        return OriginOf(saveDirectory, zip);
    }

    /// <summary>
    /// Restores <c>save/</c> files from a backup archive and returns the path to an extracted
    /// <c>database.sql</c> file if one was included. The admin panel's key ring (<c>save/keys/data-protection</c>) comes
    /// back with the other files, before the server is started again. A backup from another HNMO folder
    /// (<see cref="InspectBackupOrigin"/>) needs the host's choice of install id; every restore writes a line to
    /// <see cref="RestoreLogRelativePath"/>.
    /// </summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="backupFileName">The backup archive file name inside <c>save/backups</c>.</param>
    /// <param name="installId">The host's choice for a backup from another folder; ignored for one of this folder.</param>
    /// <returns>Path to extracted <c>database.sql</c>, or <c>null</c> if none.</returns>
    /// <exception cref="InstallIdChoiceRequiredException">The backup comes from another folder and no choice was given.</exception>
    public static string? RestoreBackupZip(string saveDirectory, string backupFileName, InstallIdChoice installId = InstallIdChoice.NotGiven)
    {
        var fullSaveDir = Path.GetFullPath(saveDirectory);
        var zipPath = BackupPath(fullSaveDir, backupFileName);
        using var zip = ZipFile.OpenRead(zipPath);
        var dbEntry = RestoreBackupFilesCore(fullSaveDir, backupFileName, installId, zip);
        if (dbEntry is null)
        {
            return null;
        }

        var restoredSqlPath = Path.Combine(fullSaveDir, "restore-database.sql");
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
    public static async Task<bool> RestoreBackupFilesAndStreamSqlAsync(
        string saveDirectory,
        string backupFileName,
        InstallIdChoice installId = InstallIdChoice.NotGiven,
        Func<Func<Stream>, Task>? onOpenDatabaseSql = null,
        string? externalSnapshotRunDirectory = null)
    {
        var fullSaveDir = Path.GetFullPath(saveDirectory);
        var zipPath = BackupPath(fullSaveDir, backupFileName);
        IDisposable? localRestoreLease = null;
        var enteredRestoreLease = false;
        if (!CurrentFlowHoldsRestoreLease.Value)
        {
            if (!TryBeginRestore(out localRestoreLease))
            {
                throw new InvalidOperationException("Cannot restore while another backup or restore operation is in progress.");
            }

            enteredRestoreLease = true;
        }

        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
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
                var dbEntry = RestoreBackupFilesCore(fullSaveDir, backupFileName, installId, zip);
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
        finally
        {
            if (enteredRestoreLease)
            {
                localRestoreLease?.Dispose();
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
        using var zip = ZipFile.OpenRead(zipPath);
        return zip.Entries.Any(e => e.FullName.Equals("database.sql", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Runs a read-only pass over <c>database.sql</c> inside a backup archive before any files or DBs are mutated.</summary>
    /// <param name="saveDirectory">The <c>save/</c> directory.</param>
    /// <param name="backupFileName">The backup archive file name.</param>
    /// <param name="inspectAsync">Async inspector accepting a freshly opened read stream for <c>database.sql</c>.</param>
    /// <returns><c>true</c> if <c>database.sql</c> was present and inspected.</returns>
    public static async Task<bool> InspectBackupDatabaseSqlAsync(string saveDirectory, string backupFileName, Func<Func<Stream>, Task> inspectAsync)
    {
        var fullSaveDir = Path.GetFullPath(saveDirectory);
        var zipPath = BackupPath(fullSaveDir, backupFileName);
        using var zip = ZipFile.OpenRead(zipPath);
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
        WriteWhole(manifestPath, bytes);
        restrictFile?.Invoke(manifestPath);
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
        ZipArchive zip)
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

            if (IdentityFileNames.Contains(rel, PathComparer))
            {
                // Written last, below, together (or not at all when the host keeps this folder's identity).
                continue;
            }

            var dest = Path.Combine(fullSaveDir, rel);
            var dir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            entry.ExtractToFile(dest, overwrite: true);
        }

        if (takeIdentity && origin.BackupHasInstallId)
        {
            // The identity pair goes last, each file whole (temporary file, flushed, renamed): the hub state first, then the
            // install id, which makes the folder the backup's server. A backup without a valid install id brings neither:
            // its hub state would belong to no known server.
            if (identity.TryGetValue(HubFolderLimits.StateFileName, out var hubState))
            {
                WriteWhole(Path.Combine(fullSaveDir, HubFolderLimits.StateFileName), ReadAll(hubState));
            }

            if (identity.TryGetValue(FolderIdentity.InstallIdFileName, out var installIdEntry)
                && System.Text.Encoding.UTF8.GetString(ReadAll(installIdEntry)).Trim() is var id
                && FolderIdentity.IsInstallId(id))
            {
                WriteWhole(Path.Combine(fullSaveDir, FolderIdentity.InstallIdFileName), System.Text.Encoding.UTF8.GetBytes(id));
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
    /// Enforces daily/weekly/monthly retention across <c>save/backups/*.zip</c> (keeping the newest backup per
    /// calendar day, ISO week, and month up to the configured limits) and returns the remaining total size.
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

        var files = Directory.GetFiles(backupsDir, "*.zip", SearchOption.TopDirectoryOnly)
            .Select(p => new FileInfo(p))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .ToList();
        if (files.Count == 0)
        {
            return new BackupRetentionSummary(0, 0, 0);
        }

        var tz = GetSydneyTimeZone();
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenDays = new HashSet<DateOnly>();
        var seenWeeks = new HashSet<(int Year, int Week)>();
        var seenMonths = new HashSet<(int Year, int Month)>();
        var keptDays = 0;
        var keptWeeks = 0;
        var keptMonths = 0;

        foreach (var file in files)
        {
            var local = TimeZoneInfo.ConvertTime(new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero), tz).DateTime;
            var day = DateOnly.FromDateTime(local);
            var week = (System.Globalization.ISOWeek.GetYear(local), System.Globalization.ISOWeek.GetWeekOfYear(local));
            var month = (local.Year, local.Month);

            var isNewDay = seenDays.Add(day);
            var isNewWeek = seenWeeks.Add(week);
            var isNewMonth = seenMonths.Add(month);

            var selected = false;
            if (isNewDay && keptDays < Math.Max(1, keepDaily))
            {
                keptDays++;
                selected = true;
            }

            if (isNewWeek && keptWeeks < keepWeekly)
            {
                keptWeeks++;
                selected = true;
            }

            if (isNewMonth && keptMonths < keepMonthly)
            {
                keptMonths++;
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
    public static DiskUsageReport GetDiskUsage(string saveDirectory, int lowDiskWarningMb = 2048)
    {
        var fullSave = Path.GetFullPath(saveDirectory);
        var root = Path.GetPathRoot(fullSave) ?? fullSave;
        long totalDrive = 0;
        long freeDrive = 0;
        try
        {
            var drive = new DriveInfo(root);
            if (drive.IsReady)
            {
                totalDrive = drive.TotalSize;
                freeDrive = drive.AvailableFreeSpace;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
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

    private static long SumDirectoryBytes(string path)
    {
        if (!Directory.Exists(path))
        {
            return 0;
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
        catch (IOException)
        {
        }

        return sum;
    }

    private static TimeZoneInfo GetSydneyTimeZone() => HnmoTime.ResolveZone(null);

    private static string BackupPath(string saveDirectory, string backupFileName)
    {
        if (string.IsNullOrWhiteSpace(backupFileName)
            || backupFileName.Contains('/')
            || backupFileName.Contains('\\')
            || backupFileName.Contains("..", StringComparison.Ordinal))
        {
            throw new ArgumentException("Invalid backup file name.", nameof(backupFileName));
        }

        var zipPath = Path.Combine(saveDirectory, "backups", backupFileName);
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

        var dest = Path.GetFullPath(Path.Combine(fullSaveDir, entry.FullName["save/".Length..]));
        if (!dest.StartsWith(fullSaveDir + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            return null;
        }

        return Path.GetRelativePath(fullSaveDir, dest).Replace(Path.DirectorySeparatorChar, '/');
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

    /// <summary>Writes a file whole: a temporary file beside it, flushed to the disk, then renamed over it.</summary>
    private static void WriteWhole(string path, byte[] bytes)
    {
        var temporary = path + ".restoring.tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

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

    private static (string FileName, string FullPath) MoveTempBackupToUniqueDestination(string tempZip, string backupsDir, string baseFileName)
    {
        var stem = Path.GetFileNameWithoutExtension(baseFileName);
        var ext = Path.GetExtension(baseFileName);
        var candidateName = baseFileName;
        var candidatePath = Path.Combine(backupsDir, candidateName);
        for (var attempt = 0; attempt < 100; attempt++)
        {
            try
            {
                File.Move(tempZip, candidatePath, overwrite: false);
                return (candidateName, candidatePath);
            }
            catch (IOException) when (File.Exists(candidatePath))
            {
                var suffix = attempt == 0 ? Guid.NewGuid().ToString("N")[..6] : $"{attempt + 1}-{Guid.NewGuid().ToString("N")[..4]}";
                candidateName = $"{stem}-{suffix}{ext}";
                candidatePath = Path.Combine(backupsDir, candidateName);
            }
        }

        throw new IOException("Could not allocate a unique backup archive file name.");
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

    private static readonly ConcurrentDictionary<string, (long Length, long LastWriteTicks, bool HasDump)> BackupDumpCache = new(PathComparer);
}

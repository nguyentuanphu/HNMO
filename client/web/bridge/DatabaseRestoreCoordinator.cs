// <copyright file="DatabaseRestoreCoordinator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

namespace HNMO.Web;

/// <summary>
/// Multi-database PostgreSQL dump, allowlist validation, streaming restore, and atomic snapshot/rollback helpers
/// shared across the launcher and server PostgreSQL integration tests.
/// </summary>
internal static class DatabaseRestoreCoordinator
{
    public const string MainDatabaseName = HnmoSeasonInstance.DefaultDatabaseName;

    private static readonly HashSet<string> AllowedDatabaseNames = BuildAllowedDatabaseNames(MainDatabaseName);

    private static HashSet<string> BuildAllowedDatabaseNames(string? baseDatabaseName)
    {
        var baseName = HnmoSeasonInstance.NormalizeBaseDatabaseName(baseDatabaseName);
        var set = new HashSet<string>(HnmoSeasonInstance.AllHostDatabaseNames(baseName), StringComparer.Ordinal);
        if (string.Equals(baseName, MainDatabaseName, StringComparison.Ordinal))
        {
            set.Add("classic");
        }

        return set;
    }

    private static bool IsSafeIdentifierSyntax(string name)
        => !string.IsNullOrEmpty(name)
           && name.Length <= 63
           && (char.IsLetter(name[0]) || name[0] == '_')
           && name.All(c => char.IsLetterOrDigit(c) || c == '_');

    private enum LineScanState
    {
        CheckingPrefix,
        BufferingMarker,
        Passthrough,
    }

    public static bool IsSafeDatabaseIdentifier(string name, string? baseDatabaseName = null)
        => IsSafeIdentifierSyntax(name)
           && (baseDatabaseName is null
               ? AllowedDatabaseNames.Contains(name)
               : BuildAllowedDatabaseNames(baseDatabaseName).Contains(name));

    public sealed record BackupDatabaseNameMismatch(
        string BackupDatabaseName,
        string ConfiguredDatabaseName,
        string CombinedMessage);

    public static async Task<BackupDatabaseNameMismatch?> CheckBackupDatabaseNameMismatchAsync(
        string saveDir,
        string fileName,
        string? configuredBaseDatabaseName,
        CancellationToken cancellationToken)
    {
        var configuredBase = string.IsNullOrWhiteSpace(configuredBaseDatabaseName)
            ? MainDatabaseName
            : configuredBaseDatabaseName.Trim();
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            configuredBase,
            $"{configuredBase}_s6",
            $"{configuredBase}_s9",
            $"{configuredBase}_arena",
            $"{configuredBase}_classic",
        };
        if (string.Equals(configuredBase, MainDatabaseName, StringComparison.Ordinal))
        {
            allowed.Add("classic");
        }

        var zipPath = Path.Combine(saveDir, "backups", fileName);
        var databases = ControlOperations.ReadBackupDatabases(zipPath);
        if ((databases is null
                || databases.Count == 0
                || (databases.Count == 1 && string.Equals(databases[0], MainDatabaseName, StringComparison.Ordinal)))
            && ControlOperations.BackupArchiveContainsDatabaseSql(saveDir, fileName))
        {
            var found = new List<string>();
            try
            {
                await ControlOperations.InspectBackupDatabaseSqlAsync(
                    saveDir,
                    fileName,
                    async openStream =>
                    {
                        using var stream = openStream();
                        await ScanStreamBySectionAsync(
                            stream,
                            db =>
                            {
                                found.Add(db);
                                return ValueTask.CompletedTask;
                            },
                            _ => ValueTask.CompletedTask,
                            (_, _) => ValueTask.CompletedTask,
                            cancellationToken).ConfigureAwait(false);
                    },
                    encryptionKey: null,
                    allowLegacyUnverified: true).ConfigureAwait(false);
                databases = found;
            }
            catch (Exception ex) when (ex is InvalidDataException or System.Security.Cryptography.CryptographicException)
            {
                // Encrypted legacy archive without readable sections: let normal restore path handle key/validation.
                return null;
            }
        }

        if (databases is null || databases.Count == 0)
        {
            return null;
        }

        var looksLikeHnmoBackup = databases.Any(db =>
            string.Equals(db, MainDatabaseName, StringComparison.Ordinal)
            || string.Equals(db, "classic", StringComparison.Ordinal)
            || db.EndsWith("_s6", StringComparison.Ordinal)
            || db.EndsWith("_s9", StringComparison.Ordinal)
            || db.EndsWith("_arena", StringComparison.Ordinal)
            || db.EndsWith("_classic", StringComparison.Ordinal));
        if (!looksLikeHnmoBackup)
        {
            return null;
        }

        var mismatched = databases.Where(db => !allowed.Contains(db)).ToList();
        if (mismatched.Count == 0)
        {
            return null;
        }

        var backupBase = InferBaseDatabaseName(databases, mismatched[0]);
        var combined =
            $"This backup uses database name '{backupBase}', while this server is configured with DatabaseName '{configuredBase}'. " +
            $"Set DatabaseName to '{backupBase}' or restore a backup created for '{configuredBase}'. / " +
            $"Bản sao lưu này dùng tên cơ sở dữ liệu '{backupBase}', trong khi server đang cấu hình DatabaseName '{configuredBase}'. " +
            $"Hãy đặt DatabaseName thành '{backupBase}' hoặc khôi phục bản sao lưu của '{configuredBase}'.";
        return new BackupDatabaseNameMismatch(backupBase, configuredBase, combined);
    }

    private static readonly string[] SeasonDatabaseSuffixes = ["_s6", "_s9", "_arena", "_classic"];

    private static string InferBaseDatabaseName(IReadOnlyList<string> databases, string fallbackDb)
    {
        var hasDefaultHnmoPrefix = databases.Any(db =>
            string.Equals(db, MainDatabaseName, StringComparison.Ordinal)
            || db.StartsWith(MainDatabaseName + "_", StringComparison.Ordinal));
        foreach (var db in databases)
        {
            if (string.Equals(db, "classic", StringComparison.Ordinal)
                && (hasDefaultHnmoPrefix || databases.Count == 1))
            {
                return MainDatabaseName;
            }

            if (!SeasonDatabaseSuffixes.Any(suffix => db.EndsWith(suffix, StringComparison.Ordinal)))
            {
                return db;
            }
        }

        foreach (var suffix in SeasonDatabaseSuffixes)
        {
            if (fallbackDb.EndsWith(suffix, StringComparison.Ordinal) && fallbackDb.Length > suffix.Length)
            {
                return fallbackDb[..^suffix.Length];
            }
        }

        return fallbackDb;
    }

    /// <summary>
    /// Builds a validated mapping from backup dump section database names to the configured host database names.
    /// When <paramref name="allowRemap"/> is <see langword="false"/>, only databases already in the configured host's
    /// allowlist are accepted (preserving the 1.0.9 mismatch guard). When <see langword="true"/>, a backup from another
    /// single HNMO database family (e.g., <c>hnmo</c> + <c>hnmo_s6</c>/<c>_s9</c>/<c>_arena</c>/<c>_classic</c> or a
    /// custom base name) is mapped onto the configured host's <c>shared</c> + season databases without collisions.
    /// </summary>
    /// <param name="sourceDatabases">Section database names discovered in the backup dump.</param>
    /// <param name="configuredBaseDatabaseName">Target host base database name.</param>
    /// <param name="allowRemap">Whether cross-name remapping is permitted.</param>
    /// <returns>Ordered dictionary mapping each source section name to its target database name.</returns>
    public static IReadOnlyDictionary<string, string> BuildCrossDatabaseRestoreMap(
        IReadOnlyList<string> sourceDatabases,
        string? configuredBaseDatabaseName,
        bool allowRemap)
    {
        ArgumentNullException.ThrowIfNull(sourceDatabases);
        if (sourceDatabases.Count == 0)
        {
            throw new InvalidDataException("Backup dump contains no database sections.");
        }

        var targetBase = HnmoSeasonInstance.NormalizeBaseDatabaseName(configuredBaseDatabaseName);
        if (!IsSafeIdentifierSyntax(targetBase))
        {
            throw new InvalidDataException($"Configured database name '{targetBase}' is not a valid PostgreSQL identifier.");
        }

        var targetAllowed = BuildAllowedDatabaseNames(targetBase);
        var seenSources = new HashSet<string>(StringComparer.Ordinal);
        foreach (var db in sourceDatabases)
        {
            if (!IsSafeIdentifierSyntax(db))
            {
                throw new InvalidDataException($"Database identifier '{db}' is not a valid PostgreSQL identifier.");
            }

            if (!seenSources.Add(db))
            {
                throw new InvalidDataException($"Duplicate database dump section for '{db}'.");
            }
        }

        if (sourceDatabases.All(targetAllowed.Contains))
        {
            return sourceDatabases.ToDictionary(db => db, db => db, StringComparer.Ordinal);
        }

        if (!allowRemap)
        {
            var firstDisallowed = sourceDatabases.First(db => !targetAllowed.Contains(db));
            throw new InvalidDataException($"Database identifier '{firstDisallowed}' is not in the HNMO allowlist.");
        }

        var backupBase = InferBaseDatabaseName(sourceDatabases, sourceDatabases[0]);
        if (!IsSafeIdentifierSyntax(backupBase))
        {
            throw new InvalidDataException($"Backup base database name '{backupBase}' is not a valid PostgreSQL identifier.");
        }

        var sourceAllowed = BuildAllowedDatabaseNames(backupBase);
        var map = new Dictionary<string, string>(sourceDatabases.Count, StringComparer.Ordinal);
        var usedTargets = new HashSet<string>(StringComparer.Ordinal);

        foreach (var sourceDb in sourceDatabases)
        {
            if (!sourceAllowed.Contains(sourceDb))
            {
                throw new InvalidDataException(
                    $"Cannot remap database '{sourceDb}': backup sections do not belong to a single HNMO database family ('{backupBase}').");
            }

            string targetDb;
            if (string.Equals(sourceDb, backupBase, StringComparison.Ordinal))
            {
                targetDb = targetBase;
            }
            else if (string.Equals(sourceDb, "classic", StringComparison.Ordinal)
                && string.Equals(backupBase, MainDatabaseName, StringComparison.Ordinal))
            {
                targetDb = string.Equals(targetBase, MainDatabaseName, StringComparison.Ordinal)
                    ? "classic"
                    : $"{targetBase}_classic";
            }
            else
            {
                var matchedSuffix = SeasonDatabaseSuffixes.FirstOrDefault(
                    suffix => string.Equals(sourceDb, $"{backupBase}{suffix}", StringComparison.Ordinal));
                if (matchedSuffix is null)
                {
                    throw new InvalidDataException($"Cannot map source database '{sourceDb}' to target base '{targetBase}'.");
                }

                targetDb = $"{targetBase}{matchedSuffix}";
            }

            if (!IsSafeDatabaseIdentifier(targetDb, targetBase))
            {
                throw new InvalidDataException($"Mapped target database identifier '{targetDb}' is not in the HNMO allowlist.");
            }

            if (!usedTargets.Add(targetDb))
            {
                throw new InvalidDataException($"Multiple backup sections map to the same target database '{targetDb}'.");
            }

            map[sourceDb] = targetDb;
        }

        return map;
    }

    public static async Task<IReadOnlyList<string>> DiscoverHnmoDatabasesAsync(
        string psqlPath,
        int port,
        string password,
        CancellationToken cancellationToken,
        string host = "127.0.0.1",
        string username = "postgres",
        string? baseDatabaseName = null)
    {
        var mainDb = HnmoSeasonInstance.NormalizeBaseDatabaseName(baseDatabaseName);
        if (!File.Exists(psqlPath))
        {
            return [mainDb];
        }

        try
        {
            var list = await DiscoverExistingAllowlistedDatabasesAsync(psqlPath, port, password, cancellationToken, host, username, baseDatabaseName).ConfigureAwait(false);
            return list.Count > 0 ? list : [mainDb];
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            return [mainDb];
        }
    }

    public static async Task<IReadOnlyList<string>> DiscoverExistingAllowlistedDatabasesAsync(
        string psqlPath,
        int port,
        string password,
        CancellationToken cancellationToken,
        string host = "127.0.0.1",
        string username = "postgres",
        string? baseDatabaseName = null)
    {
        var mainDb = HnmoSeasonInstance.NormalizeBaseDatabaseName(baseDatabaseName);
        var allowed = BuildAllowedDatabaseNames(mainDb).Where(IsSafeIdentifierSyntax).ToList();
        var inList = string.Join(", ", allowed.Select(d => $"'{d.Replace("'", "''", StringComparison.Ordinal)}'"));
        var escapedMain = mainDb.Replace("'", "''", StringComparison.Ordinal);
        var raw = await RunPsqlAsync(
            psqlPath,
            port,
            password,
            "postgres",
            ["-v", "ON_ERROR_STOP=1", "-t", "-A", "-c", $"SELECT datname FROM pg_database WHERE datistemplate = false AND datname IN ({inList}) ORDER BY CASE WHEN datname = '{escapedMain}' THEN 0 ELSE 1 END, datname;"],
            cancellationToken,
            host,
            username).ConfigureAwait(false);
        return raw
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(name => IsSafeDatabaseIdentifier(name, baseDatabaseName))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    public static IReadOnlyList<(string Database, string Sql)>? SplitDatabaseDumpSections(string sqlContent, string? baseDatabaseName = null)
    {
        var sections = new List<(string Database, string Sql)>();
        var seenDatabases = new HashSet<string>(StringComparer.Ordinal);
        string? currentDb = null;
        var currentSql = new StringBuilder();
        using var reader = new StringReader(sqlContent);
        while (reader.ReadLine() is { } line)
        {
            if (TryHandleDumpMarkerLine(line, seenDatabases, ref currentDb, out var closedDb, baseDatabaseName))
            {
                if (closedDb is not null)
                {
                    sections.Add((closedDb, currentSql.ToString()));
                    currentSql.Clear();
                }

                continue;
            }

            if (currentDb is not null)
            {
                currentSql.AppendLine(line);
            }
        }

        if (currentDb is not null)
        {
            throw new InvalidDataException($"Unterminated database dump section '{currentDb}'.");
        }

        return sections.Count > 0 ? sections : null;
    }

    public static async Task<IReadOnlyList<string>?> InspectDumpSectionsAsync(
        Stream stream,
        CancellationToken cancellationToken,
        string? baseDatabaseName = null,
        bool allowCrossDatabaseMapping = false)
    {
        var targets = new List<string>();
        var seenDatabases = new HashSet<string>(StringComparer.Ordinal);
        string? currentDb = null;

        await ScanStreamBySectionAsync(
            stream,
            onBeginSection: db =>
            {
                if (currentDb is not null)
                {
                    throw new InvalidDataException($"Nested database dump header while inside '{currentDb}'.");
                }

                var isAllowed = allowCrossDatabaseMapping
                    ? IsSafeIdentifierSyntax(db)
                    : IsSafeDatabaseIdentifier(db, baseDatabaseName);
                if (!isAllowed)
                {
                    throw new InvalidDataException($"Database identifier '{db}' is not in the HNMO allowlist.");
                }

                if (!seenDatabases.Add(db))
                {
                    throw new InvalidDataException($"Duplicate database dump section for '{db}'.");
                }

                currentDb = db;
                targets.Add(db);
                return ValueTask.CompletedTask;
            },
            onEndSection: db =>
            {
                var isAllowed = allowCrossDatabaseMapping
                    ? IsSafeIdentifierSyntax(db)
                    : IsSafeDatabaseIdentifier(db, baseDatabaseName);
                if (currentDb is null || !isAllowed || !string.Equals(currentDb, db, StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"Mismatched database dump footer '{db}' (expected '{currentDb ?? "<none>"}').");
                }

                currentDb = null;
                return ValueTask.CompletedTask;
            },
            onSqlSlice: static (_, _) => ValueTask.CompletedTask,
            cancellationToken).ConfigureAwait(false);

        if (currentDb is not null)
        {
            throw new InvalidDataException($"Unterminated database dump section '{currentDb}'.");
        }

        if (targets.Count > 0 && allowCrossDatabaseMapping)
        {
            _ = BuildCrossDatabaseRestoreMap(targets, baseDatabaseName, allowRemap: true);
        }

        return targets.Count > 0 ? targets : null;
    }

    /// <summary>
    /// Checks the whole database part of a backup with <see cref="DatabaseDumpGuard"/>.
    /// </summary>
    /// <param name="stream">The database part of the backup.</param>
    /// <param name="isMultiSection">Whether it has one section for each database.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="InvalidDataException">The backup is refused.</exception>
    public static async Task CheckDumpAsync(Stream stream, bool isMultiSection, CancellationToken cancellationToken)
    {
        DatabaseDumpGuard? guard = null;
        if (isMultiSection)
        {
            await ScanStreamBySectionAsync(
                stream,
                onBeginSection: _ =>
                {
                    guard = new DatabaseDumpGuard();
                    return ValueTask.CompletedTask;
                },
                onEndSection: _ =>
                {
                    guard?.EndSection();
                    guard = null;
                    return ValueTask.CompletedTask;
                },
                onSqlSlice: (slice, _) =>
                {
                    guard?.Add(slice.Span);
                    return ValueTask.CompletedTask;
                },
                cancellationToken).ConfigureAwait(false);
            return;
        }

        guard = new DatabaseDumpGuard();
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            guard.Add(buffer.AsSpan(0, read));
        }

        guard.EndSection();
    }

    /// <summary>
    /// Estimates disk space needed for a restore (backup extraction, recovery snapshot, and new database)
    /// and returns a bilingual error message if free space is insufficient.
    /// </summary>
    public static (long RequiredBytes, long AvailableBytes, string? ErrorEn, string? ErrorVi) CheckRestoreDiskSpace(
        string fullSaveDir,
        string fileName,
        long? freeBytesOverride = null,
        bool hasDatabaseSql = true)
    {
        var backupPath = Path.Combine(fullSaveDir, "backups", fileName);
        var backupBytes = File.Exists(backupPath) ? new FileInfo(backupPath).Length : 0L;
        long uncompressedSqlBytes = 0L;
        var foundSqlEntry = false;
        if (hasDatabaseSql && File.Exists(backupPath))
        {
            try
            {
                using var zip = System.IO.Compression.ZipFile.OpenRead(backupPath);
                var sqlEntry = zip.Entries.FirstOrDefault(e => e.FullName.Equals("database.sql", StringComparison.OrdinalIgnoreCase));
                if (sqlEntry is not null && sqlEntry.Length > 0)
                {
                    uncompressedSqlBytes = sqlEntry.Length;
                    foundSqlEntry = true;
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // Encrypted or unreadable header: fall back to conservative multiplier below.
            }
        }

        var dbBytes = 0L;
        if (hasDatabaseSql)
        {
            var dbDir = Path.Combine(fullSaveDir, "database");
            if (Directory.Exists(dbDir))
            {
                try
                {
                    foreach (var file in Directory.EnumerateFiles(dbDir, "*", SearchOption.AllDirectories))
                    {
                        try
                        {
                            dbBytes += new FileInfo(file).Length;
                        }
                        catch (IOException)
                        {
                        }
                        catch (UnauthorizedAccessException)
                        {
                        }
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

        // Files-only restore skips database snapshot & SQL room.
        // Database restore counts recovery snapshot + uncompressed SQL/new database (with index/WAL headroom) + backup save files.
        long requiredBytes;
        if (!hasDatabaseSql)
        {
            requiredBytes = backupBytes;
        }
        else if (foundSqlEntry)
        {
            requiredBytes = dbBytes + (uncompressedSqlBytes * 2L) + backupBytes;
        }
        else
        {
            requiredBytes = dbBytes + (backupBytes * 4L);
        }
        long availableBytes;
        if (freeBytesOverride.HasValue)
        {
            availableBytes = freeBytesOverride.Value;
        }
        else
        {
            var fullPath = Path.GetFullPath(fullSaveDir);
            if (!DiskSpaceHelper.TryGetAvailableFreeBytes(fullPath, out availableBytes))
            {
                return (
                    requiredBytes,
                    -1L,
                    $"Could not measure free disk space for '{fullPath}'. Refusing to restore without knowing there is enough space. Nothing was changed.",
                    $"Không thể kiểm tra dung lượng ổ đĩa trống tại '{fullPath}'. Từ chối khôi phục khi chưa biết có đủ dung lượng trống hay không. Chưa có gì bị thay đổi.");
            }
        }

        if (requiredBytes > 0 && availableBytes < requiredBytes)
        {
            var needMb = Math.Max(1L, (requiredBytes + (1024L * 1024L) - 1) / (1024L * 1024L));
            var freeMb = availableBytes / (1024L * 1024L);
            return (
                requiredBytes,
                availableBytes,
                $"Not enough free disk space to restore safely (need about {needMb} MB for backup, recovery snapshot, and new database; {freeMb} MB free). Nothing was changed.",
                $"Không đủ dung lượng ổ đĩa trống để khôi phục an toàn (cần khoảng {needMb} MB cho bản sao lưu, ảnh chụp dự phòng và cơ sở dữ liệu mới; còn trống {freeMb} MB). Chưa có gì bị thay đổi.");
        }

        return (requiredBytes, availableBytes, null, null);
    }

    public static async Task<bool> ExecuteBackupRestoreAfterStopAsync(
        string fullSaveDir,
        string fileName,
        InstallIdChoice choice,
        bool hasDatabaseSql,
        string? psql,
        string? pgDump,
        Func<CancellationToken, Task>? ensureDatabaseRunningAsync,
        int databasePort,
        string databasePassword,
        Action<string>? restrictDirectory,
        Action<string>? restrictFile,
        Action<string?>? onActiveRunChanged,
        ILogger? logger,
        CancellationToken cancellationToken,
        string databaseHost = "127.0.0.1",
        string databaseUsername = "postgres",
        bool allowMissingRealms = false,
        bool allowLegacyUnverified = false,
        string? baseDatabaseName = null,
        bool allowDatabaseNameRemap = false)
    {
        var mainDb = HnmoSeasonInstance.NormalizeBaseDatabaseName(baseDatabaseName);
        var s6Db = HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.SeasonSix, mainDb, splitSeasonSix: true);
        var spaceCheck = CheckRestoreDiskSpace(fullSaveDir, fileName, hasDatabaseSql: hasDatabaseSql);
        if (spaceCheck.ErrorEn is not null)
        {
            throw new InvalidOperationException($"{spaceCheck.ErrorEn} / {spaceCheck.ErrorVi}");
        }

        var runDir = ControlOperations.CreateRestoreSnapshotRunDirectory(fullSaveDir, out var runId, restrictDirectory);
        onActiveRunChanged?.Invoke(runId);

        var liveMutationStarted = false;
        var restoreSucceeded = false;
        var rollbackSucceeded = false;
        try
        {
            ControlOperations.SnapshotLiveSaveFiles(fullSaveDir, runDir, restrictDirectory, restrictFile);

            IReadOnlyList<string> targets = [];
            IReadOnlyList<string> existingDbs = [];
            var toSnapshot = new List<string>();
            var snapshotPaths = new Dictionary<string, string>(StringComparer.Ordinal);
            var existingSet = new HashSet<string>(StringComparer.Ordinal);
            var isMultiSection = false;
            IReadOnlyDictionary<string, string>? databaseMap = null;

            if (hasDatabaseSql)
            {
                if (ensureDatabaseRunningAsync is not null)
                {
                    await ensureDatabaseRunningAsync(cancellationToken).ConfigureAwait(false);
                }

                if (string.IsNullOrWhiteSpace(psql) || string.IsNullOrWhiteSpace(pgDump))
                {
                    throw new InvalidOperationException("PostgreSQL tools (psql / pg_dump) are not available for database restore.");
                }

                IReadOnlyList<string>? sectionDatabases = null;
                await ControlOperations.InspectBackupDatabaseSqlAsync(
                    fullSaveDir,
                    fileName,
                    async open =>
                    {
                        await using var s = open();
                        sectionDatabases = await InspectDumpSectionsAsync(
                            s,
                            cancellationToken,
                            baseDatabaseName,
                            allowCrossDatabaseMapping: allowDatabaseNameRemap).ConfigureAwait(false);

                        // Read to its end before anything is changed: only what a dump of an HNMO database consists of.
                        await using var whole = open();
                        await CheckDumpAsync(whole, sectionDatabases is not null, cancellationToken).ConfigureAwait(false);
                    },
                    encryptionKey: null,
                    allowLegacyUnverified: allowLegacyUnverified).ConfigureAwait(false);
                isMultiSection = sectionDatabases is not null;
                databaseMap = sectionDatabases is not null
                    ? BuildCrossDatabaseRestoreMap(sectionDatabases, baseDatabaseName, allowDatabaseNameRemap)
                    : null;
                targets = databaseMap is not null
                    ? sectionDatabases!.Select(db => databaseMap[db]).Distinct(StringComparer.Ordinal).ToList()
                    : [mainDb];
                existingDbs = await DiscoverExistingAllowlistedDatabasesAsync(
                    psql,
                    databasePort,
                    databasePassword,
                    cancellationToken,
                    databaseHost,
                    databaseUsername,
                    baseDatabaseName).ConfigureAwait(false);
                existingSet = new HashSet<string>(existingDbs, StringComparer.Ordinal);
                toSnapshot = targets.Where(existingSet.Contains).Distinct(StringComparer.Ordinal).ToList();

                // i273: a backup without a realm database that this HNMO has would put the shared accounts and coins
                // (hnmo) back in time while that realm keeps today's characters. Refused before anything changes, unless
                // the host has seen the list and chose to restore anyway.
                // A backup from before Season 6.3 had its own database holds it in the shared one: it isn't missing. The
                // next start moves it into its own database again and sets the present one aside (GameLauncher.WorldDataMove).
                var holdsSeasonSix = targets.Contains(mainDb, StringComparer.Ordinal)
                    && ControlOperations.ReadBackupSeparateSeasonSix(Path.Combine(fullSaveDir, "backups", Path.GetFileName(fileName))) == false;
                var leftAsTheyAre = existingDbs
                    .Where(db => !targets.Contains(db, StringComparer.Ordinal) && !(holdsSeasonSix && db == s6Db))
                    .ToList();
                if (leftAsTheyAre.Count > 0 && !allowMissingRealms)
                {
                    throw new RestoreMissingRealmsException(leftAsTheyAre);
                }

                // Before the rescue copies, so that they hold the settled coins too.
                if (await HasOpenCoinChangesAsync(psql, databasePort, databasePassword, existingSet, cancellationToken, databaseHost, databaseUsername, mainDb).ConfigureAwait(false)
                    && await OpenCoinChanges.SettleAsync(databaseHost, databasePort, databaseUsername, databasePassword, existingSet, cancellationToken, mainDb).ConfigureAwait(false) is var settled and > 0)
                {
                    logger?.LogInformation("Restore: settled {Count} open coin change(s) first.", settled);
                }

                await EnsureNoOpenPreparedTransactionsAsync(psql, databasePort, databasePassword, toSnapshot, cancellationToken, databaseHost, databaseUsername, baseDatabaseName).ConfigureAwait(false);

                if (toSnapshot.Count > 0)
                {
                    var dbSnapDir = Path.Combine(runDir, "db");
                    Directory.CreateDirectory(dbSnapDir);
                    restrictDirectory?.Invoke(dbSnapDir);
                    foreach (var db in toSnapshot)
                    {
                        var snapPath = Path.Combine(dbSnapDir, $"{db}.sql.gz");
                        await RunPgDumpCompressedToFileAsync(
                            pgDump,
                            databasePort,
                            databasePassword,
                            db,
                            snapPath,
                            cancellationToken,
                            logger,
                            restrictFile,
                            databaseHost,
                            databaseUsername,
                            baseDatabaseName).ConfigureAwait(false);
                        await VerifyCompressedDumpAsync(snapPath, cancellationToken).ConfigureAwait(false);
                        snapshotPaths[db] = snapPath;
                    }
                }
            }

            ControlOperations.WriteRestoreSnapshotManifest(
                runDir,
                new RestoreSnapshotManifest
                {
                    RunId = runId,
                    State = "in-progress",
                    BackupFileName = fileName,
                    CreatedUtc = DateTimeOffset.UtcNow,
                    HasSaveFiles = true,
                    Databases = toSnapshot,
                    PreExistingDatabases = existingDbs,
                    TargetDatabases = targets,
                },
                restrictFile);

            liveMutationStarted = true;
            var mutatedExisting = new List<string>();
            var createdNew = new List<string>();
            var dbRestored = false;
            try
            {
                await ControlOperations.RestoreBackupFilesAndStreamSqlAsync(
                    fullSaveDir,
                    fileName,
                    choice,
                    hasDatabaseSql
                        ? async openSqlStream =>
                        {
                            await ExecuteDatabaseStreamRestoreUnlockedAsync(
                                openSqlStream,
                                isMultiSection,
                                psql!,
                                databasePort,
                                databasePassword,
                                existingSet,
                                mutatedExisting,
                                createdNew,
                                CancellationToken.None,
                                databaseHost,
                                databaseUsername,
                                baseDatabaseName,
                                databaseMap).ConfigureAwait(false);
                            dbRestored = true;
                        }
                        : null,
                    externalSnapshotRunDirectory: runDir,
                    encryptionKey: null,
                    allowLegacyUnverified: allowLegacyUnverified,
                    preserveLiveDatabaseSettings: allowDatabaseNameRemap).ConfigureAwait(false);

                ControlOperations.WriteRestoreSnapshotManifest(
                    runDir,
                    new RestoreSnapshotManifest
                    {
                        RunId = runId,
                        State = "completed",
                        BackupFileName = fileName,
                        CreatedUtc = DateTimeOffset.UtcNow,
                        HasSaveFiles = true,
                        Databases = toSnapshot,
                        PreExistingDatabases = existingDbs,
                        TargetDatabases = targets,
                    },
                    restrictFile);

                // Only now: until the restore is fully recorded, the recovery snapshot has to be kept.
                restoreSucceeded = true;
                return dbRestored;
            }
            catch (Exception restoreEx)
            {
                var rollbackErrors = new List<Exception>();
                if (hasDatabaseSql && psql is not null)
                {
                    for (var i = createdNew.Count - 1; i >= 0; i--)
                    {
                        try
                        {
                            await DropDatabaseIfExistsAsync(psql, databasePort, databasePassword, createdNew[i], CancellationToken.None, databaseHost, databaseUsername, baseDatabaseName).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            rollbackErrors.Add(ex);
                        }
                    }

                    for (var i = mutatedExisting.Count - 1; i >= 0; i--)
                    {
                        var db = mutatedExisting[i];
                        if (!snapshotPaths.TryGetValue(db, out var snapPath) || !File.Exists(snapPath))
                        {
                            rollbackErrors.Add(new FileNotFoundException(MissingRescueCopyMessage(db)));
                            continue;
                        }

                        try
                        {
                            await RestoreSingleDatabaseFromCompressedFileAsync(psql, databasePort, databasePassword, db, snapPath, CancellationToken.None, databaseHost, databaseUsername, baseDatabaseName).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            rollbackErrors.Add(ex);
                        }
                    }
                }

                try
                {
                    ControlOperations.RollbackLiveSaveFilesFromSnapshot(fullSaveDir, runDir);
                }
                catch (Exception ex)
                {
                    rollbackErrors.Add(ex);
                }

                if (rollbackErrors.Count > 0)
                {
                    throw new AggregateException(
                        "Backup restore failed and atomic save/database rollback encountered errors; recovery snapshot preserved on disk. / Khôi phục thất bại và hoàn tác gặp lỗi; bản chụp khôi phục được giữ lại trên ổ đĩa.",
                        [restoreEx, .. rollbackErrors]);
                }

                rollbackSucceeded = true;
                throw;
            }
        }
        finally
        {
            onActiveRunChanged?.Invoke(null);
            if (!liveMutationStarted || restoreSucceeded || rollbackSucceeded)
            {
                try
                {
                    Directory.Delete(runDir, recursive: true);
                }
                catch
                {
                }

                ControlOperations.PruneAndListPendingRestoreSnapshots(fullSaveDir, activeRunId: null, pruneTempStreams: false);
            }
        }
    }

    private static async Task<bool> HasOpenCoinChangesAsync(string psql, int port, string password, HashSet<string> existingDatabases, CancellationToken cancellationToken, string host, string username, string? mainDatabaseName = null)
    {
        var mainDb = HnmoSeasonInstance.NormalizeBaseDatabaseName(mainDatabaseName);
        if (!existingDatabases.Contains(mainDb))
        {
            return false;
        }

        // Only a clear "0" means none. After an error, no answer in time or anything else, the settling itself decides over its
        // own connection; it refuses the restore when the database gives no answer.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var answer = await RunPsqlAsync(
                psql,
                port,
                password,
                mainDb,
                ["-v", "ON_ERROR_STOP=1", "-t", "-A", "-c", "SELECT count(*) FROM pg_prepared_xacts WHERE database = current_database();"],
                limit.Token,
                host,
                username).ConfigureAwait(false);
            return answer.Trim() != "0";
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return true;
        }
    }

    public static async Task ExecuteDatabaseStreamRestoreUnlockedAsync(
        Func<Stream> openSqlStream,
        bool isMultiSection,
        string psql,
        int port,
        string password,
        HashSet<string> existingSet,
        List<string> mutatedExisting,
        List<string> createdNew,
        CancellationToken cancellationToken,
        string host = "127.0.0.1",
        string username = "postgres",
        string? baseDatabaseName = null,
        IReadOnlyDictionary<string, string>? databaseMap = null)
    {
        var mainDb = HnmoSeasonInstance.NormalizeBaseDatabaseName(baseDatabaseName);
        await using var restoreStream = openSqlStream();
        if (!isMultiSection)
        {
            if (existingSet.Contains(mainDb))
            {
                mutatedExisting.Add(mainDb);
            }
            else
            {
                createdNew.Add(mainDb);
            }

            await RestoreSingleDatabaseFromPipeAsync(
                psql,
                port,
                password,
                mainDb,
                (stdin, ct) => CopyStreamStrippingBomAsync(restoreStream, stdin, ct),
                cancellationToken,
                host,
                username,
                baseDatabaseName).ConfigureAwait(false);
        }
        else
        {
            await StreamMultiSectionRestoreAsync(
                restoreStream,
                psql,
                port,
                password,
                existingSet,
                mutatedExisting,
                createdNew,
                cancellationToken,
                host,
                username,
                baseDatabaseName,
                databaseMap).ConfigureAwait(false);
        }
    }

    public static async Task StreamMultiSectionRestoreAsync(
        Stream stream,
        string psqlPath,
        int port,
        string password,
        HashSet<string> existingSet,
        List<string> mutatedExisting,
        List<string> createdNew,
        CancellationToken cancellationToken,
        string host = "127.0.0.1",
        string username = "postgres",
        string? baseDatabaseName = null,
        IReadOnlyDictionary<string, string>? databaseMap = null)
    {
        ActivePsqlSession? activeSession = null;
        try
        {
            await ScanStreamBySectionAsync(
                stream,
                onBeginSection: async sourceDb =>
                {
                    var targetDb = databaseMap is not null
                        ? (databaseMap.TryGetValue(sourceDb, out var mapped)
                            ? mapped
                            : throw new InvalidOperationException($"No target database mapping found for '{sourceDb}'."))
                        : sourceDb;
                    if (!IsSafeDatabaseIdentifier(targetDb, baseDatabaseName))
                    {
                        throw new InvalidOperationException($"Refused non-allowlisted database name '{targetDb}'.");
                    }

                    if (existingSet.Contains(targetDb))
                    {
                        mutatedExisting.Add(targetDb);
                    }
                    else
                    {
                        createdNew.Add(targetDb);
                    }

                    await DropDatabaseIfExistsAsync(psqlPath, port, password, targetDb, cancellationToken, host, username, baseDatabaseName).ConfigureAwait(false);
                    await RunPsqlAsync(psqlPath, port, password, "postgres", ["-v", "ON_ERROR_STOP=1", "-c", $"CREATE DATABASE \"{targetDb}\";"], cancellationToken, host, username).ConfigureAwait(false);
                    activeSession = ActivePsqlSession.Start(psqlPath, port, password, targetDb, cancellationToken, host, username);
                },
                onEndSection: async _ =>
                {
                    if (activeSession is not null)
                    {
                        var finished = activeSession;
                        activeSession = null;
                        await finished.CompleteAsync(cancellationToken).ConfigureAwait(false);
                    }
                },
                onSqlSlice: async (slice, ct) =>
                {
                    if (activeSession is not null && !slice.IsEmpty)
                    {
                        await activeSession.WriteAsync(slice, ct).ConfigureAwait(false);
                    }
                },
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (activeSession is not null)
            {
                await activeSession.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>The text when the backup or the rescue copy couldn't be read to its end.</summary>
    internal const string IncompleteInputMessage =
        "The backup could not be read to the end, so the restore is not complete. / Không đọc được hết bản sao lưu nên khôi phục chưa hoàn tất.";

    /// <summary>The text when the rescue copy of one database is gone.</summary>
    /// <param name="database">The database name.</param>
    /// <returns>The text in English and Vietnamese.</returns>
    internal static string MissingRescueCopyMessage(string database) =>
        $"The rescue copy of the database {database} is missing. / Thiếu bản cứu của cơ sở dữ liệu {database}.";

    /// <summary>
    /// Reads a rescue copy (<c>*.sql.gz</c>) to its end and compares its length with the one its gzip footer names, before the
    /// database it replaces is dropped (i369): a computer that lost power can leave a cut-off file behind.
    /// </summary>
    /// <param name="compressedPath">The rescue copy.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="InvalidDataException">The file can't be read or is cut off.</exception>
    public static async Task VerifyCompressedDumpAsync(string compressedPath, CancellationToken cancellationToken)
    {
        var message = $"The rescue copy {Path.GetFileName(compressedPath)} can't be read or is not complete. / Bản cứu {Path.GetFileName(compressedPath)} không đọc được hoặc không đầy đủ.";
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            await using var source = new FileStream(compressedPath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 64 * 1024, useAsync: true);
            long total = 0;
            await using (var gzip = new GZipStream(source, CompressionMode.Decompress, leaveOpen: true))
            {
                int read;
                while ((read = await gzip.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    total += read;
                }
            }

            const int gzipFooterLength = 4;
            if (total == 0 || source.Length < gzipFooterLength)
            {
                throw new InvalidDataException(message);
            }

            source.Seek(-gzipFooterLength, SeekOrigin.End);
            await source.ReadExactlyAsync(buffer.AsMemory(0, gzipFooterLength), cancellationToken).ConfigureAwait(false);
            if (System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(buffer) != unchecked((uint)total))
            {
                throw new InvalidDataException(message);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException || (ex is InvalidDataException && ex.Message != message))
        {
            throw new InvalidDataException(message, ex);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public static Task RestoreSingleDatabaseFromCompressedFileAsync(
        string psqlPath,
        int port,
        string password,
        string database,
        string compressedSnapPath,
        CancellationToken cancellationToken,
        string host = "127.0.0.1",
        string username = "postgres",
        string? baseDatabaseName = null)
    {
        return RestoreSingleDatabaseFromPipeAsync(
            psqlPath,
            port,
            password,
            database,
            async (stdin, ct) =>
            {
                await using var source = new FileStream(compressedSnapPath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 64 * 1024, useAsync: true);
                await using var gzip = new GZipStream(source, CompressionMode.Decompress);
                await CopyStreamStrippingBomAsync(gzip, stdin, ct).ConfigureAwait(false);
            },
            cancellationToken,
            host,
            username,
            baseDatabaseName);
    }

    public static async Task RestoreSingleDatabaseFromPipeAsync(
        string psqlPath,
        int port,
        string password,
        string database,
        Func<Stream, CancellationToken, Task> writeSqlAsync,
        CancellationToken cancellationToken,
        string host = "127.0.0.1",
        string username = "postgres",
        string? baseDatabaseName = null)
    {
        if (!IsSafeDatabaseIdentifier(database, baseDatabaseName))
        {
            throw new InvalidOperationException($"Refused non-allowlisted database name '{database}'.");
        }

        await DropDatabaseIfExistsAsync(psqlPath, port, password, database, cancellationToken, host, username, baseDatabaseName).ConfigureAwait(false);
        await RunPsqlAsync(psqlPath, port, password, "postgres", ["-v", "ON_ERROR_STOP=1", "-c", $"CREATE DATABASE \"{database}\";"], cancellationToken, host, username).ConfigureAwait(false);
        await RunPsqlWithStdinAsync(psqlPath, port, password, database, writeSqlAsync, cancellationToken, host, username).ConfigureAwait(false);
    }

    public static Task DropDatabaseIfExistsAsync(
        string psqlPath,
        int port,
        string password,
        string database,
        CancellationToken cancellationToken,
        string host = "127.0.0.1",
        string username = "postgres",
        string? baseDatabaseName = null)
    {
        if (!IsSafeDatabaseIdentifier(database, baseDatabaseName))
        {
            throw new InvalidOperationException($"Refused non-allowlisted database name '{database}'.");
        }

        return RunPsqlAsync(
            psqlPath,
            port,
            password,
            "postgres",
            ["-v", "ON_ERROR_STOP=1", "-c", $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{database}' AND pid <> pg_backend_pid();", "-c", $"DROP DATABASE IF EXISTS \"{database}\";"],
            cancellationToken,
            host,
            username);
    }

    public static async Task RunPgDumpCompressedToFileAsync(
        string pgDumpPath,
        int port,
        string password,
        string database,
        string snapshotFilePath,
        CancellationToken cancellationToken,
        ILogger? opLogger = null,
        Action<string>? restrictFile = null,
        string host = "127.0.0.1",
        string username = "postgres",
        string? baseDatabaseName = null)
    {
        if (!IsSafeDatabaseIdentifier(database, baseDatabaseName))
        {
            throw new InvalidOperationException($"Refused non-allowlisted database name '{database}'.");
        }

        var psi = new ProcessStartInfo(pgDumpPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-h");
        psi.ArgumentList.Add(host);
        psi.ArgumentList.Add("-p");
        psi.ArgumentList.Add(port.ToString());
        psi.ArgumentList.Add("-U");
        psi.ArgumentList.Add(username);
        psi.ArgumentList.Add("--no-privileges");
        psi.ArgumentList.Add(database);
        psi.Environment["PGPASSWORD"] = password;

        var tmpPath = $"{snapshotFilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (File.Create(tmpPath))
            {
            }

            restrictFile?.Invoke(tmpPath);
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("pg_dump could not start.");
            var errorTask = proc.StandardError.ReadToEndAsync(cancellationToken);
            var copyTask = Task.Run(async () =>
            {
                await using var fileOut = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 64 * 1024, useAsync: true);
                await using (var gzip = new GZipStream(fileOut, CompressionLevel.Fastest, leaveOpen: true))
                {
                    await proc.StandardOutput.BaseStream.CopyToAsync(gzip, 64 * 1024, cancellationToken).ConfigureAwait(false);
                }

                await fileOut.FlushAsync(cancellationToken).ConfigureAwait(false);
                fileOut.Flush(flushToDisk: true);
            }, cancellationToken);
            await Task.WhenAll(copyTask, errorTask, proc.WaitForExitAsync(cancellationToken)).ConfigureAwait(false);
            if (proc.ExitCode != 0)
            {
                opLogger?.LogWarning("pg_dump snapshot failed for database {Database}.", database);
                throw new InvalidOperationException($"pg_dump failed ({database}): {await errorTask.ConfigureAwait(false)}");
            }

            File.Move(tmpPath, snapshotFilePath, overwrite: true);
            restrictFile?.Invoke(snapshotFilePath);
        }
        finally
        {
            try
            {
                if (File.Exists(tmpPath))
                {
                    File.Delete(tmpPath);
                }
            }
            catch
            {
            }
        }
    }

    public static async Task<string> RunPsqlAsync(
        string psqlPath,
        int port,
        string password,
        string database,
        string[] args,
        CancellationToken cancellationToken,
        string host = "127.0.0.1",
        string username = "postgres")
    {
        var psi = CreatePsqlStartInfo(psqlPath, port, password, database, redirectStdin: false, host, username);
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("psql could not start.");
        var output = proc.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = proc.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Nobody waits for it anymore.
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // It has just ended.
            }

            throw;
        }

        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"psql failed: {await error.ConfigureAwait(false)}{await output.ConfigureAwait(false)}");
        }

        return await output.ConfigureAwait(false);
    }

    private static async Task RunPsqlWithStdinAsync(
        string psqlPath,
        int port,
        string password,
        string database,
        Func<Stream, CancellationToken, Task> writeInputAsync,
        CancellationToken cancellationToken,
        string host = "127.0.0.1",
        string username = "postgres")
    {
        var psi = CreatePsqlStartInfo(psqlPath, port, password, database, redirectStdin: true, host, username);
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("ON_ERROR_STOP=1");
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("psql could not start.");
        var output = proc.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = proc.StandardError.ReadToEndAsync(cancellationToken);
        IOException? inputError = null;
        try
        {
            await writeInputAsync(proc.StandardInput.BaseStream, cancellationToken).ConfigureAwait(false);
            await proc.StandardInput.BaseStream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            // Either psql went away (its exit code and stderr tell more below), or the backup itself couldn't be opened or read
            // to the end (i369). psql ends a cut-off input with exit code 0, so this must never count as a success.
            inputError = ex;
        }
        finally
        {
            try
            {
                proc.StandardInput.Close();
            }
            catch
            {
            }
        }

        await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        var outText = await output.ConfigureAwait(false);
        var errText = await error.ConfigureAwait(false);
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"psql failed: {errText}{outText}");
        }

        if (inputError is not null)
        {
            throw new InvalidDataException(IncompleteInputMessage, inputError);
        }
    }

    private static ProcessStartInfo CreatePsqlStartInfo(
        string psqlPath,
        int port,
        string password,
        string database,
        bool redirectStdin,
        string host = "127.0.0.1",
        string username = "postgres")
    {
        var psi = new ProcessStartInfo(psqlPath)
        {
            UseShellExecute = false,
            RedirectStandardInput = redirectStdin,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-h");
        psi.ArgumentList.Add(host);
        psi.ArgumentList.Add("-p");
        psi.ArgumentList.Add(port.ToString());
        psi.ArgumentList.Add("-U");
        psi.ArgumentList.Add(username);
        psi.ArgumentList.Add("-d");
        psi.ArgumentList.Add(database);
        psi.Environment["PGPASSWORD"] = password;
        return psi;
    }

    private static async Task EnsureNoOpenPreparedTransactionsAsync(
        string psql,
        int port,
        string password,
        IReadOnlyCollection<string> targetDatabases,
        CancellationToken cancellationToken,
        string host,
        string username,
        string? baseDatabaseName)
    {
        var checkedDbs = targetDatabases
            .Where(db => IsSafeDatabaseIdentifier(db, baseDatabaseName))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (checkedDbs.Count == 0)
        {
            return;
        }

        var inList = string.Join(", ", checkedDbs.Select(d => $"'{d.Replace("'", "''", StringComparison.Ordinal)}'"));
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        string raw;
        try
        {
            raw = await RunPsqlAsync(
                psql,
                port,
                password,
                "postgres",
                ["-v", "ON_ERROR_STOP=1", "-t", "-A", "-c", $"SELECT DISTINCT database FROM pg_prepared_xacts WHERE database IN ({inList}) ORDER BY database;"],
                limit.Token,
                host,
                username).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException(
                "Could not verify whether the databases have open prepared transactions, so nothing was restored. Restart HNMO, then restore again. / Không kiểm tra được giao dịch dở dang trong các cơ sở dữ liệu nên chưa khôi phục gì. Hãy khởi động lại HNMO rồi khôi phục lại.",
                ex);
        }

        var openDbs = raw
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (openDbs.Count > 0)
        {
            var list = string.Join(", ", openDbs);
            throw new InvalidOperationException(
                $"Restore refused because open prepared transaction(s) remain in: {list}. Nothing was dropped or changed. / Đã từ chối khôi phục vì còn giao dịch dở dang trong: {list}. Chưa xóa hay thay đổi gì.");
        }
    }

    private static bool TryHandleDumpMarkerLine(string line, HashSet<string> seenDatabases, ref string? currentDb, out string? closedDb, string? baseDatabaseName = null)
    {
        closedDb = null;
        if (line.StartsWith("-- HNMO_DB_BEGIN ", StringComparison.Ordinal))
        {
            if (currentDb is not null)
            {
                throw new InvalidDataException($"Nested database dump header while inside '{currentDb}'.");
            }

            var db = line["-- HNMO_DB_BEGIN ".Length..].Trim();
            if (!IsSafeDatabaseIdentifier(db, baseDatabaseName))
            {
                throw new InvalidDataException($"Database identifier '{db}' is not in the HNMO allowlist.");
            }

            if (!seenDatabases.Add(db))
            {
                throw new InvalidDataException($"Duplicate database dump section for '{db}'.");
            }

            currentDb = db;
            return true;
        }

        if (line.StartsWith("-- HNMO_DB_END ", StringComparison.Ordinal))
        {
            var db = line["-- HNMO_DB_END ".Length..].Trim();
            if (currentDb is null || !IsSafeDatabaseIdentifier(db, baseDatabaseName) || !string.Equals(currentDb, db, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Mismatched database dump footer '{db}' (expected '{currentDb ?? "<none>"}').");
            }

            closedDb = currentDb;
            currentDb = null;
            return true;
        }

        return false;
    }

    private static async Task ScanStreamBySectionAsync(
        Stream stream,
        Func<string, ValueTask> onBeginSection,
        Func<string, ValueTask> onEndSection,
        Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> onSqlSlice,
        CancellationToken cancellationToken)
    {
        byte[] markerPrefix = "-- HNMO_DB_"u8.ToArray();
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        var markerBuf = new byte[256];
        var markerLen = 0;
        var state = LineScanState.CheckingPrefix;
        var bomChecked = false;
        var bomBuf = new byte[3];
        var bomCount = 0;

        try
        {
            while (true)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    if (!bomChecked && bomCount > 0)
                    {
                        bomChecked = true;
                        await ProcessChunkAsync(bomBuf.AsMemory(0, bomCount)).ConfigureAwait(false);
                    }

                    break;
                }

                var chunk = buffer.AsMemory(0, read);
                if (!bomChecked)
                {
                    var take = Math.Min(3 - bomCount, chunk.Length);
                    chunk[..take].Span.CopyTo(bomBuf.AsSpan(bomCount));
                    bomCount += take;
                    chunk = chunk[take..];

                    if (bomCount < 3)
                    {
                        continue;
                    }

                    bomChecked = true;
                    if (!(bomBuf[0] == 0xEF && bomBuf[1] == 0xBB && bomBuf[2] == 0xBF))
                    {
                        await ProcessChunkAsync(bomBuf.AsMemory(0, bomCount)).ConfigureAwait(false);
                    }
                }

                if (!chunk.IsEmpty)
                {
                    await ProcessChunkAsync(chunk).ConfigureAwait(false);
                }
            }

            if (state != LineScanState.Passthrough && markerLen > 0)
            {
                await DispatchFinalLineAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        async ValueTask ProcessChunkAsync(ReadOnlyMemory<byte> chunk)
        {
            var offset = 0;
            while (offset < chunk.Length)
            {
                if (state == LineScanState.Passthrough)
                {
                    var span = chunk.Span[offset..];
                    var nl = span.IndexOf((byte)'\n');
                    if (nl >= 0)
                    {
                        var slice = chunk.Slice(offset, nl + 1);
                        await onSqlSlice(slice, cancellationToken).ConfigureAwait(false);
                        offset += nl + 1;
                        state = LineScanState.CheckingPrefix;
                        markerLen = 0;
                    }
                    else
                    {
                        await onSqlSlice(chunk[offset..], cancellationToken).ConfigureAwait(false);
                        break;
                    }
                }
                else if (state == LineScanState.CheckingPrefix)
                {
                    var b = chunk.Span[offset++];
                    markerBuf[markerLen++] = b;
                    if (b == (byte)'\n')
                    {
                        await onSqlSlice(markerBuf.AsMemory(0, markerLen), cancellationToken).ConfigureAwait(false);
                        markerLen = 0;
                        state = LineScanState.CheckingPrefix;
                    }
                    else if (b != markerPrefix[markerLen - 1])
                    {
                        await onSqlSlice(markerBuf.AsMemory(0, markerLen), cancellationToken).ConfigureAwait(false);
                        markerLen = 0;
                        state = LineScanState.Passthrough;
                    }
                    else if (markerLen == markerPrefix.Length)
                    {
                        state = LineScanState.BufferingMarker;
                    }
                }
                else
                {
                    var span = chunk.Span[offset..];
                    var nl = span.IndexOf((byte)'\n');
                    var copyCount = nl >= 0 ? nl : span.Length;
                    if (markerLen + copyCount > markerBuf.Length)
                    {
                        throw new InvalidDataException("Database dump section header exceeds maximum allowed length.");
                    }

                    span[..copyCount].CopyTo(markerBuf.AsSpan(markerLen));
                    markerLen += copyCount;
                    offset += copyCount;
                    if (nl >= 0)
                    {
                        offset++;
                        var lineText = Encoding.UTF8.GetString(markerBuf, 0, markerLen).TrimEnd('\r');
                        if (lineText.StartsWith("-- HNMO_DB_BEGIN ", StringComparison.Ordinal))
                        {
                            await onBeginSection(lineText["-- HNMO_DB_BEGIN ".Length..].Trim()).ConfigureAwait(false);
                        }
                        else if (lineText.StartsWith("-- HNMO_DB_END ", StringComparison.Ordinal))
                        {
                            await onEndSection(lineText["-- HNMO_DB_END ".Length..].Trim()).ConfigureAwait(false);
                        }
                        else
                        {
                            markerBuf[markerLen] = (byte)'\n';
                            await onSqlSlice(markerBuf.AsMemory(0, markerLen + 1), cancellationToken).ConfigureAwait(false);
                        }

                        markerLen = 0;
                        state = LineScanState.CheckingPrefix;
                    }
                }
            }
        }

        async ValueTask DispatchFinalLineAsync()
        {
            if (state == LineScanState.BufferingMarker)
            {
                var lineText = Encoding.UTF8.GetString(markerBuf, 0, markerLen).TrimEnd('\r');
                if (lineText.StartsWith("-- HNMO_DB_BEGIN ", StringComparison.Ordinal))
                {
                    await onBeginSection(lineText["-- HNMO_DB_BEGIN ".Length..].Trim()).ConfigureAwait(false);
                    return;
                }

                if (lineText.StartsWith("-- HNMO_DB_END ", StringComparison.Ordinal))
                {
                    await onEndSection(lineText["-- HNMO_DB_END ".Length..].Trim()).ConfigureAwait(false);
                    return;
                }
            }

            await onSqlSlice(markerBuf.AsMemory(0, markerLen), cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task CopyStreamStrippingBomAsync(Stream source, Stream destination, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        var filter = new SqlCompatPipeFilter();
        try
        {
            while (true)
            {
                var read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    await filter.FlushAsync(destination, cancellationToken).ConfigureAwait(false);
                    break;
                }

                await filter.WriteAsync(buffer.AsMemory(0, read), destination, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private sealed class SqlCompatPipeFilter
    {
        private static readonly byte[] TransactionTimeoutSkipBytes = "-- skipped unsupported SET transaction_timeout\n"u8.ToArray();
        private static readonly byte[] RestrictSkipBytes = "-- skipped pg_dump restrict marker\n"u8.ToArray();
        private static readonly byte[] ScopedRolePrivilegeSkipBytes = "-- skipped per-season role privilege statement\n"u8.ToArray();
        private readonly byte[] _bom = new byte[3];
        private readonly byte[] _linePrefix = new byte[4096];
        private int _bomCount;
        private bool _bomChecked;
        private int _linePrefixLen;
        private bool _linePassthrough;
        private bool _inCopyData;

        public async ValueTask WriteAsync(ReadOnlyMemory<byte> chunk, Stream destination, CancellationToken cancellationToken)
        {
            if (chunk.IsEmpty)
            {
                return;
            }

            if (!this._bomChecked)
            {
                var take = Math.Min(3 - this._bomCount, chunk.Length);
                chunk[..take].Span.CopyTo(this._bom.AsSpan(this._bomCount));
                this._bomCount += take;
                chunk = chunk[take..];
                if (this._bomCount < 3)
                {
                    return;
                }

                this._bomChecked = true;
                if (!(this._bom[0] == 0xEF && this._bom[1] == 0xBB && this._bom[2] == 0xBF))
                {
                    await this.ProcessBytesAsync(this._bom.AsMemory(0, this._bomCount), destination, cancellationToken).ConfigureAwait(false);
                }

                if (chunk.IsEmpty)
                {
                    return;
                }
            }

            await this.ProcessBytesAsync(chunk, destination, cancellationToken).ConfigureAwait(false);
        }

        public async ValueTask FlushAsync(Stream destination, CancellationToken cancellationToken)
        {
            if (!this._bomChecked && this._bomCount > 0)
            {
                this._bomChecked = true;
                await this.ProcessBytesAsync(this._bom.AsMemory(0, this._bomCount), destination, cancellationToken).ConfigureAwait(false);
            }

            if (this._linePrefixLen > 0)
            {
                var len = this._linePrefixLen;
                this._linePrefixLen = 0;
                if (!this.TryGetCompatReplacement(this._linePrefix.AsSpan(0, len), hasNewline: false, out var replacement))
                {
                    await destination.WriteAsync(this._linePrefix.AsMemory(0, len), cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await destination.WriteAsync(replacement, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        private async ValueTask ProcessBytesAsync(ReadOnlyMemory<byte> chunk, Stream destination, CancellationToken cancellationToken)
        {
            var offset = 0;
            while (offset < chunk.Length)
            {
                if (this._linePassthrough)
                {
                    var rest = chunk.Span[offset..];
                    var nl = rest.IndexOf((byte)'\n');
                    if (nl >= 0)
                    {
                        await destination.WriteAsync(chunk.Slice(offset, nl + 1), cancellationToken).ConfigureAwait(false);
                        offset += nl + 1;
                        this._linePassthrough = false;
                    }
                    else
                    {
                        await destination.WriteAsync(chunk[offset..], cancellationToken).ConfigureAwait(false);
                        break;
                    }
                }
                else if (this._linePrefixLen == 0)
                {
                    var first = chunk.Span[offset];
                    var couldMatch = this._inCopyData
                        ? first == (byte)'\\'
                        : first is (byte)'S' or (byte)'s' or (byte)'C' or (byte)'c' or (byte)'G' or (byte)'g' or (byte)'R' or (byte)'r' or (byte)'A' or (byte)'a' or (byte)'\\';
                    if (!couldMatch)
                    {
                        this._linePassthrough = true;
                        continue;
                    }

                    this._linePrefix[this._linePrefixLen++] = first;
                    offset++;
                    if (first == (byte)'\n')
                    {
                        await destination.WriteAsync(this._linePrefix.AsMemory(0, 1), cancellationToken).ConfigureAwait(false);
                        this._linePrefixLen = 0;
                    }
                }
                else
                {
                    var rest = chunk.Span[offset..];
                    var nl = rest.IndexOf((byte)'\n');
                    var take = nl >= 0 ? nl + 1 : rest.Length;
                    if (this._linePrefixLen + take > this._linePrefix.Length)
                    {
                        await destination.WriteAsync(this._linePrefix.AsMemory(0, this._linePrefixLen), cancellationToken).ConfigureAwait(false);
                        this._linePrefixLen = 0;
                        this._linePassthrough = true;
                        continue;
                    }

                    rest[..take].CopyTo(this._linePrefix.AsSpan(this._linePrefixLen));
                    this._linePrefixLen += take;
                    offset += take;
                    if (nl >= 0)
                    {
                        var len = this._linePrefixLen;
                        this._linePrefixLen = 0;
                        if (this.TryGetCompatReplacement(this._linePrefix.AsSpan(0, len), hasNewline: true, out var replacement))
                        {
                            await destination.WriteAsync(replacement, cancellationToken).ConfigureAwait(false);
                        }
                        else
                        {
                            await destination.WriteAsync(this._linePrefix.AsMemory(0, len), cancellationToken).ConfigureAwait(false);
                        }
                    }
                }
            }
        }

        private bool TryGetCompatReplacement(ReadOnlySpan<byte> line, bool hasNewline, out ReadOnlyMemory<byte> replacement)
        {
            replacement = default;
            var trimmed = line;
            if (hasNewline && trimmed.Length > 0 && trimmed[^1] == (byte)'\n')
            {
                trimmed = trimmed[..^1];
            }

            if (trimmed.Length > 0 && trimmed[^1] == (byte)'\r')
            {
                trimmed = trimmed[..^1];
            }

            if (this._inCopyData)
            {
                if (trimmed.Length == 2 && trimmed[0] == (byte)'\\' && trimmed[1] == (byte)'.')
                {
                    this._inCopyData = false;
                }

                return false;
            }

            if (trimmed.Length >= 5 && EqualsAsciiIgnoreCase(trimmed[..5], "COPY "u8))
            {
                var text = Encoding.ASCII.GetString(trimmed);
                if (text.Contains(" FROM stdin;", StringComparison.OrdinalIgnoreCase)
                    || text.EndsWith(" FROM stdin", StringComparison.OrdinalIgnoreCase))
                {
                    this._inCopyData = true;
                }

                return false;
            }

            if (trimmed.Length > "SET transaction_timeout"u8.Length
                && EqualsAsciiIgnoreCase(trimmed[.."SET transaction_timeout"u8.Length], "SET transaction_timeout"u8))
            {
                var next = trimmed["SET transaction_timeout"u8.Length];
                if (next is (byte)' ' or (byte)'\t' or (byte)'=')
                {
                    replacement = TransactionTimeoutSkipBytes;
                    return true;
                }
            }

            if ((trimmed.Length > "\\restrict "u8.Length && trimmed[.. "\\restrict "u8.Length].SequenceEqual("\\restrict "u8))
                || (trimmed.Length > "\\unrestrict "u8.Length && trimmed[.. "\\unrestrict "u8.Length].SequenceEqual("\\unrestrict "u8)))
            {
                replacement = RestrictSkipBytes;
                return true;
            }

            if (((trimmed.Length > "GRANT "u8.Length && EqualsAsciiIgnoreCase(trimmed[.."GRANT "u8.Length], "GRANT "u8))
                    || (trimmed.Length > "REVOKE "u8.Length && EqualsAsciiIgnoreCase(trimmed[.."REVOKE "u8.Length], "REVOKE "u8))
                    || (trimmed.Length > "ALTER DEFAULT PRIVILEGES "u8.Length && EqualsAsciiIgnoreCase(trimmed[.."ALTER DEFAULT PRIVILEGES "u8.Length], "ALTER DEFAULT PRIVILEGES "u8)))
                && ReferencesManagedSeasonRole(trimmed))
            {
                replacement = ScopedRolePrivilegeSkipBytes;
                return true;
            }

            return false;
        }

        private static bool ReferencesManagedSeasonRole(ReadOnlySpan<byte> line)
            => ContainsManagedRoleToken(line, "hnmo_s6"u8)
               || ContainsManagedRoleToken(line, "hnmo_s9"u8)
               || ContainsManagedRoleToken(line, "hnmo_arena"u8)
               || ContainsManagedRoleToken(line, "hnmo_classic"u8)
               || ContainsManagedRoleToken(line, "hnmo_shared"u8);

        private static bool ContainsManagedRoleToken(ReadOnlySpan<byte> line, ReadOnlySpan<byte> prefix)
        {
            var remaining = line;
            while (!remaining.IsEmpty)
            {
                var idx = remaining.IndexOf(prefix);
                if (idx < 0)
                {
                    return false;
                }

                var afterIdx = idx + prefix.Length;
                var validStart = idx == 0 || remaining[idx - 1] is (byte)' ' or (byte)'\t' or (byte)'"' or (byte)',';
                var validEnd = afterIdx == remaining.Length
                    || remaining[afterIdx] is (byte)'_' or (byte)';' or (byte)'"' or (byte)',' or (byte)' ' or (byte)'\t';
                if (validStart && validEnd)
                {
                    return true;
                }

                remaining = remaining[afterIdx..];
            }

            return false;
        }

        private static bool EqualsAsciiIgnoreCase(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
        {
            if (a.Length != b.Length)
            {
                return false;
            }

            for (var i = 0; i < a.Length; i++)
            {
                var ca = a[i];
                var cb = b[i];
                if (ca is >= (byte)'a' and <= (byte)'z')
                {
                    ca = (byte)(ca - 32);
                }

                if (cb is >= (byte)'a' and <= (byte)'z')
                {
                    cb = (byte)(cb - 32);
                }

                if (ca != cb)
                {
                    return false;
                }
            }

            return true;
        }
    }

    private sealed class ActivePsqlSession : IAsyncDisposable
    {
        private readonly Process _proc;
        private readonly Task<string> _outputTask;
        private readonly Task<string> _errorTask;
        private readonly SqlCompatPipeFilter _filter = new();
        private bool _brokenPipe;
        private IOException? _pipeError;
        private bool _completed;

        private ActivePsqlSession(Process proc, Task<string> outputTask, Task<string> errorTask)
        {
            this._proc = proc;
            this._outputTask = outputTask;
            this._errorTask = errorTask;
        }

        public static ActivePsqlSession Start(
            string psqlPath,
            int port,
            string password,
            string database,
            CancellationToken cancellationToken,
            string host = "127.0.0.1",
            string username = "postgres")
        {
            var psi = CreatePsqlStartInfo(psqlPath, port, password, database, redirectStdin: true, host, username);
            psi.ArgumentList.Add("-v");
            psi.ArgumentList.Add("ON_ERROR_STOP=1");
            var proc = Process.Start(psi) ?? throw new InvalidOperationException("psql could not start.");
            return new ActivePsqlSession(
                proc,
                proc.StandardOutput.ReadToEndAsync(cancellationToken),
                proc.StandardError.ReadToEndAsync(cancellationToken));
        }

        public async ValueTask WriteAsync(ReadOnlyMemory<byte> slice, CancellationToken cancellationToken)
        {
            if (this._brokenPipe)
            {
                return;
            }

            try
            {
                await this._filter.WriteAsync(slice, this._proc.StandardInput.BaseStream, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException ex)
            {
                this._brokenPipe = true;
                this._pipeError = ex;
            }
        }

        public async Task CompleteAsync(CancellationToken cancellationToken)
        {
            this._completed = true;
            if (!this._brokenPipe)
            {
                try
                {
                    await this._filter.FlushAsync(this._proc.StandardInput.BaseStream, cancellationToken).ConfigureAwait(false);
                    await this._proc.StandardInput.BaseStream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (IOException ex)
                {
                    this._pipeError = ex;
                }
            }

            try
            {
                this._proc.StandardInput.Close();
            }
            catch
            {
            }

            await this._proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            var outText = await this._outputTask.ConfigureAwait(false);
            var errText = await this._errorTask.ConfigureAwait(false);
            if (this._proc.ExitCode != 0)
            {
                throw new InvalidOperationException($"psql failed: {errText}{outText}");
            }

            if (this._pipeError is not null)
            {
                throw new InvalidDataException(IncompleteInputMessage, this._pipeError);
            }

            this._proc.Dispose();
        }

        public async ValueTask DisposeAsync()
        {
            if (this._completed)
            {
                return;
            }

            this._completed = true;
            try
            {
                try
                {
                    this._proc.StandardInput.Close();
                }
                catch
                {
                }

                if (!this._proc.HasExited)
                {
                    this._proc.Kill(entireProcessTree: true);
                    await this._proc.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch
            {
            }
            finally
            {
                this._proc.Dispose();
            }
        }
    }
}

/// <summary>
/// i273: the backup has no dump of realm databases this HNMO has; restoring it would leave them as they are while the
/// shared database goes back in time. The host restores only after seeing the list.
/// </summary>
internal sealed class RestoreMissingRealmsException(IReadOnlyList<string> databases)
    : InvalidOperationException(
        $"This backup has no copy of {string.Join(", ", databases)}: those realms would keep today's data while the rest goes back to the backup. Restore anyway only if that is what you want. / Bản sao lưu này không có {string.Join(", ", databases)}: các cụm đó giữ dữ liệu hiện tại trong khi phần còn lại quay về bản sao lưu. Chỉ khôi phục nếu bạn muốn như vậy.")
{
    /// <summary>Gets the databases that would stay as they are.</summary>
    public IReadOnlyList<string> Databases { get; } = databases;
}

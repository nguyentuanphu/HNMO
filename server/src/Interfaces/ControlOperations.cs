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
    /// The files of the save folder that make up the server's identity: the install id (the folder code for the hub and the
    /// licence's folder limit) and the hub's state for this server (<c>developer-hub.json</c>: report times, the last licence
    /// request with the host's name and contact, withdrawn licences, the error-report key, the folder-limit switch). A
    /// restore from another folder writes them only when the host takes the backup's identity
    /// (<see cref="InstallIdChoice.TakeBackup"/>).
    /// </summary>
    public static readonly IReadOnlyList<string> IdentityFileNames = [FolderIdentity.InstallIdFileName, HubFolderLimits.StateFileName];

    /// <summary>How paths in the save folder compare: without case on Windows, as the file system does.</summary>
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>The restore log in the save folder (<c>save/logs/restore.log</c>): one line per restore.</summary>
    public const string RestoreLogRelativePath = "logs/restore.log";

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
        var backupsDir = Path.Combine(saveDirectory, "backups");
        Directory.CreateDirectory(backupsDir);
        var fileName = CreateBackupFileName(utcNow);
        var zipPath = Path.Combine(backupsDir, fileName);
        var tempZip = zipPath + ".tmp";
        if (File.Exists(tempZip))
        {
            File.Delete(tempZip);
        }

        using (var zip = ZipFile.Open(tempZip, ZipArchiveMode.Create))
        {
            if (Directory.Exists(saveDirectory))
            {
                foreach (var file in Directory.EnumerateFiles(saveDirectory, "*", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(saveDirectory, file).Replace('\\', '/');
                    if (IsLeftOutOfBackup(rel))
                    {
                        continue;
                    }

                    zip.CreateEntryFromFile(file, $"save/{rel}", CompressionLevel.Optimal);
                }
            }

            if (!string.IsNullOrWhiteSpace(databaseDumpSqlPath) && File.Exists(databaseDumpSqlPath))
            {
                zip.CreateEntryFromFile(databaseDumpSqlPath, "database.sql", CompressionLevel.Optimal);
            }
        }

        File.Move(tempZip, zipPath, overwrite: true);
        var info = new FileInfo(zipPath);
        var hasDatabaseDump = !string.IsNullOrWhiteSpace(databaseDumpSqlPath) && File.Exists(databaseDumpSqlPath);
        BackupDumpCache[Path.GetFullPath(zipPath)] = (info.Length, info.LastWriteTimeUtc.Ticks, hasDatabaseDump);
        return new BackupInfo(fileName, info.Length, FormatSydneyTime(utcNow ?? DateTimeOffset.UtcNow), hasDatabaseDump);
    }

    /// <summary>
    /// Whether a file of the <c>save/</c> folder stays out of a backup (and is never written back by a restore): the
    /// backups themselves, the logs, the database files (the backup holds a dump instead), the updater's downloads and
    /// helper (<c>updates/</c>), the launcher's host secret, process ids, lock files (a restore over a held one stopped
    /// half-way) and unfinished files. The admin panel's key ring (<see cref="DataProtectionKeyFolder.RelativePath"/>) is
    /// backed up on purpose: without it a restore onto another folder couldn't read the values it protects. So a backup
    /// holds secrets and has to be kept private.
    /// </summary>
    /// <param name="relativePath">The path inside <c>save/</c>, with forward slashes.</param>
    /// <returns><c>true</c> if the file is left out.</returns>
    public static bool IsLeftOutOfBackup(string relativePath)
    {
        var rel = relativePath.Replace('\\', '/');
        return rel.StartsWith("backups/", StringComparison.OrdinalIgnoreCase)
            || rel.StartsWith("logs/", StringComparison.OrdinalIgnoreCase)
            || rel.StartsWith("database/", StringComparison.OrdinalIgnoreCase)
            || rel.StartsWith("updates/", StringComparison.OrdinalIgnoreCase)
            || rel.Equals(HostSetupTokenFileName, StringComparison.OrdinalIgnoreCase)
            || rel.EndsWith(".pid", StringComparison.OrdinalIgnoreCase)
            || rel.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)
            || rel.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);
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
                BackupHasDatabaseDump(f.FullName)))
            .ToArray();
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
        var zipPath = BackupPath(saveDirectory, backupFileName);
        using var zip = ZipFile.OpenRead(zipPath);
        var origin = OriginOf(saveDirectory, zip);
        if (origin.FromOtherFolder && installId == InstallIdChoice.NotGiven)
        {
            throw new InstallIdChoiceRequiredException();
        }

        var takeIdentity = !origin.FromOtherFolder || installId == InstallIdChoice.TakeBackup;
        string? restoredSqlPath = null;
        var fullSaveDir = Path.GetFullPath(saveDirectory);
        var identity = IdentityEntries(fullSaveDir, zip);
        foreach (var entry in zip.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name))
            {
                continue;
            }

            if (entry.FullName.Equals("database.sql", StringComparison.OrdinalIgnoreCase))
            {
                restoredSqlPath = Path.Combine(fullSaveDir, "restore-database.sql");
                entry.ExtractToFile(restoredSqlPath, overwrite: true);
                continue;
            }

            if (SaveRelativePath(fullSaveDir, entry) is not { } rel)
            {
                continue;
            }

            if (IsLeftOutOfBackup(rel))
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
        return restoredSqlPath;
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

    private static TimeZoneInfo GetSydneyTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney");
        }
        catch (TimeZoneNotFoundException)
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById("AUS Eastern Standard Time");
            }
            catch (TimeZoneNotFoundException)
            {
                return TimeZoneInfo.Utc;
            }
        }
    }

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

    private static readonly ConcurrentDictionary<string, (long Length, long LastWriteTicks, bool HasDump)> BackupDumpCache = new(PathComparer);
}

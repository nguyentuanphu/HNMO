// <copyright file="ClientUpdateTransactionStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// Persists crash-safe update journals, recovers interrupted transactions on startup without blocking
/// on live helper runners or PID reuse, and prunes download resume caches safely without following symlinks.
/// </summary>
public static class ClientUpdateTransactionStore
{
    /// <summary>
    /// Current schema version of <c>.hnmo-update-journal.json</c>.
    /// </summary>
    public const int JournalSchemaVersion = 1;

    /// <summary>
    /// Staging folder name created under the writable update root.
    /// </summary>
    public const string StagingDirectoryName = ".hnmo-update-staging";

    private const string JournalFileName = ".hnmo-update-journal.json";
    private const string LastStatusFileName = ".hnmo-update-last.json";
    private const string DownloadCacheDirectoryName = ".resume-cache";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// Returns the staging base path under <paramref name="clientRoot"/>.
    /// </summary>
    /// <param name="clientRoot">Client root directory.</param>
    /// <returns>Staging directory path.</returns>
    public static string GetStagingRoot(string clientRoot) =>
        Path.Combine(Path.GetFullPath(clientRoot), StagingDirectoryName);

    /// <summary>
    /// Resolves a writable staging root, redirecting to the per-user Application Support folder
    /// when <paramref name="clientRoot"/> sits inside a macOS <c>.app</c> bundle.
    /// </summary>
    /// <param name="clientRoot">Client root directory.</param>
    /// <param name="overrideUserDataDir">Optional test override user-data directory.</param>
    /// <param name="forceBundleRedirect">When <c>true</c>, redirects bundle paths even when running on non-macOS hosts (for tests).</param>
    /// <returns>Writable staging root path.</returns>
    public static string ResolveStagingRoot(string clientRoot, string? overrideUserDataDir = null, bool forceBundleRedirect = false)
    {
        var fullRoot = Path.GetFullPath(clientRoot);
        if ((OperatingSystem.IsMacOS() || forceBundleRedirect) &&
            ClientHostUpdater.FindEnclosingAppBundle(fullRoot) is not null)
        {
            return Path.Combine(HostProfileLoader.GetUserDataDirectory(overrideUserDataDir), "updates", StagingDirectoryName);
        }

        return GetStagingRoot(fullRoot);
    }

    /// <summary>
    /// Removes a transaction job directory safely without following symbolic links or reparse points.
    /// </summary>
    /// <param name="directoryPath">Job directory path to remove.</param>
    public static void CleanupJobDirectorySafe(string? directoryPath) =>
        DeleteDirectorySafeIfNotReparsePoint(directoryPath);

    /// <summary>
    /// Returns the resume download cache directory inside <paramref name="clientRoot"/>.
    /// </summary>
    /// <param name="clientRoot">Client root directory.</param>
    /// <returns>Download resume cache path.</returns>
    public static string GetDownloadCacheDirectory(string clientRoot) =>
        Path.Combine(GetStagingRoot(clientRoot), DownloadCacheDirectoryName);

    /// <summary>
    /// Returns a writable resume download cache directory, redirecting to per-user storage when
    /// <paramref name="clientRoot"/> is inside a macOS <c>.app</c> bundle.
    /// </summary>
    /// <param name="clientRoot">Client root directory.</param>
    /// <param name="overrideUserDataDir">Optional test override user-data directory.</param>
    /// <param name="forceBundleRedirect">When <c>true</c>, redirects bundle paths even on non-macOS hosts (for tests).</param>
    /// <returns>Writable download resume cache path.</returns>
    public static string ResolveDownloadCacheDirectory(string clientRoot, string? overrideUserDataDir = null, bool forceBundleRedirect = false) =>
        Path.Combine(ResolveStagingRoot(clientRoot, overrideUserDataDir, forceBundleRedirect), DownloadCacheDirectoryName);

    /// <summary>
    /// Reads the active update journal from <paramref name="clientRoot"/> if present.
    /// </summary>
    /// <param name="clientRoot">Client root directory.</param>
    /// <returns>Parsed <see cref="ClientUpdateJournal"/> or <c>null</c>.</returns>
    public static ClientUpdateJournal? TryReadJournal(string clientRoot)
    {
        var path = Path.Combine(Path.GetFullPath(clientRoot), JournalFileName);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(path, Encoding.UTF8);
            return JsonSerializer.Deserialize<ClientUpdateJournal>(json, JsonOptions);
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Atomically writes <paramref name="journal"/> into <paramref name="clientRoot"/>.
    /// </summary>
    /// <param name="clientRoot">Client root directory.</param>
    /// <param name="journal">Journal payload to persist.</param>
    public static void WriteJournalAtomic(string clientRoot, ClientUpdateJournal journal)
    {
        ArgumentNullException.ThrowIfNull(journal);
        var fullRoot = Path.GetFullPath(clientRoot);
        Directory.CreateDirectory(fullRoot);
        var path = Path.Combine(fullRoot, JournalFileName);
        var tmpPath = path + ".tmp";
        var json = JsonSerializer.Serialize(journal, JsonOptions);
        File.WriteAllText(tmpPath, json, Encoding.UTF8);
        File.Move(tmpPath, path, overwrite: true);
    }

    /// <summary>
    /// Removes the journal file if present.
    /// </summary>
    /// <param name="clientRoot">Client root directory.</param>
    public static void DeleteJournal(string clientRoot)
    {
        var path = Path.Combine(Path.GetFullPath(clientRoot), JournalFileName);
        if (File.Exists(path))
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// Inspects <paramref name="clientRoot"/> on startup and resolves any interrupted update transaction
    /// without blocking the UI thread. Active <see cref="ClientUpdateState.RestartPending"/> transactions
    /// with a matching live runner process are left untouched.
    /// </summary>
    /// <param name="clientRoot">Client root directory.</param>
    /// <returns>Recovery outcome.</returns>
    public static ClientUpdateRecoveryResult RecoverOnStartup(string clientRoot)
    {
        var fullRoot = Path.GetFullPath(clientRoot);
        var journal = TryReadJournal(fullRoot);
        if (journal is null)
        {
            return new ClientUpdateRecoveryResult(ClientUpdateState.Committed, RecoveryRequired: false, WasRolledBack: false);
        }

        if (journal.State == ClientUpdateState.Committed || journal.State == ClientUpdateState.RolledBack)
        {
            DeleteJournal(fullRoot);
            DeleteDirectorySafeIfNotReparsePoint(journal.JobDirectory);
            return new ClientUpdateRecoveryResult(journal.State, RecoveryRequired: false, WasRolledBack: false);
        }

        if (journal.State == ClientUpdateState.RestartPending && IsRunnerProcessAlive(journal))
        {
            // Non-blocking: let the running helper finish without freezing startup for seconds.
            return new ClientUpdateRecoveryResult(ClientUpdateState.RestartPending, RecoveryRequired: false, WasRolledBack: false);
        }

        // Before target modification starts, rollback is simply discarding staging artifacts.
        if (journal.State is ClientUpdateState.Planned or ClientUpdateState.Downloading or ClientUpdateState.Verified)
        {
            KeepFinishedDownloads(fullRoot, journal);
            DeleteDirectorySafeIfNotReparsePoint(journal.JobDirectory);
            DeleteJournal(fullRoot);
            return new ClientUpdateRecoveryResult(ClientUpdateState.Committed, RecoveryRequired: true, WasRolledBack: false);
        }

        var rolledBack = RollbackJournal(fullRoot, journal);
        WriteLastStatus(fullRoot, rolledBack ? ClientUpdateState.RolledBack : ClientUpdateState.Failed, journal.LastError);
        DeleteJournal(fullRoot);
        DeleteDirectorySafeIfNotReparsePoint(journal.JobDirectory);
        return new ClientUpdateRecoveryResult(
            rolledBack ? ClientUpdateState.RolledBack : ClientUpdateState.Failed,
            RecoveryRequired: true,
            WasRolledBack: rolledBack,
            journal.LastError);
    }

    /// <summary>
    /// Restores all modified target files and version markers from <paramref name="journal"/> backups.
    /// </summary>
    /// <param name="clientRoot">Client root directory.</param>
    /// <param name="journal">Transaction journal.</param>
    /// <returns><c>true</c> if rollback completed cleanly.</returns>
    public static bool RollbackJournal(string clientRoot, ClientUpdateJournal journal)
    {
        ArgumentNullException.ThrowIfNull(journal);
        var ok = true;

        foreach (var file in journal.Files)
        {
            try
            {
                if (file.TargetExistedBefore)
                {
                    if (File.Exists(file.BackupPath))
                    {
                        var targetDir = Path.GetDirectoryName(file.TargetFilePath);
                        if (!string.IsNullOrWhiteSpace(targetDir))
                        {
                            Directory.CreateDirectory(targetDir);
                        }

                        File.Copy(file.BackupPath, file.TargetFilePath, overwrite: true);
                        GameLauncher.EnsureUnixExecutableBit(file.TargetFilePath);
                    }
                }
                else if (file.AppliedToTarget && File.Exists(file.TargetFilePath))
                {
                    File.Delete(file.TargetFilePath);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                ok = false;
            }
        }

        foreach (var vb in journal.VersionBackups)
        {
            try
            {
                if (vb.ExistedBefore && File.Exists(vb.BackupPath))
                {
                    File.Copy(vb.BackupPath, vb.TargetPath, overwrite: true);
                }
                else if (!vb.ExistedBefore && File.Exists(vb.TargetPath))
                {
                    File.Delete(vb.TargetPath);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                ok = false;
            }
        }

        _ = clientRoot;
        return ok;
    }

    /// <summary>
    /// Returns where a finished download waits for the next attempt.
    /// </summary>
    /// <param name="cacheDirectory">Download resume cache directory.</param>
    /// <param name="sha256">The hash of the file.</param>
    /// <returns>The path inside <paramref name="cacheDirectory"/>.</returns>
    internal static string FinishedDownloadPath(string cacheDirectory, string sha256)
    {
        if (sha256.Length != 64 || !sha256.All(char.IsAsciiHexDigit))
        {
            throw new InvalidOperationException("Manifest contains an invalid file hash.");
        }

        return Path.Combine(cacheDirectory, sha256.ToLowerInvariant() + ".done");
    }

    /// <summary>
    /// Moves the finished files of an update which stopped while downloading into the resume cache, so that the next
    /// attempt doesn't fetch them again. It checks their hash before it uses them.
    /// </summary>
    /// <param name="clientRoot">Client root directory.</param>
    /// <param name="journal">Transaction journal.</param>
    internal static void KeepFinishedDownloads(string clientRoot, ClientUpdateJournal journal)
    {
        var cacheDirectory = GetDownloadCacheDirectory(clientRoot);
        foreach (var file in journal.Files)
        {
            try
            {
                var info = new FileInfo(file.StagingFilePath);
                if (info.Exists && info.Length == file.ExpectedSize && (info.Attributes & FileAttributes.ReparsePoint) == 0)
                {
                    Directory.CreateDirectory(cacheDirectory);
                    File.Move(info.FullName, FinishedDownloadPath(cacheDirectory, file.ExpectedSha256), overwrite: true);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // The file is downloaded again.
            }
        }
    }

    /// <summary>
    /// Prunes stale or excess files from the download resume cache without traversing symlinks/reparse points.
    /// </summary>
    /// <param name="cacheDirectory">Download resume cache directory.</param>
    /// <param name="maxAge">Maximum age before a partial download is expired.</param>
    /// <param name="maxTotalBytes">Maximum total byte budget kept in cache.</param>
    /// <param name="activeCachePaths">Cache file paths currently active that must not be pruned.</param>
    public static void PruneDownloadResumeCache(
        string cacheDirectory,
        TimeSpan? maxAge = null,
        long maxTotalBytes = 2L * 1024 * 1024 * 1024,
        ISet<string>? activeCachePaths = null)
    {
        if (string.IsNullOrWhiteSpace(cacheDirectory) || !Directory.Exists(cacheDirectory))
        {
            return;
        }

        var dirInfo = new DirectoryInfo(cacheDirectory);
        if ((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            // Never traverse or delete inside a symlink/junction reparse point.
            return;
        }

        var activeSet = activeCachePaths is not null
            ? new HashSet<string>(activeCachePaths.Select(Path.GetFullPath), OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            : new HashSet<string>();

        var cutoff = DateTimeOffset.UtcNow - (maxAge ?? TimeSpan.FromDays(7));
        var candidates = new List<FileInfo>();
        try
        {
            foreach (var entry in dirInfo.EnumerateFileSystemInfos("*", SearchOption.TopDirectoryOnly))
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                if (entry is DirectoryInfo subDir)
                {
                    // Skip subdirectories/reparse points safely without following links.
                    _ = subDir;
                    continue;
                }

                if (entry is FileInfo fi)
                {
                    if (activeSet.Contains(fi.FullName))
                    {
                        continue;
                    }

                    if (fi.LastWriteTimeUtc < cutoff.UtcDateTime)
                    {
                        TryDeleteFile(fi.FullName);
                        continue;
                    }

                    candidates.Add(fi);
                }
            }

            long total = candidates.Sum(f => f.Length);
            if (total > maxTotalBytes)
            {
                foreach (var oldFile in candidates.OrderBy(f => f.LastWriteTimeUtc))
                {
                    if (total <= maxTotalBytes)
                    {
                        break;
                    }

                    var len = oldFile.Length;
                    if (TryDeleteFile(oldFile.FullName))
                    {
                        total -= len;
                    }
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Writes a small non-blocking status record recording the latest terminal update outcome.
    /// </summary>
    /// <param name="clientRoot">Client root directory.</param>
    /// <param name="state">Outcome state.</param>
    /// <param name="errorMessage">Optional error text.</param>
    public static void WriteLastStatus(string clientRoot, ClientUpdateState state, string? errorMessage)
    {
        try
        {
            var path = Path.Combine(Path.GetFullPath(clientRoot), LastStatusFileName);
            var json = JsonSerializer.Serialize(
                new
                {
                    state = state.ToString(),
                    error = errorMessage,
                    updatedUtc = DateTimeOffset.UtcNow,
                },
                JsonOptions);
            File.WriteAllText(path, json, Encoding.UTF8);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Checks whether the recorded helper PID is still running AND matches <see cref="ClientUpdateJournal.RunnerStartTimeUtcTicks"/>
    /// (preventing OS PID reuse from blocking recovery forever).
    /// </summary>
    /// <param name="journal">Transaction journal.</param>
    /// <returns><c>true</c> only if the exact runner process is still alive.</returns>
    public static bool IsRunnerProcessAlive(ClientUpdateJournal journal)
    {
        ArgumentNullException.ThrowIfNull(journal);
        if (journal.RunnerPid is null || journal.RunnerPid <= 0)
        {
            return false;
        }

        try
        {
            using var proc = Process.GetProcessById(journal.RunnerPid.Value);
            if (proc.HasExited)
            {
                return false;
            }

            if (journal.RunnerStartTimeUtcTicks is { } expectedTicks)
            {
                var actualTicks = proc.StartTime.ToUniversalTime().Ticks;
                if (Math.Abs(actualTicks - expectedTicks) > TimeSpan.FromSeconds(5).Ticks)
                {
                    return false;
                }
            }

            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void DeleteDirectorySafeIfNotReparsePoint(string? directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
        {
            return;
        }

        try
        {
            var info = new DirectoryInfo(directoryPath);
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                return;
            }

            foreach (var entry in info.EnumerateFileSystemInfos("*", SearchOption.TopDirectoryOnly))
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                if (entry is DirectoryInfo sub)
                {
                    DeleteDirectorySafeIfNotReparsePoint(sub.FullName);
                }
                else
                {
                    TryDeleteFile(entry.FullName);
                }
            }

            Directory.Delete(directoryPath, recursive: false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static bool TryDeleteFile(string path)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReparsePoint) != 0)
            {
                return false;
            }

            File.Delete(path);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

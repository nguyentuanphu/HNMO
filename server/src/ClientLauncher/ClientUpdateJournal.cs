// <copyright file="ClientUpdateJournal.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

/// <summary>
/// Explicit 11-state lifecycle for transactional desktop client updates.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ClientUpdateState
{
    /// <summary>Checking manifests and local installation state.</summary>
    Checking,

    /// <summary>Streaming candidate files or archives into isolated staging.</summary>
    Downloading,

    /// <summary>Candidate payloads have been written to staging.</summary>
    Staged,

    /// <summary>All staged files passed signature, byte-size, SHA-256, path, and disk-space checks.</summary>
    Verified,

    /// <summary>Mutating installation files with durable backups and journal checkpoints.</summary>
    Applying,

    /// <summary>Waiting for out-of-process runner to swap locked files and restart the launcher.</summary>
    RestartPending,

    /// <summary>Verifying newly applied installation integrity and version markers after restart.</summary>
    HealthChecking,

    /// <summary>All target files and version markers verified and committed.</summary>
    Committed,

    /// <summary>Reverting modified or created files back to the backed-up previous installation.</summary>
    RollingBack,

    /// <summary>Rollback did not finish cleanly; backup and journal evidence are preserved for retry.</summary>
    RecoveryRequired,

    /// <summary>Transaction failed cleanly with the previous installation intact.</summary>
    Failed,
}

/// <summary>
/// Deterministic checkpoints exposed for fault-injection testing of update transactions.
/// </summary>
internal enum ClientUpdateCheckpoint
{
    /// <summary>Right before downloading the first file or archive.</summary>
    BeforeDownload,

    /// <summary>Right after downloading/staging all candidate payloads.</summary>
    AfterDownload,

    /// <summary>Right before writing the pre-apply durable transaction journal.</summary>
    BeforeJournalWrite,

    /// <summary>Before moving each existing target file to backup.</summary>
    BeforeFileBackup,

    /// <summary>Before moving each staged file into its destination target path.</summary>
    BeforeFileMove,

    /// <summary>Immediately after moving the first file into place (mid-apply).</summary>
    MidApplyAfterFirstMove,

    /// <summary>Before committing the new version marker files.</summary>
    BeforeVersionStamp,

    /// <summary>Immediately after writing the new version marker files.</summary>
    AfterVersionStamp,

    /// <summary>Before restoring files during rollback.</summary>
    BeforeRollbackRestore,

    /// <summary>Immediately after restoring the first file during rollback.</summary>
    MidRollbackAfterFirstRestore,
}

/// <summary>
/// Per-file journal entry recording backup, commit, and rollback status.
/// </summary>
public sealed record ClientUpdateJournalFile(
    [property: JsonPropertyName("relativePath")] string RelativePath,
    [property: JsonPropertyName("stagedPath")] string StagedPath,
    [property: JsonPropertyName("targetPath")] string TargetPath,
    [property: JsonPropertyName("expectedSha256")] string ExpectedSha256,
    [property: JsonPropertyName("expectedSize")] long ExpectedSize,
    [property: JsonPropertyName("backupPath")] string? BackupPath,
    [property: JsonPropertyName("targetExistedBefore")] bool TargetExistedBefore,
    [property: JsonPropertyName("appliedToTarget")] bool AppliedToTarget,
    [property: JsonPropertyName("rolledBack")] bool RolledBack);

/// <summary>
/// Snapshot of an existing version marker before committing new version stamps.
/// </summary>
public sealed record ClientVersionBackupEntry(
    [property: JsonPropertyName("relativePath")] string RelativePath,
    [property: JsonPropertyName("existedBefore")] bool ExistedBefore,
    [property: JsonPropertyName("backupPath")] string? BackupPath);

/// <summary>
/// Durable transaction journal persisted in <c>.hnmo-update-staging/journal.json</c>.
/// </summary>
public sealed record ClientUpdateJournal(
    [property: JsonPropertyName("schemaVersion")] int SchemaVersion,
    [property: JsonPropertyName("transactionId")] string TransactionId,
    [property: JsonPropertyName("clientDir")] string ClientDir,
    [property: JsonPropertyName("stagingRoot")] string StagingRoot,
    [property: JsonPropertyName("backupDir")] string BackupDir,
    [property: JsonPropertyName("versionBackupDir")] string VersionBackupDir,
    [property: JsonPropertyName("previousVersion")] string PreviousVersion,
    [property: JsonPropertyName("targetVersion")] string TargetVersion,
    [property: JsonPropertyName("manifestGenerationId")] string? ManifestGenerationId,
    [property: JsonPropertyName("state")] ClientUpdateState State,
    [property: JsonPropertyName("files")] IReadOnlyList<ClientUpdateJournalFile> Files,
    [property: JsonPropertyName("versionBackups")] IReadOnlyList<ClientVersionBackupEntry> VersionBackups,
    [property: JsonPropertyName("relaunchServerKey")] string? RelaunchServerKey,
    [property: JsonPropertyName("relaunchSeason")] string? RelaunchSeason,
    [property: JsonPropertyName("runnerPid")] int? RunnerPid,
    [property: JsonPropertyName("lastError")] string? LastError,
    [property: JsonPropertyName("updatedUtc")] DateTimeOffset UpdatedUtc,
    [property: JsonPropertyName("runnerProcessName")] string? RunnerProcessName = null,
    [property: JsonPropertyName("runnerStartTimeUtcTicks")] long? RunnerStartTimeUtcTicks = null);

/// <summary>
/// Result of startup recovery or health checking of interrupted client update transactions.
/// </summary>
public sealed record ClientUpdateRecoveryResult(
    ClientUpdateState State,
    bool RecoveryRequired,
    bool WasRolledBack,
    bool WasCompletedCommit,
    string EffectiveVersion,
    string? RelaunchServerKey,
    string? RelaunchSeason,
    string? Message);

/// <summary>
/// Resolved installed client version details including dual-marker conflict diagnostics.
/// </summary>
public sealed record ClientVersionResolution(
    string Version,
    bool HasConflict,
    bool NeedsVerification,
    string Source,
    string? ConflictDetail = null);

/// <summary>
/// Manages durable client update transaction journals, per-installation locking, crash recovery,
/// disk space preflight checks, reparse-point safety, and user-data boundary protection.
/// </summary>
internal static class ClientUpdateTransactionStore
{
    /// <summary>Schema version persisted in <c>journal.json</c>.</summary>
    public const int JournalSchemaVersion = 1;

    /// <summary>Relative staging folder inside the installation root.</summary>
    public const string StagingFolderName = ".hnmo-update-staging";

    /// <summary>Durable update transaction journal filename.</summary>
    public const string JournalFileName = "journal.json";

    /// <summary>Per-installation inter-process update lock filename.</summary>
    public const string LockFileName = ".update.lock";

    /// <summary>Minimum free disk space reserve required above staged payload bytes.</summary>
    public const long MinimumFreeSpaceReserveBytes = 8L * 1024 * 1024;

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> IntraProcessLocks = new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions JournalJsonOptions = new()
    {
        WriteIndented = true,
    };

    private static readonly HashSet<string> AlwaysProtectedRelativePaths = new(StringComparer.OrdinalIgnoreCase)
    {
        "hnmo-server.json",
        "servers.json",
    };

    private static readonly string[] PreservedIfExistingRelativePaths =
    {
        "config.ini",
    };

    /// <summary>Gets or sets optional fault-injection callback invoked at deterministic transaction checkpoints.</summary>
    internal static Action<ClientUpdateCheckpoint, string>? FaultInjectionForTests { get; set; }

    /// <summary>Gets or sets optional free-space provider overriding <see cref="DriveInfo"/> checks in tests.</summary>
    internal static Func<string, long>? AvailableFreeSpaceProviderForTests { get; set; }

    /// <summary>Gets or sets default timeout for acquiring per-installation update locks.</summary>
    internal static TimeSpan DefaultLockAcquireTimeout { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Gets the full staging container folder path for <paramref name="clientDir"/>.</summary>
    /// <param name="clientDir">Root directory of the desktop client installation.</param>
    public static string StagingContainerDir(string clientDir) =>
        Path.Combine(Path.GetFullPath(clientDir), StagingFolderName);

    /// <summary>Gets the durable journal file path for <paramref name="clientDir"/>.</summary>
    /// <param name="clientDir">Root directory of the desktop client installation.</param>
    public static string JournalPath(string clientDir) =>
        Path.Combine(StagingContainerDir(clientDir), JournalFileName);

    /// <summary>Gets the per-installation OS lock file path for <paramref name="clientDir"/>.</summary>
    /// <param name="clientDir">Root directory of the desktop client installation.</param>
    public static string LockFilePath(string clientDir) =>
        Path.Combine(StagingContainerDir(clientDir), LockFileName);

    /// <summary>Returns whether <paramref name="candidatePath"/> resolves strictly inside <paramref name="directoryPath"/> without trailing-separator mismatches.</summary>
    /// <param name="directoryPath">Containing directory root (with or without a trailing directory separator).</param>
    /// <param name="candidatePath">Candidate path to verify against <paramref name="directoryPath"/>.</param>
    public static bool IsPathInsideDirectory(string directoryPath, string candidatePath)
    {
        var dir = Path.GetFullPath(directoryPath);
        var prefix = Path.EndsInDirectorySeparator(dir) ? dir : dir + Path.DirectorySeparatorChar;
        var candidate = Path.GetFullPath(candidatePath);
        return candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Returns whether a manifest-relative path attempts to target updater internal metadata.</summary>
    /// <param name="normalizedRelPath">Normalized manifest-relative path.</param>
    public static bool IsProtectedMetadataPath(string normalizedRelPath)
    {
        var clean = normalizedRelPath.Replace('\\', '/').TrimStart('/');
        return clean.StartsWith(StagingFolderName + "/", StringComparison.OrdinalIgnoreCase)
            || clean.Equals(StagingFolderName, StringComparison.OrdinalIgnoreCase)
            || clean.StartsWith(".hnmo-update", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Returns whether an existing user configuration or credential file must be preserved across updates.</summary>
    /// <param name="normalizedRelPath">Normalized relative target path inside the installation.</param>
    /// <param name="targetPath">Resolved full destination path on disk.</param>
    public static bool ShouldPreserveUserTarget(string normalizedRelPath, string targetPath)
    {
        var clean = normalizedRelPath.Replace('\\', '/').TrimStart('/');
        if (AlwaysProtectedRelativePaths.Contains(clean))
        {
            return true;
        }

        var fileName = Path.GetFileName(clean);
        if (fileName.StartsWith("credentials", StringComparison.OrdinalIgnoreCase)
            && (fileName.EndsWith(".dat", StringComparison.OrdinalIgnoreCase)
                || fileName.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (PreservedIfExistingRelativePaths.Any(p => clean.Equals(p, StringComparison.OrdinalIgnoreCase))
            && File.Exists(targetPath))
        {
            return true;
        }

        return false;
    }

    /// <summary>Throws if any path segment inside <paramref name="rootFull"/> up to <paramref name="candidatePath"/> is a symlink or reparse point.</summary>
    /// <param name="rootFull">Installation root directory boundary.</param>
    /// <param name="candidatePath">Descendant path to walk back toward <paramref name="rootFull"/>.</param>
    public static void ThrowIfReparsePointInTree(string rootFull, string candidatePath)
    {
        var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootFull));
        var current = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidatePath));

        while (!string.IsNullOrEmpty(current)
            && current.Length >= fullRoot.Length
            && current.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
        {
            if (IsSinglePathReparsePoint(current))
            {
                throw new IOException($"Refusing symlink or reparse point in update path: '{current}'.");
            }

            if (string.Equals(current, fullRoot, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.Ordinal))
            {
                break;
            }

            current = parent;
        }
    }

    /// <summary>Throws an <see cref="IOException"/> if available disk space is below <paramref name="requiredBytes"/>.</summary>
    /// <param name="clientDir">Target client installation directory.</param>
    /// <param name="requiredBytes">Minimum free bytes required before staging or apply.</param>
    public static void EnsureSufficientDiskSpace(string clientDir, long requiredBytes)
    {
        if (requiredBytes <= 0)
        {
            return;
        }

        var fullDir = Path.GetFullPath(clientDir);
        var queryDir = HNMO.Interfaces.DiskSpaceHelper.ResolveDriveQueryDirectory(fullDir);
        if (string.IsNullOrWhiteSpace(queryDir))
        {
            return;
        }

        long availableBytes;
        if (AvailableFreeSpaceProviderForTests is { } testProvider)
        {
            availableBytes = testProvider(queryDir);
        }
        else
        {
            // Query the resolved target/ancestor directory rather than Path.GetPathRoot so Linux mounts don't read '/'.
            availableBytes = new DriveInfo(queryDir).AvailableFreeSpace;
        }

        if (availableBytes < requiredBytes)
        {
            throw new IOException(
                $"Insufficient disk space in '{fullDir}': need {requiredBytes} bytes, available {availableBytes} bytes.");
        }
    }

    /// <summary>Asynchronously acquires both the intra-process gate and exclusive per-installation OS lock file.</summary>
    /// <param name="clientDir">Root directory of the client installation being updated.</param>
    /// <param name="timeout">Optional lock acquisition timeout.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public static async Task<IAsyncDisposable> AcquireUpdateLockAsync(
        string clientDir,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var fullClientDir = Path.GetFullPath(clientDir);
        var stagingContainer = StagingContainerDir(fullClientDir);
        ThrowIfReparsePointInTree(fullClientDir, fullClientDir);
        Directory.CreateDirectory(stagingContainer);
        ThrowIfReparsePointInTree(fullClientDir, stagingContainer);

        var semaphore = IntraProcessLocks.GetOrAdd(fullClientDir, static _ => new SemaphoreSlim(1, 1));
        var effectiveTimeout = timeout ?? DefaultLockAcquireTimeout;
        var deadline = effectiveTimeout == Timeout.InfiniteTimeSpan
            ? DateTime.MaxValue
            : DateTime.UtcNow + effectiveTimeout;

        var acquiredSemaphore = false;
        FileStream? lockStream = null;
        try
        {
            var semWait = effectiveTimeout == Timeout.InfiniteTimeSpan
                ? Timeout.InfiniteTimeSpan
                : TimeSpan.FromMilliseconds(Math.Max(0, (deadline - DateTime.UtcNow).TotalMilliseconds));
            if (!await semaphore.WaitAsync(semWait, cancellationToken).ConfigureAwait(false))
            {
                throw new IOException("Another client update transaction is already in progress.");
            }

            acquiredSemaphore = true;
            var lockPath = LockFilePath(fullClientDir);
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    lockStream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                    break;
                }
                catch (IOException) when (DateTime.UtcNow < deadline)
                {
                    await Task.Delay(25, cancellationToken).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    throw new IOException("Another client update transaction is already in progress.");
                }
            }

            return new UpdateLockHandle(semaphore, lockStream);
        }
        catch
        {
            if (lockStream is not null)
            {
                await lockStream.DisposeAsync().ConfigureAwait(false);
            }

            if (acquiredSemaphore)
            {
                semaphore.Release();
            }

            throw;
        }
    }

    /// <summary>Synchronously acquires both the intra-process gate and exclusive per-installation OS lock file.</summary>
    /// <param name="clientDir">Root directory of the client installation being recovered.</param>
    /// <param name="timeout">Optional lock acquisition timeout.</param>
    public static IDisposable AcquireUpdateLock(string clientDir, TimeSpan? timeout = null)
    {
        var fullClientDir = Path.GetFullPath(clientDir);
        var stagingContainer = StagingContainerDir(fullClientDir);
        ThrowIfReparsePointInTree(fullClientDir, fullClientDir);
        Directory.CreateDirectory(stagingContainer);
        ThrowIfReparsePointInTree(fullClientDir, stagingContainer);

        var semaphore = IntraProcessLocks.GetOrAdd(fullClientDir, static _ => new SemaphoreSlim(1, 1));
        var effectiveTimeout = timeout ?? DefaultLockAcquireTimeout;
        var deadline = effectiveTimeout == Timeout.InfiniteTimeSpan
            ? DateTime.MaxValue
            : DateTime.UtcNow + effectiveTimeout;

        var acquiredSemaphore = false;
        FileStream? lockStream = null;
        try
        {
            var semWait = effectiveTimeout == Timeout.InfiniteTimeSpan
                ? Timeout.InfiniteTimeSpan
                : TimeSpan.FromMilliseconds(Math.Max(0, (deadline - DateTime.UtcNow).TotalMilliseconds));
            if (!semaphore.Wait(semWait))
            {
                throw new IOException("Another client update transaction is already in progress.");
            }

            acquiredSemaphore = true;
            var lockPath = LockFilePath(fullClientDir);
            while (true)
            {
                try
                {
                    lockStream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                    break;
                }
                catch (IOException) when (DateTime.UtcNow < deadline)
                {
                    Thread.Sleep(25);
                }
                catch (IOException)
                {
                    throw new IOException("Another client update transaction is already in progress.");
                }
            }

            return new UpdateLockHandle(semaphore, lockStream);
        }
        catch
        {
            lockStream?.Dispose();
            if (acquiredSemaphore)
            {
                semaphore.Release();
            }

            throw;
        }
    }

    /// <summary>Reads the durable update journal for <paramref name="clientDir"/>, or <see langword="null"/> if absent or invalid.</summary>
    /// <param name="clientDir">Root directory of the client installation.</param>
    public static ClientUpdateJournal? TryReadJournal(string clientDir)
    {
        var path = JournalPath(clientDir);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(path, Encoding.UTF8);
            var parsed = JsonSerializer.Deserialize<ClientUpdateJournal>(json, JournalJsonOptions);
            return parsed is { SchemaVersion: JournalSchemaVersion } ? parsed : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Atomically persists <paramref name="journal"/> using write-through storage.</summary>
    /// <param name="clientDir">Root directory of the client installation.</param>
    /// <param name="journal">Updated transaction journal snapshot to persist.</param>
    public static void WriteJournalAtomic(string clientDir, ClientUpdateJournal journal)
    {
        var fullClientDir = Path.GetFullPath(clientDir);
        var stagingContainer = StagingContainerDir(fullClientDir);
        Directory.CreateDirectory(stagingContainer);
        ThrowIfReparsePointInTree(fullClientDir, stagingContainer);

        var journalPath = JournalPath(fullClientDir);
        ThrowIfReparsePointInTree(fullClientDir, journalPath);

        var updated = journal with { UpdatedUtc = DateTimeOffset.UtcNow };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(updated, JournalJsonOptions);
        var tmp = journalPath + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            fs.Write(bytes, 0, bytes.Length);
            fs.Flush(flushToDisk: true);
        }

        File.Move(tmp, journalPath, overwrite: true);
    }

    /// <summary>Deletes the durable journal file if it exists.</summary>
    /// <param name="clientDir">Root directory of the client installation.</param>
    public static void DeleteJournalIfExists(string clientDir)
    {
        TryDeleteFile(JournalPath(clientDir));
    }

    /// <summary>Returns whether a previous rollback failed and requires recovery before launch.</summary>
    /// <param name="clientDir">Root directory of the client installation.</param>
    public static bool IsRecoveryRequired(string clientDir)
    {
        var journal = TryReadJournal(clientDir);
        return journal?.State == ClientUpdateState.RecoveryRequired;
    }

    /// <summary>Copies existing version stamp files to <paramref name="versionBackupDir"/> and records pre-update existence.</summary>
    /// <param name="clientDir">Root directory of the client installation.</param>
    /// <param name="versionBackupDir">Staging directory where previous version stamps are archived.</param>
    public static List<ClientVersionBackupEntry> BackupVersionMarkers(string clientDir, string versionBackupDir)
    {
        var fullClientDir = Path.GetFullPath(clientDir);
        Directory.CreateDirectory(versionBackupDir);
        string[] candidates =
        {
            ClientHostUpdater.VersionFileName,
            ClientHostUpdater.LegacyClientVersionFileName,
            ClientHostUpdater.ReleaseVersionFileName,
            $"game/{ClientHostUpdater.ReleaseVersionFileName}",
        };

        var backups = new List<ClientVersionBackupEntry>(candidates.Length);
        foreach (var rel in candidates)
        {
            var src = Path.Combine(fullClientDir, rel.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(src))
            {
                var dst = Path.Combine(versionBackupDir, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                File.Copy(src, dst, overwrite: true);
                backups.Add(new ClientVersionBackupEntry(rel, ExistedBefore: true, dst));
            }
            else
            {
                backups.Add(new ClientVersionBackupEntry(rel, ExistedBefore: false, BackupPath: null));
            }
        }

        return backups;
    }

    /// <summary>Restores previously backed-up version markers or removes newly created ones on rollback.</summary>
    /// <param name="clientDir">Root directory of the client installation.</param>
    /// <param name="versionBackups">Recorded version marker backup snapshots, if any.</param>
    /// <param name="previousVersion">Fallback version string when backup metadata is unavailable.</param>
    public static void RestoreVersionMarkers(string clientDir, IReadOnlyList<ClientVersionBackupEntry>? versionBackups, string previousVersion)
    {
        if (versionBackups is { Count: > 0 })
        {
            var fullClientDir = Path.GetFullPath(clientDir);
            foreach (var entry in versionBackups)
            {
                var target = Path.Combine(fullClientDir, entry.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                if (entry.ExistedBefore && !string.IsNullOrWhiteSpace(entry.BackupPath) && File.Exists(entry.BackupPath))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(entry.BackupPath, target, overwrite: true);
                }
                else if (!entry.ExistedBefore && File.Exists(target))
                {
                    File.Delete(target);
                }
            }

            return;
        }

        if (!string.IsNullOrWhiteSpace(previousVersion) && !string.Equals(previousVersion, "0.0.0", StringComparison.Ordinal))
        {
            ClientHostUpdater.WriteLocalVersionFiles(clientDir, previousVersion);
        }
    }

    /// <summary>Idempotently rolls back modified or added files in reverse order while preserving evidence on failure.</summary>
    /// <param name="journal">Transaction journal describing backed-up and applied entries.</param>
    /// <param name="error">Error detail when rollback fails and preserves recovery evidence.</param>
    public static bool TryRollbackJournal(ClientUpdateJournal journal, out string? error)
    {
        error = null;
        var current = journal with { State = ClientUpdateState.RollingBack };
        WriteJournalAtomic(journal.ClientDir, current);

        try
        {
            FaultInjectionForTests?.Invoke(ClientUpdateCheckpoint.BeforeRollbackRestore, journal.ClientDir);

            var files = current.Files.ToList();
            for (var i = files.Count - 1; i >= 0; i--)
            {
                var entry = files[i];
                if (entry.RolledBack)
                {
                    continue;
                }

                if (ShouldPreserveUserTarget(entry.RelativePath, entry.TargetPath))
                {
                    files[i] = entry with { RolledBack = true };
                    continue;
                }

                ThrowIfReparsePointInTree(journal.ClientDir, entry.TargetPath);
                if (entry.TargetExistedBefore)
                {
                    if (!string.IsNullOrWhiteSpace(entry.BackupPath) && File.Exists(entry.BackupPath))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(entry.TargetPath)!);
                        File.Move(entry.BackupPath, entry.TargetPath, overwrite: true);
                    }
                    else if (!File.Exists(entry.TargetPath))
                    {
                        throw new FileNotFoundException($"Missing rollback backup for '{entry.RelativePath}'.", entry.BackupPath);
                    }
                }
                else if (File.Exists(entry.TargetPath))
                {
                    File.Delete(entry.TargetPath);
                }

                files[i] = entry with { RolledBack = true };
                current = current with { Files = files };
                WriteJournalAtomic(journal.ClientDir, current);

                if (i == files.Count - 1 && files.Count > 1)
                {
                    FaultInjectionForTests?.Invoke(ClientUpdateCheckpoint.MidRollbackAfterFirstRestore, journal.ClientDir);
                }
            }

            RestoreVersionMarkers(journal.ClientDir, current.VersionBackups, current.PreviousVersion);
            current = current with { State = ClientUpdateState.Failed, LastError = journal.LastError };
            WriteJournalAtomic(journal.ClientDir, current);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            var recovery = current with
            {
                State = ClientUpdateState.RecoveryRequired,
                LastError = ex.Message,
            };
            try
            {
                WriteJournalAtomic(journal.ClientDir, recovery);
            }
            catch
            {
                // Preserve whatever journal/backup already exists on disk.
            }

            return false;
        }
    }

    /// <summary>Recovers interrupted updates or finalizes health checking for runner handoffs on startup.</summary>
    /// <param name="clientDir">Root directory of the client installation.</param>
    public static ClientUpdateRecoveryResult RecoverOnStartup(string clientDir)
    {
        var fullClientDir = Path.GetFullPath(clientDir);
        if (!Directory.Exists(fullClientDir))
        {
            return new ClientUpdateRecoveryResult(ClientUpdateState.Committed, false, false, false, "0.0.0", null, null, null);
        }

        using var lockHandle = AcquireUpdateLock(fullClientDir, TimeSpan.FromSeconds(5));
        var journal = TryReadJournal(fullClientDir);
        if (journal is null)
        {
            CleanupCompletedJobFolders(fullClientDir, preserveJobRoot: null);
            var localVer = ClientHostUpdater.ReadLocalVersion(fullClientDir);
            return new ClientUpdateRecoveryResult(ClientUpdateState.Committed, false, false, false, localVer, null, null, null);
        }

        switch (journal.State)
        {
            case ClientUpdateState.Checking:
            case ClientUpdateState.Downloading:
            case ClientUpdateState.Staged:
            case ClientUpdateState.Verified:
            case ClientUpdateState.Failed:
            case ClientUpdateState.Committed:
                if (journal.State != ClientUpdateState.Committed)
                {
                    ClientHostUpdater.KeepFinishedDownloads(fullClientDir, journal.StagingRoot);
                }

                DeleteJournalIfExists(fullClientDir);
                CleanupCompletedJobFolders(fullClientDir, preserveJobRoot: null);
                return new ClientUpdateRecoveryResult(
                    ClientUpdateState.Committed,
                    false,
                    false,
                    false,
                    ClientHostUpdater.ReadLocalVersion(fullClientDir),
                    journal.RelaunchServerKey,
                    journal.RelaunchSeason,
                    null);

            case ClientUpdateState.RestartPending:
                if (VerifyHealthAfterRunnerCommit(journal))
                {
                    var committed = journal with { State = ClientUpdateState.Committed, LastError = null };
                    WriteJournalAtomic(fullClientDir, committed);
                    WriteLastUpdateStatus(fullClientDir, ok: true, journal.TargetVersion, error: null, ClientUpdateState.Committed);
                    DeleteJournalIfExists(fullClientDir);
                    CleanupCompletedJobFolders(fullClientDir, preserveJobRoot: null);
                    ClientHostUpdater.PruneDownloadResumeCache(fullClientDir, clearAll: true);
                    return new ClientUpdateRecoveryResult(
                        ClientUpdateState.Committed,
                        false,
                        false,
                        true,
                        ClientHostUpdater.ReadLocalVersion(fullClientDir),
                        journal.RelaunchServerKey,
                        journal.RelaunchSeason,
                        null);
                }

                // Runner is actively waiting on parent exit or swapping staged files: do not block 5s, roll back, or stamp Failed.
                // Guard against OS PID reuse after power loss/reboot by validating runner process name and start time.
                if (IsExpectedLiveRunner(journal))
                {
                    return new ClientUpdateRecoveryResult(
                        ClientUpdateState.RestartPending,
                        RecoveryRequired: false,
                        WasRolledBack: false,
                        WasCompletedCommit: false,
                        ClientHostUpdater.ReadLocalVersion(fullClientDir),
                        journal.RelaunchServerKey,
                        journal.RelaunchSeason,
                        null);
                }

                // Runner exited, crashed, or PID was reused before completing commit -> fall through to rollback!
                goto case ClientUpdateState.Applying;

            case ClientUpdateState.HealthChecking:
                if (IsExpectedLiveRunner(journal) && !VerifyHealthAfterRunnerCommit(journal) && journal.RunnerPid is { } healthPid)
                {
                    WaitForRunnerBriefly(healthPid, TimeSpan.FromSeconds(5));
                    journal = TryReadJournal(fullClientDir) ?? journal;
                }

                if (VerifyHealthAfterRunnerCommit(journal))
                {
                    var committed = journal with { State = ClientUpdateState.Committed, LastError = null };
                    WriteJournalAtomic(fullClientDir, committed);
                    WriteLastUpdateStatus(fullClientDir, ok: true, journal.TargetVersion, error: null, ClientUpdateState.Committed);
                    DeleteJournalIfExists(fullClientDir);
                    CleanupCompletedJobFolders(fullClientDir, preserveJobRoot: null);
                    ClientHostUpdater.PruneDownloadResumeCache(fullClientDir, clearAll: true);
                    return new ClientUpdateRecoveryResult(
                        ClientUpdateState.Committed,
                        false,
                        false,
                        true,
                        ClientHostUpdater.ReadLocalVersion(fullClientDir),
                        journal.RelaunchServerKey,
                        journal.RelaunchSeason,
                        null);
                }

                // Runner exited or crashed before completing a consistent commit -> fall through to rollback!
                goto case ClientUpdateState.Applying;

            case ClientUpdateState.Applying:
            case ClientUpdateState.RollingBack:
            case ClientUpdateState.RecoveryRequired:
                if (TryRollbackJournal(journal, out var rbError))
                {
                    WriteLastUpdateStatus(fullClientDir, ok: false, journal.PreviousVersion, journal.LastError ?? "Recovered interrupted update.", ClientUpdateState.Failed);
                    ClientHostUpdater.KeepFinishedDownloads(fullClientDir, journal.StagingRoot);
                    DeleteJournalIfExists(fullClientDir);
                    CleanupCompletedJobFolders(fullClientDir, preserveJobRoot: null);
                    return new ClientUpdateRecoveryResult(
                        ClientUpdateState.Failed,
                        false,
                        true,
                        false,
                        ClientHostUpdater.ReadLocalVersion(fullClientDir),
                        journal.RelaunchServerKey,
                        journal.RelaunchSeason,
                        journal.LastError ?? "Interrupted update was rolled back safely.");
                }

                // Preserve backupDir and journal.json intact when rollback fails.
                WriteLastUpdateStatus(fullClientDir, ok: false, journal.PreviousVersion, rbError, ClientUpdateState.RecoveryRequired);
                return new ClientUpdateRecoveryResult(
                    ClientUpdateState.RecoveryRequired,
                    true,
                    false,
                    false,
                    ClientHostUpdater.ReadLocalVersion(fullClientDir),
                    journal.RelaunchServerKey,
                    journal.RelaunchSeason,
                    rbError ?? "Client update recovery is required before launching.");

            default:
                return new ClientUpdateRecoveryResult(
                    ClientUpdateState.RecoveryRequired,
                    true,
                    false,
                    false,
                    ClientHostUpdater.ReadLocalVersion(fullClientDir),
                    journal.RelaunchServerKey,
                    journal.RelaunchSeason,
                    "Unknown client update journal state.");
        }
    }

    /// <summary>Best-effort records the latest completed or failed update outcome for diagnostic correlation.</summary>
    /// <param name="clientDir">Root directory of the client installation.</param>
    /// <param name="ok">Whether the transaction succeeded.</param>
    /// <param name="version">Effective version recorded for the status entry.</param>
    /// <param name="error">Optional error description on failure.</param>
    /// <param name="state">Final transaction state.</param>
    public static void WriteLastUpdateStatus(string clientDir, bool ok, string version, string? error, ClientUpdateState state)
    {
        try
        {
            var statusPath = Path.Combine(clientDir, ".hnmo-update-last.json");
            var payload = JsonSerializer.Serialize(new
            {
                ok,
                version,
                error,
                state = state.ToString(),
                utc = DateTimeOffset.UtcNow,
            });
            var tmp = statusPath + ".tmp";
            File.WriteAllText(tmp, payload, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tmp, statusPath, overwrite: true);
        }
        catch
        {
            // Best-effort status recording only.
        }
    }

    /// <summary>Deletes completed or stale staging job folders without deleting active or recovery-required evidence.</summary>
    /// <param name="clientDir">Root directory of the client installation.</param>
    /// <param name="preserveJobRoot">Optional active transaction directory to retain.</param>
    public static void CleanupCompletedJobFolders(string clientDir, string? preserveJobRoot)
    {
        try
        {
            var stagingRoot = StagingContainerDir(clientDir);
            if (!Directory.Exists(stagingRoot))
            {
                return;
            }

            var journal = TryReadJournal(clientDir);
            if (journal is { State: ClientUpdateState.Applying or ClientUpdateState.RollingBack or ClientUpdateState.RecoveryRequired or ClientUpdateState.RestartPending or ClientUpdateState.HealthChecking })
            {
                preserveJobRoot ??= journal.StagingRoot;
            }

            foreach (var dir in Directory.EnumerateDirectories(stagingRoot))
            {
                var fullDir = Path.GetFullPath(dir);
                if (string.Equals(Path.GetFileName(fullDir), ClientHostUpdater.DownloadResumeCacheFolderName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(preserveJobRoot)
                    && string.Equals(fullDir, Path.GetFullPath(preserveJobRoot), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (File.Exists(Path.Combine(fullDir, "client-update-plan.json")))
                {
                    continue;
                }

                TryDeleteDirectory(fullDir);
            }

            ClientHostUpdater.PruneDownloadResumeCache(clientDir);
        }
        catch
        {
            // Non-critical cleanup.
        }
    }

    /// <summary>Deletes a file if present, suppressing non-fatal I/O errors during best-effort cleanup.</summary>
    /// <param name="path">Target file path to delete.</param>
    public static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }

    /// <summary>Deletes a directory recursively if present, suppressing non-fatal I/O errors during best-effort cleanup.</summary>
    /// <param name="path">Target directory path to remove recursively.</param>
    public static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
        }
    }

    private static bool VerifyHealthAfterRunnerCommit(ClientUpdateJournal journal)
    {
        try
        {
            var versionInfo = ClientHostUpdater.ReadLocalVersionInfo(journal.ClientDir);
            if (versionInfo.HasConflict
                || ClientHostUpdater.CompareVersions(versionInfo.Version, journal.TargetVersion) != 0)
            {
                return false;
            }

            foreach (var entry in journal.Files)
            {
                if (ShouldPreserveUserTarget(entry.RelativePath, entry.TargetPath))
                {
                    continue;
                }

                if (!File.Exists(entry.TargetPath))
                {
                    return false;
                }

                var actualSha = ClientHostUpdater.ComputeFileSha256(entry.TargetPath);
                if (!string.Equals(actualSha, entry.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsSinglePathReparsePoint(string path)
    {
        try
        {
            if (File.Exists(path) || Directory.Exists(path))
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                {
                    return true;
                }

                if (File.Exists(path) && File.ResolveLinkTarget(path, returnFinalTarget: false) is not null)
                {
                    return true;
                }

                if (Directory.Exists(path) && Directory.ResolveLinkTarget(path, returnFinalTarget: false) is not null)
                {
                    return true;
                }
            }

            return false;
        }
        catch
        {
            return true;
        }
    }

    private static bool IsExpectedLiveRunner(ClientUpdateJournal journal)
    {
        if (journal.RunnerPid is not { } pid || pid <= 0 || pid == Environment.ProcessId)
        {
            return false;
        }

        try
        {
            using var proc = Process.GetProcessById(pid);
            if (proc.HasExited)
            {
                return false;
            }

            var actualName = proc.ProcessName;
            var actualStartUtc = proc.StartTime.ToUniversalTime();

            if (!string.IsNullOrWhiteSpace(journal.RunnerProcessName)
                && !string.Equals(actualName, journal.RunnerProcessName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (journal.RunnerStartTimeUtcTicks is { } recordedStartTicks and > 0)
            {
                return Math.Abs(actualStartUtc.Ticks - recordedStartTicks) <= TimeSpan.FromSeconds(5).Ticks;
            }

            // Legacy journal without explicit runner start ticks: reject processes started long before or after journal update (PID reuse after crash/reboot).
            var updatedUtc = journal.UpdatedUtc.UtcDateTime;
            return actualStartUtc >= updatedUtc - TimeSpan.FromMinutes(2)
                && actualStartUtc <= updatedUtc + TimeSpan.FromMinutes(2);
        }
        catch
        {
            return false;
        }
    }

    private static void WaitForRunnerBriefly(int pid, TimeSpan timeout)
    {
        try
        {
            using var proc = Process.GetProcessById(pid);
            proc.WaitForExit((int)Math.Clamp(timeout.TotalMilliseconds, 100, 10_000));
        }
        catch
        {
        }
    }

    private sealed class UpdateLockHandle(SemaphoreSlim semaphore, FileStream lockStream) : IAsyncDisposable, IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this._disposed, 1) != 0)
            {
                return;
            }

            try
            {
                lockStream.Dispose();
            }
            catch
            {
            }

            semaphore.Release();
        }

        public ValueTask DisposeAsync()
        {
            this.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

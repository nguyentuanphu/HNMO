// <copyright file="HostUpdateJournal.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HNMO.Web;

/// <summary>Phases recorded in <c>data/updates/journal.json</c> for crash-safe update &amp; rollback.</summary>
internal static class HostUpdateJournalPhases
{
    public const string PreSwap = "pre_swap";
    public const string Swapped = "swapped";
    public const string Verifying = "verifying";
    public const string Committed = "committed";
    public const string RolledBack = "rolled_back";
    public const string FailedPreSwap = "failed_pre_swap";
}

/// <summary>Durable state written to <c>data/updates/journal.json</c>.</summary>
internal sealed record HostUpdateJournalEntry(
    string Phase,
    string FromVersion,
    string ToVersion,
    string BackupPath,
    string BackupSha256,
    bool DbMigrationStarted,
    DateTimeOffset UpdatedUtc,
    string? LastError = null);

/// <summary>Snapshot of table row counts used for post-update data parity verification.</summary>
internal sealed record HostDataParitySnapshot(long AccountCount, long CharacterCount, long ItemCount);

/// <summary>Outcome of an atomic swap or rollback operation.</summary>
internal sealed record HostUpdateSwapOutcome(
    bool Succeeded,
    bool RolledBack,
    string Phase,
    string MessageEn,
    string MessageVi);

/// <summary>
/// Crash-safe update journal, pre-update backup verification, atomic <c>app/</c> &lt;-&gt; <c>app.prev/</c> swap,
/// anti-rollback watermark, and automatic rollback coordinator (<c>04-one-click-safe-auto-update.md</c>).
/// </summary>
internal static class HostUpdateJournal
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>Verifies that <paramref name="candidatePublishedUtc"/> does not violate the anti-rollback watermark.</summary>
    public static bool CheckAntiRollbackWatermark(string updatesDir, DateTimeOffset candidatePublishedUtc)
    {
        string watermarkPath = Path.Combine(updatesDir, "watermark.txt");
        if (!File.Exists(watermarkPath))
        {
            return true;
        }

        string raw = File.ReadAllText(watermarkPath).Trim();
        if (DateTimeOffset.TryParse(raw, out var lastAccepted))
        {
            return candidatePublishedUtc >= lastAccepted;
        }

        return true;
    }

    /// <summary>Persists the newest accepted manifest timestamp watermark.</summary>
    public static void UpdateWatermark(string updatesDir, DateTimeOffset acceptedPublishedUtc)
    {
        Directory.CreateDirectory(updatesDir);
        File.WriteAllText(Path.Combine(updatesDir, "watermark.txt"), acceptedPublishedUtc.ToString("O"));
    }

    /// <summary>Verifies a pre-update <c>.hnmo</c> backup exists, is non-empty, and returns its SHA-256 hex digest.</summary>
    public static async Task<(bool Valid, string Sha256, string? Error)> VerifyPreUpdateBackupAsync(
        string backupPath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(backupPath) || !File.Exists(backupPath))
        {
            return (false, string.Empty, "Pre-update backup file was not created.");
        }

        var info = new FileInfo(backupPath);
        if (info.Length <= 0)
        {
            return (false, string.Empty, "Pre-update backup file is empty.");
        }

        await using var fs = File.OpenRead(backupPath);
        byte[] hash = await SHA256.HashDataAsync(fs, cancellationToken).ConfigureAwait(false);
        return (true, Convert.ToHexString(hash).ToLowerInvariant(), null);
    }

    /// <summary>Verifies post-update account/character/item counts did not shrink.</summary>
    public static bool CheckDataParity(HostDataParitySnapshot before, HostDataParitySnapshot after)
        => after.AccountCount >= before.AccountCount
           && after.CharacterCount >= before.CharacterCount
           && after.ItemCount >= before.ItemCount;

    /// <summary>Reads <c>data/updates/journal.json</c> if present.</summary>
    public static HostUpdateJournalEntry? ReadJournal(string updatesDir)
    {
        string path = Path.Combine(updatesDir, "journal.json");
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<HostUpdateJournalEntry>(File.ReadAllText(path));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Writes <c>data/updates/journal.json</c> atomically.</summary>
    public static void WriteJournal(string updatesDir, HostUpdateJournalEntry entry)
    {
        Directory.CreateDirectory(updatesDir);
        string path = Path.Combine(updatesDir, "journal.json");
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(entry, JsonOptions), Encoding.UTF8);
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Writes <c>data/updates/last.json</c> with structured EN/VI status.</summary>
    public static void WriteLastResult(string updatesDir, string status, string version, string messageEn, string messageVi)
    {
        Directory.CreateDirectory(updatesDir);
        string path = Path.Combine(updatesDir, "last.json");
        string payload = JsonSerializer.Serialize(new
        {
            status,
            version,
            messageEn,
            messageVi,
            updatedUtc = DateTimeOffset.UtcNow,
        }, JsonOptions);
        File.WriteAllText(path, payload, Encoding.UTF8);
    }

    /// <summary>
    /// Executes an atomic <c>app/</c> swap from <paramref name="appNextDir"/> (preserving <c>data/</c> untouched),
    /// verifies post-swap health &amp; data parity, and automatically rolls back to <c>app.prev/</c> (+ DB restore
    /// callback if <paramref name="dbMigrationStarted"/>) on any failure.
    /// </summary>
    public static Task<HostUpdateSwapOutcome> ApplyAndVerifyAsync(
        string rootDir,
        string updatesDir,
        string appNextDir,
        string fromVersion,
        string toVersion,
        string backupPath,
        Func<CancellationToken, Task<bool>> verifyReadinessAsync,
        Func<CancellationToken, Task<bool>>? restoreBackupAsync = null,
        bool dbMigrationStarted = false,
        CancellationToken cancellationToken = default)
        => ApplyAndVerifyInternalAsync(
            rootDir,
            updatesDir,
            appNextDir,
            fromVersion,
            toVersion,
            backupPath,
            verifyReadinessAsync,
            restoreBackupAsync,
            dbMigrationStarted,
            moveDirectory: null,
            rollbackRetryBudget: null,
            cancellationToken);

    internal static async Task<HostUpdateSwapOutcome> ApplyAndVerifyInternalAsync(
        string rootDir,
        string updatesDir,
        string appNextDir,
        string fromVersion,
        string toVersion,
        string backupPath,
        Func<CancellationToken, Task<bool>> verifyReadinessAsync,
        Func<CancellationToken, Task<bool>>? restoreBackupAsync = null,
        bool dbMigrationStarted = false,
        Action<string, string>? moveDirectory = null,
        TimeSpan? rollbackRetryBudget = null,
        CancellationToken cancellationToken = default)
    {
        var (backupValid, backupSha256, backupError) = await VerifyPreUpdateBackupAsync(backupPath, cancellationToken).ConfigureAwait(false);
        if (!backupValid)
        {
            WriteJournal(updatesDir, new HostUpdateJournalEntry(
                HostUpdateJournalPhases.FailedPreSwap,
                fromVersion,
                toVersion,
                backupPath,
                string.Empty,
                DbMigrationStarted: false,
                DateTimeOffset.UtcNow,
                backupError));
            WriteLastResult(updatesDir, "failed_pre_swap", fromVersion,
                $"Update aborted before stopping server: {backupError}",
                $"Đã hủy cập nhật trước khi dừng máy chủ: {backupError}");
            return new HostUpdateSwapOutcome(
                Succeeded: false,
                RolledBack: false,
                HostUpdateJournalPhases.FailedPreSwap,
                $"Pre-update backup failed ({backupError}); live server untouched.",
                $"Sao lưu trước cập nhật thất bại ({backupError}); máy chủ đang chạy không bị ảnh hưởng.");
        }

        string appDir = Path.Combine(rootDir, "app");
        string appPrevDir = Path.Combine(rootDir, "app.prev");
        string appFailedDir = Path.Combine(rootDir, $"app.failed-{toVersion}");
        string lockFile = Path.Combine(updatesDir, "update.lock");
        TimeSpan retryBudget = rollbackRetryBudget ?? TimeSpan.FromSeconds(15);

        Directory.CreateDirectory(updatesDir);
        await File.WriteAllTextAsync(lockFile, $"{fromVersion}->{toVersion}", cancellationToken).ConfigureAwait(false);

        try
        {
            WriteJournal(updatesDir, new HostUpdateJournalEntry(
                HostUpdateJournalPhases.PreSwap,
                fromVersion,
                toVersion,
                backupPath,
                backupSha256,
                dbMigrationStarted,
                DateTimeOffset.UtcNow));

            if (Directory.Exists(appPrevDir))
            {
                Directory.Delete(appPrevDir, recursive: true);
            }

            if (Directory.Exists(appDir))
            {
                Directory.Move(appDir, appPrevDir);
            }

            try
            {
                MoveDirectory(appNextDir, appDir, moveDirectory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Each rollback step runs on its own with growing lock retries so journal & result are always written.
                string? moveBackError = null;
                if (!Directory.Exists(appDir) && Directory.Exists(appPrevDir))
                {
                    moveBackError = await TryMoveDirectoryWithRetriesAsync(appPrevDir, appDir, retryBudget, moveDirectory).ConfigureAwait(false);
                }

                string journalNote = moveBackError is null
                    ? $"The new version could not be put in place: {ex.GetType().Name}"
                    : $"The new version could not be put in place ({ex.GetType().Name}); could not rename the folder {appPrevDir} to {appDir} ({moveBackError}).";
                WriteJournal(updatesDir, new HostUpdateJournalEntry(
                    HostUpdateJournalPhases.RolledBack,
                    fromVersion,
                    toVersion,
                    backupPath,
                    backupSha256,
                    dbMigrationStarted,
                    DateTimeOffset.UtcNow,
                    journalNote));
                string notPlacedEn = moveBackError is null
                    ? "The new version could not be put in place; the old version is back and your data is unchanged."
                    : $"The new version could not be put in place and the old folder could not be moved back; rename the folder {appPrevDir} to {appDir} (or rename the folder app.prev to app) before starting.";
                string notPlacedVi = moveBackError is null
                    ? "Không đưa được phiên bản mới vào chỗ; đã trả lại phiên bản cũ, dữ liệu của bạn không đổi."
                    : $"Không đưa được phiên bản mới vào chỗ và không chuyển lại được thư mục cũ; hãy đổi tên thư mục {appPrevDir} thành {appDir} (đổi tên thư mục app.prev thành app) trước khi mở lại.";
                WriteLastResult(updatesDir, "rolled_back", fromVersion, notPlacedEn, notPlacedVi);
                return new HostUpdateSwapOutcome(false, true, HostUpdateJournalPhases.RolledBack, notPlacedEn, notPlacedVi);
            }

            WriteJournal(updatesDir, new HostUpdateJournalEntry(
                HostUpdateJournalPhases.Verifying,
                fromVersion,
                toVersion,
                backupPath,
                backupSha256,
                dbMigrationStarted,
                DateTimeOffset.UtcNow));

            bool healthy = false;
            try
            {
                healthy = await verifyReadinessAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                healthy = false;
            }

            if (healthy)
            {
                WriteJournal(updatesDir, new HostUpdateJournalEntry(
                    HostUpdateJournalPhases.Committed,
                    fromVersion,
                    toVersion,
                    backupPath,
                    backupSha256,
                    dbMigrationStarted,
                    DateTimeOffset.UtcNow));
                WriteLastResult(updatesDir, "ok", toVersion,
                    $"Updated safely to {toVersion}.",
                    $"Đã cập nhật an toàn lên {toVersion}.");
                return new HostUpdateSwapOutcome(
                    Succeeded: true,
                    RolledBack: false,
                    HostUpdateJournalPhases.Committed,
                    $"Updated safely to {toVersion}.",
                    $"Đã cập nhật an toàn lên {toVersion}.");
            }

            // Post-swap health check failed -> automatic rollback (each step isolated with growing lock retries).
            if (Directory.Exists(appFailedDir))
            {
                _ = await TryDeleteDirectoryWithRetriesAsync(appFailedDir, retryBudget).ConfigureAwait(false);
            }

            if (Directory.Exists(appDir))
            {
                _ = await TryMoveDirectoryWithRetriesAsync(appDir, appFailedDir, retryBudget, moveDirectory).ConfigureAwait(false);
            }

            string? movePrevError = null;
            if (Directory.Exists(appPrevDir))
            {
                movePrevError = await TryMoveDirectoryWithRetriesAsync(appPrevDir, appDir, retryBudget, moveDirectory).ConfigureAwait(false);
            }

            // The way back is finished even when the update was cancelled, and only says what really happened to the data.
            var restored = false;
            string? restoreError = null;
            if (dbMigrationStarted)
            {
                try
                {
                    restored = restoreBackupAsync is not null && await restoreBackupAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    restoreError = ex.GetType().Name;
                }
            }

            var (rolledBackEn, rolledBackVi) = movePrevError is not null
                ? !dbMigrationStarted
                    ? ($"Update rolled back, but the old folder could not be moved back; rename the folder {appPrevDir} to {appDir} (rename the folder app.prev to app) before starting.", $"Đã hoàn tác cập nhật nhưng không chuyển lại được thư mục cũ; hãy đổi tên thư mục {appPrevDir} thành {appDir} (đổi tên thư mục app.prev thành app) trước khi mở lại.")
                    : restored
                        ? ($"Update rolled back and your data was restored, but the old folder could not be moved back; rename the folder {appPrevDir} to {appDir} (rename the folder app.prev to app) before starting.", $"Đã hoàn tác cập nhật và khôi phục dữ liệu, nhưng không chuyển lại được thư mục cũ; hãy đổi tên thư mục {appPrevDir} thành {appDir} (đổi tên thư mục app.prev thành app) trước khi mở lại.")
                        : ($"Update rolled back, but your data could NOT be restored and the old folder could not be moved back; restore the backup and rename the folder {appPrevDir} to {appDir} (rename the folder app.prev to app) before starting.", $"Đã hoàn tác cập nhật nhưng CHƯA khôi phục được dữ liệu và không chuyển lại được thư mục cũ; hãy khôi phục bản sao lưu và đổi tên thư mục {appPrevDir} thành {appDir} (đổi tên thư mục app.prev thành app) trước khi mở máy chủ.")
                : !dbMigrationStarted
                    ? ("Update rolled back; the old version is back.", "Đã hoàn tác cập nhật; phiên bản cũ đã trở lại.")
                    : restored
                        ? ("Update rolled back safely; your data was restored.", "Cập nhật đã được hoàn tác an toàn; dữ liệu của bạn đã được khôi phục.")
                        : ("Update rolled back, but your data could NOT be restored. Restore the backup before you start the server.", "Đã hoàn tác cập nhật nhưng CHƯA khôi phục được dữ liệu. Hãy khôi phục bản sao lưu trước khi mở máy chủ.");

            var journalError = movePrevError is not null
                ? $"Post-swap readiness check failed; could not rename the folder {appPrevDir} to {appDir} ({movePrevError})."
                : dbMigrationStarted && !restored
                    ? $"Post-swap readiness check failed; the backup was not restored ({restoreError ?? "no success"})."
                    : "Post-swap readiness check failed.";

            WriteJournal(updatesDir, new HostUpdateJournalEntry(
                HostUpdateJournalPhases.RolledBack,
                fromVersion,
                toVersion,
                backupPath,
                backupSha256,
                dbMigrationStarted,
                DateTimeOffset.UtcNow,
                journalError));
            WriteLastResult(updatesDir, "rolled_back", fromVersion,
                rolledBackEn,
                rolledBackVi);

            return new HostUpdateSwapOutcome(
                Succeeded: false,
                RolledBack: true,
                HostUpdateJournalPhases.RolledBack,
                rolledBackEn,
                rolledBackVi);
        }
        finally
        {
            try
            {
                if (File.Exists(lockFile))
                {
                    File.Delete(lockFile);
                }
            }
            catch
            {
                // Best-effort lock release.
            }
        }
    }

    private static void MoveDirectory(string sourceDir, string destDir, Action<string, string>? moveDirectory)
    {
        if (moveDirectory is not null)
        {
            moveDirectory(sourceDir, destDir);
            return;
        }

        Directory.Move(sourceDir, destDir);
    }

    private static Task<string?> TryMoveDirectoryWithRetriesAsync(
        string sourceDir,
        string destDir,
        TimeSpan retryBudget,
        Action<string, string>? moveDirectory)
        => RetryIoAsync(() => MoveDirectory(sourceDir, destDir, moveDirectory), retryBudget);

    private static Task<string?> TryDeleteDirectoryWithRetriesAsync(string dir, TimeSpan retryBudget)
        => RetryIoAsync(() => Directory.Delete(dir, recursive: true), retryBudget);

    private static async Task<string?> RetryIoAsync(Action action, TimeSpan retryBudget)
    {
        var started = DateTimeOffset.UtcNow;
        int pauseMs = 100;
        while (true)
        {
            try
            {
                action();
                return null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                TimeSpan remaining = retryBudget - (DateTimeOffset.UtcNow - started);
                if (remaining <= TimeSpan.Zero)
                {
                    return ex.GetType().Name;
                }

                int delayMs = (int)Math.Min(pauseMs, remaining.TotalMilliseconds);
                if (delayMs > 0)
                {
                    await Task.Delay(delayMs).ConfigureAwait(false);
                }

                pauseMs = Math.Min(pauseMs * 2, 1000);
            }
        }
    }
}

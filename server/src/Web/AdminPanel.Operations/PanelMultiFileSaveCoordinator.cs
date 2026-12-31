// <copyright file="PanelMultiFileSaveCoordinator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.IO;
using System.Text;

/// <summary>
/// Coordinates multi-file AdminPanel configuration saves (e.g., Realm config + Rates + Shop overrides)
/// so either every file commits atomically via temp-file + replace, or an error on any file cleanly
/// rolls back all earlier files to their pre-save snapshots with EN + VI error reporting.
/// </summary>
public static class PanelMultiFileSaveCoordinator
{
    /// <summary>Represents a single file update within a multi-file save transaction.</summary>
    /// <param name="FilePath">Target file path.</param>
    /// <param name="NewContent">UTF-8 content to write atomically.</param>
    public sealed record FileSaveEntry(string FilePath, string NewContent);

    /// <summary>Outcome of a multi-file atomic save transaction.</summary>
    /// <param name="Succeeded">Whether all files committed atomically.</param>
    /// <param name="FilesCommitted">Number of files in the final committed state (0 on rollback).</param>
    /// <param name="RolledBack">Whether earlier committed files were rolled back after a mid-transaction failure.</param>
    /// <param name="CommittedPaths">Paths committed on success (empty on failure/rollback).</param>
    /// <param name="FailedPath">The path that caused the failure, if any.</param>
    /// <param name="MessageEn">English summary or error message.</param>
    /// <param name="MessageVi">Vietnamese summary or error message.</param>
    public sealed record MultiFileSaveResult(
        bool Succeeded,
        int FilesCommitted,
        bool RolledBack,
        IReadOnlyList<string> CommittedPaths,
        string? FailedPath,
        string MessageEn,
        string MessageVi);

    private sealed record StagedFile(
        string TargetPath,
        string TempPath,
        bool ExistedBefore,
        byte[]? OriginalBytes);

    /// <summary>
    /// Executes an atomic multi-file save transaction. Stages all writes to temp files first,
    /// then replaces targets; if any replacement fails, rolls back all previously replaced targets.
    /// </summary>
    /// <param name="entries">Ordered list of file edits to commit together.</param>
    /// <returns>The transaction result with EN + VI messages.</returns>
    public static MultiFileSaveResult ExecuteTransaction(IReadOnlyList<FileSaveEntry> entries)
    {
        if (entries is null || entries.Count == 0)
        {
            return new MultiFileSaveResult(
                Succeeded: false,
                FilesCommitted: 0,
                RolledBack: false,
                CommittedPaths: [],
                FailedPath: null,
                MessageEn: "No files were provided for the save transaction.",
                MessageVi: "Không có tệp nào được cung cấp cho giao dịch lưu.");
        }

        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var staged = new List<StagedFile>(entries.Count);

        try
        {
            foreach (var entry in entries)
            {
                if (string.IsNullOrWhiteSpace(entry.FilePath))
                {
                    CleanupTempFiles(staged);
                    return new MultiFileSaveResult(
                        Succeeded: false,
                        FilesCommitted: 0,
                        RolledBack: false,
                        CommittedPaths: [],
                        FailedPath: entry.FilePath,
                        MessageEn: "A save target path cannot be empty.",
                        MessageVi: "Đường dẫn tệp lưu không được để trống.");
                }

                var fullPath = Path.GetFullPath(entry.FilePath);
                if (!seenPaths.Add(fullPath))
                {
                    CleanupTempFiles(staged);
                    return new MultiFileSaveResult(
                        Succeeded: false,
                        FilesCommitted: 0,
                        RolledBack: false,
                        CommittedPaths: [],
                        FailedPath: fullPath,
                        MessageEn: $"Duplicate target path '{Path.GetFileName(fullPath)}' in save transaction.",
                        MessageVi: $"Đường dẫn tệp '{Path.GetFileName(fullPath)}' bị trùng trong giao dịch lưu.");
                }

                var dir = Path.GetDirectoryName(fullPath)!;
                Directory.CreateDirectory(dir);

                var existedBefore = File.Exists(fullPath);
                var originalBytes = existedBefore ? File.ReadAllBytes(fullPath) : null;
                var tempPath = Path.Combine(dir, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

                var payload = Encoding.UTF8.GetBytes(entry.NewContent ?? string.Empty);
                using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(payload, 0, payload.Length);
                    fs.Flush(flushToDisk: true);
                }

                staged.Add(new StagedFile(fullPath, tempPath, existedBefore, originalBytes));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            CleanupTempFiles(staged);
            var failed = entries.FirstOrDefault()?.FilePath;
            return new MultiFileSaveResult(
                Succeeded: false,
                FilesCommitted: 0,
                RolledBack: false,
                CommittedPaths: [],
                FailedPath: failed,
                MessageEn: $"Could not stage temporary files ({ex.GetType().Name}); no target files were modified.",
                MessageVi: $"Không thể chuẩn bị tệp tạm ({ex.GetType().Name}); chưa có tệp đích nào bị thay đổi.");
        }

        var committed = new List<StagedFile>(staged.Count);
        foreach (var item in staged)
        {
            try
            {
                if (File.Exists(item.TargetPath) && (File.GetAttributes(item.TargetPath) & FileAttributes.ReadOnly) != 0)
                {
                    throw new UnauthorizedAccessException($"Target '{item.TargetPath}' is read-only.");
                }

                File.Move(item.TempPath, item.TargetPath, overwrite: true);
                committed.Add(item);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                CleanupTempFiles(staged);
                RollbackCommitted(committed);

                var failedName = Path.GetFileName(item.TargetPath);
                return new MultiFileSaveResult(
                    Succeeded: false,
                    FilesCommitted: 0,
                    RolledBack: committed.Count > 0,
                    CommittedPaths: [],
                    FailedPath: item.TargetPath,
                    MessageEn: $"Failed to save '{failedName}' ({ex.GetType().Name}); rolled back {committed.Count} earlier file(s) so no partial changes remain.",
                    MessageVi: $"Không thể lưu '{failedName}' ({ex.GetType().Name}); đã khôi phục {committed.Count} tệp trước đó để không còn thay đổi dở dang.");
            }
        }

        var committedPaths = committed.Select(c => c.TargetPath).ToList();
        return new MultiFileSaveResult(
            Succeeded: true,
            FilesCommitted: committedPaths.Count,
            RolledBack: false,
            CommittedPaths: committedPaths,
            FailedPath: null,
            MessageEn: $"Saved {committedPaths.Count} file(s) atomically.",
            MessageVi: $"Đã lưu đồng bộ {committedPaths.Count} tệp thành công.");
    }

    private static void RollbackCommitted(List<StagedFile> committed)
    {
        for (var i = committed.Count - 1; i >= 0; i--)
        {
            var item = committed[i];
            try
            {
                if (item.ExistedBefore && item.OriginalBytes is not null)
                {
                    var dir = Path.GetDirectoryName(item.TargetPath)!;
                    var rbTemp = Path.Combine(dir, $".{Path.GetFileName(item.TargetPath)}.rb.{Guid.NewGuid():N}.tmp");
                    using (var fs = new FileStream(rbTemp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        fs.Write(item.OriginalBytes, 0, item.OriginalBytes.Length);
                        fs.Flush(flushToDisk: true);
                    }

                    File.Move(rbTemp, item.TargetPath, overwrite: true);
                }
                else if (!item.ExistedBefore && File.Exists(item.TargetPath))
                {
                    File.Delete(item.TargetPath);
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                // Best-effort rollback on earlier files.
            }
        }
    }

    private static void CleanupTempFiles(List<StagedFile> staged)
    {
        foreach (var item in staged)
        {
            try
            {
                if (File.Exists(item.TempPath))
                {
                    File.Delete(item.TempPath);
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                // Best-effort temp cleanup.
            }
        }
    }
}

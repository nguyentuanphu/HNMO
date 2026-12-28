using System.IO;
using System.Text.Json;
using HNMO.Interfaces;

/// <summary>Why a backup failed, so the host gets one clear message instead of a generic error.</summary>
internal enum BackupFailureReason
{
    /// <summary>No specific cause was identified.</summary>
    Unknown = 0,

    /// <summary>The destination drive ran out of free space.</summary>
    DiskFull = 1,

    /// <summary>The process lacked permission to write to the backup or log folder.</summary>
    PermissionDenied = 2,

    /// <summary>The save or backup folder was missing or disconnected.</summary>
    FolderMissing = 3,

    /// <summary>PostgreSQL or <c>pg_dump</c> was busy, locked, or unreachable.</summary>
    DatabaseBusy = 4,

    /// <summary>The backup was cancelled before finishing.</summary>
    Cancelled = 5,
}

/// <summary>User-facing English and Vietnamese descriptions for a <see cref="BackupFailure"/>.</summary>
/// <param name="MessageEn">Summary in English.</param>
/// <param name="MessageVi">Summary in Vietnamese.</param>
/// <param name="ActionEn">Suggested next step in English.</param>
/// <param name="ActionVi">Suggested next step in Vietnamese.</param>
internal sealed record BackupFailureMessage(string MessageEn, string MessageVi, string ActionEn, string ActionVi);

/// <summary>A backup which left out the players' data or didn't come about at all.</summary>
/// <param name="At">When it failed first.</param>
/// <param name="Automatic">Whether HNMO made it by itself, so that nobody saw it fail.</param>
/// <param name="Reason">Why the backup failed.</param>
internal sealed record BackupFailure(DateTimeOffset At, bool Automatic, BackupFailureReason Reason = BackupFailureReason.Unknown);

/// <summary>
/// Remembers a failed backup until one works again, so that the host window can tell the host. It stays in save/logs, which no
/// backup holds: a restore never brings an old failure back.
/// </summary>
internal static class BackupAlarm
{
    private const int WinErrorDiskFull = unchecked((int)0x80070070);
    private const int WinErrorHandleDiskFull = unchecked((int)0x80070027);
    private const int UnixEnospc = 28;

    /// <summary>
    /// Notes a failure. One with the same cause which goes on is told once a day, not at each try. A note which can't be read or written never
    /// breaks the backup it is about.
    /// </summary>
    /// <param name="saveDir">The save folder.</param>
    /// <param name="automatic">Whether HNMO made the backup by itself.</param>
    /// <param name="now">The time of the failure.</param>
    /// <param name="reason">Why the backup failed.</param>
    public static void Failed(string saveDir, bool automatic, DateTimeOffset? now = null, BackupFailureReason reason = BackupFailureReason.Unknown)
    {
        var at = now ?? DateTimeOffset.UtcNow;
        if (Read(saveDir) is { } known && known.Automatic == automatic && known.Reason == reason && Day(known.At) == Day(at))
        {
            return;
        }

        try
        {
            var path = PathFor(saveDir);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(new BackupFailure(at, automatic, reason), BridgeJsonContext.Default.BackupFailure));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A full disk can be why the backup failed. The log names the failure in any case.
        }
    }

    /// <summary>Notes a backup with the players' data.</summary>
    /// <param name="saveDir">The save folder.</param>
    public static void Worked(string saveDir)
    {
        try
        {
            File.Delete(PathFor(saveDir));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Gone with the next backup.
        }
    }

    /// <summary>Reads the failure which no working backup has followed yet.</summary>
    /// <param name="saveDir">The save folder.</param>
    /// <returns>The failure, or <c>null</c>.</returns>
    public static BackupFailure? Read(string saveDir)
    {
        try
        {
            var path = PathFor(saveDir);
            return File.Exists(path) ? JsonSerializer.Deserialize(File.ReadAllText(path), BridgeJsonContext.Default.BackupFailure) : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>Maps an exception (or a missing database dump when <paramref name="ex"/> is <c>null</c>) to a <see cref="BackupFailureReason"/>.</summary>
    /// <param name="ex">The exception raised during backup, or <c>null</c> when the database could not be dumped.</param>
    /// <returns>The classified failure reason.</returns>
    public static BackupFailureReason Classify(Exception? ex)
    {
        if (ex is null)
        {
            return BackupFailureReason.DatabaseBusy;
        }

        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (current is OperationCanceledException)
            {
                return BackupFailureReason.Cancelled;
            }

            if (current is DirectoryNotFoundException or DriveNotFoundException)
            {
                return BackupFailureReason.FolderMissing;
            }

            if (current is UnauthorizedAccessException)
            {
                return BackupFailureReason.PermissionDenied;
            }

            if (current is IOException ioEx && (ioEx.HResult == WinErrorDiskFull || ioEx.HResult == WinErrorHandleDiskFull || ioEx.HResult == UnixEnospc))
            {
                return BackupFailureReason.DiskFull;
            }

            var msg = current.Message;
            if (!string.IsNullOrWhiteSpace(msg))
            {
                if (ContainsAny(msg, "disk full", "no space left", "not enough space", "insufficient disk", "there is not enough space on the disk"))
                {
                    return BackupFailureReason.DiskFull;
                }

                if (ContainsAny(msg, "permission denied", "access is denied", "access to the path", "read-only file system", "read only"))
                {
                    return BackupFailureReason.PermissionDenied;
                }

                if (ContainsAny(msg, "no such file or directory", "cannot find the path", "could not find a part of the path", "does not exist"))
                {
                    return BackupFailureReason.FolderMissing;
                }

                if (current is Npgsql.NpgsqlException
                    || ContainsAny(msg, "pg_dump", "could not obtain lock", "lock timeout", "deadlock", "database is being accessed", "too many clients", "remaining connection slots", "connection refused", "terminating connection", "could not connect", "server closed the connection", "timeout"))
                {
                    return BackupFailureReason.DatabaseBusy;
                }
            }
            else if (current is Npgsql.NpgsqlException)
            {
                return BackupFailureReason.DatabaseBusy;
            }
        }

        return BackupFailureReason.Unknown;
    }

    /// <summary>Returns clear English and Vietnamese messages for a <see cref="BackupFailure"/>.</summary>
    /// <param name="failure">The recorded failure.</param>
    /// <returns>The localized messages and suggested actions.</returns>
    public static BackupFailureMessage Describe(BackupFailure failure) => failure.Reason switch
    {
        BackupFailureReason.DiskFull => new BackupFailureMessage(
            "The last backup failed because the disk is full.",
            "Lần sao lưu gần nhất thất bại vì ổ đĩa đã đầy.",
            "Free up disk space or remove old backups, then run a manual backup.",
            "Giải phóng dung lượng ổ đĩa hoặc xóa bớt bản sao lưu cũ, rồi chạy sao lưu thủ công."),
        BackupFailureReason.PermissionDenied => new BackupFailureMessage(
            "The last backup failed because HNMO does not have permission to write to the backup folder.",
            "Lần sao lưu gần nhất thất bại vì HNMO không có quyền ghi vào thư mục sao lưu.",
            "Check folder permissions or run HNMO with write access, then run a manual backup.",
            "Kiểm tra quyền ghi thư mục hoặc cấp quyền cho HNMO, rồi chạy sao lưu thủ công."),
        BackupFailureReason.FolderMissing => new BackupFailureMessage(
            "The last backup failed because the backup folder could not be found.",
            "Lần sao lưu gần nhất thất bại vì không tìm thấy thư mục sao lưu.",
            "Restore or reconnect the backup folder, then run a manual backup.",
            "Khôi phục hoặc kết nối lại thư mục sao lưu, rồi chạy sao lưu thủ công."),
        BackupFailureReason.DatabaseBusy => new BackupFailureMessage(
            "The last backup failed because the database was busy or unavailable.",
            "Lần sao lưu gần nhất thất bại vì cơ sở dữ liệu đang bận hoặc không khả dụng.",
            "Wait a moment for database activity to settle and run a manual backup.",
            "Chờ cơ sở dữ liệu ổn định rồi chạy sao lưu thủ công."),
        BackupFailureReason.Cancelled => new BackupFailureMessage(
            "The last backup was cancelled before it finished.",
            "Lần sao lưu gần nhất đã bị hủy trước khi hoàn tất.",
            "Run a manual backup when ready.",
            "Chạy sao lưu thủ công khi sẵn sàng."),
        _ => new BackupFailureMessage(
            "The last backup failed.",
            "Lần sao lưu gần nhất đã thất bại.",
            "Check disk space and run a manual backup.",
            "Kiểm tra dung lượng ổ đĩa và chạy sao lưu thủ công."),
    };

    private static bool ContainsAny(string text, params string[] needles)
    {
        foreach (var needle in needles)
        {
            if (text.Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string PathFor(string saveDir) => Path.Combine(saveDir, "logs", "backup-failure.json");

    private static string Day(DateTimeOffset time) => ControlOperations.FormatSydneyTime(time)[..10];
}

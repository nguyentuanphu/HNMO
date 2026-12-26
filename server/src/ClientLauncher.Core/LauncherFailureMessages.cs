// <copyright file="LauncherFailureMessages.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading.Tasks;

/// <summary>
/// Maps launcher network, disk, permission, signature, and sign-in failures to clear EN/VI messages
/// that tell the player both what went wrong and what to do next.
/// </summary>
public static class LauncherFailureMessages
{
    private const int HResultDiskFull = unchecked((int)0x80070070);
    private const int HResultHandleDiskFull = unchecked((int)0x80070027);
    private const int HResultAccessDenied = unchecked((int)0x80070005);
    private const int HResultSharingViolation = unchecked((int)0x80070020);
    private const int HResultLockViolation = unchecked((int)0x80070021);

    /// <summary>Gets the default launcher error log path in the user data directory.</summary>
    public static string DefaultLogFilePath => Path.Combine(HostProfileLoader.GetUserDataDirectory(), "launcher-errors.log");

    /// <summary>Formats an exception thrown during update, repair, refresh, or launch into an actionable EN/VI message and logs the original exception.</summary>
    /// <param name="exception">The caught exception.</param>
    /// <param name="language">The launcher UI language.</param>
    /// <param name="logFilePath">Optional override log file path (for tests).</param>
    /// <returns>A localized message explaining the failure and next step.</returns>
    public static string FormatException(Exception exception, LauncherLanguage language, string? logFilePath = null)
    {
        ArgumentNullException.ThrowIfNull(exception);
        LogException(exception, logFilePath ?? DefaultLogFilePath);
        var isVi = language == LauncherLanguage.Vietnamese;

        for (Exception? cur = exception; cur is not null; cur = cur.InnerException)
        {
            if (cur is UnauthorizedAccessException
                || (cur is IOException ioPerm && ioPerm.HResult == HResultAccessDenied))
            {
                return isVi
                    ? "Không ghi được vào thư mục game. Hãy chuyển game sang thư mục có quyền ghi hoặc cấp quyền rồi thử lại."
                    : "Cannot write to the game folder. Move the game to a writable folder or run with permission and try again.";
            }

            if (cur is IOException ioSharing && IsFileInUse(ioSharing))
            {
                return isVi
                    ? "Trò chơi vẫn đang mở hoặc chương trình khác đang dùng tệp của game. Hãy đóng game rồi thử lại."
                    : "The game is still open or another program is using its files. Close the game and try again.";
            }

            if (cur is IOException ioDisk && IsDiskFull(ioDisk))
            {
                return isVi
                    ? "Ổ đĩa không đủ dung lượng trống để cập nhật. Hãy dọn thêm chỗ trống rồi thử lại."
                    : "Not enough free disk space to update. Free up space on this drive and try again.";
            }
        }

        for (Exception? cur = exception; cur is not null; cur = cur.InnerException)
        {

            if (cur is HttpRequestException httpEx)
            {
                if (httpEx.StatusCode is { } statusCode)
                {
                    var status = (int)statusCode;
                    if (status == 404)
                    {
                        return isVi
                            ? "Máy chủ này không có tệp đó (HTTP 404). Hãy báo cho chủ máy chủ."
                            : "This server does not have that file (HTTP 404). Ask the server host.";
                    }

                    if (status >= 500)
                    {
                        return isVi
                            ? $"Máy chủ đang gặp sự cố (HTTP {status}). Hãy thử lại sau."
                            : $"The server has a problem (HTTP {status}). Try again later.";
                    }

                    return isVi
                        ? $"Máy chủ đã từ chối yêu cầu (HTTP {status}). Hãy kiểm tra đăng nhập hoặc báo cho chủ máy chủ."
                        : $"The server refused the request (HTTP {status}). Check your sign-in or ask the server host.";
                }

                return isVi
                    ? "Không kết nối được tới máy chủ. Hãy kiểm tra kết nối mạng hoặc địa chỉ máy chủ rồi thử lại."
                    : "Cannot reach the server. Check your internet connection or server address and try again.";
            }

            if (cur is SocketException || cur is TaskCanceledException)
            {
                return isVi
                    ? "Không kết nối được tới máy chủ. Hãy kiểm tra kết nối mạng hoặc địa chỉ máy chủ rồi thử lại."
                    : "Cannot reach the server. Check your internet connection or server address and try again.";
            }

            if (cur is InvalidDataException || cur is CryptographicException)
            {
                return isVi
                    ? "Tệp cập nhật chưa đầy đủ hoặc không hợp lệ. Hãy chạy Sửa lỗi tệp game hoặc thử lại sau."
                    : "Update file is incomplete or failed verification. Run Repair files or try again later.";
            }
        }

        var msg = exception.Message;
        if (msg.Contains("signature", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("checksum", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("hash", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("incomplete", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("corrupt", StringComparison.OrdinalIgnoreCase)
            || msg.Contains("signed", StringComparison.OrdinalIgnoreCase))
        {
            return isVi
                ? "Tệp cập nhật chưa đầy đủ hoặc không hợp lệ. Hãy chạy Sửa lỗi tệp game hoặc thử lại sau."
                : "Update file is incomplete or failed verification. Run Repair files or try again later.";
        }

        return isVi
            ? $"Thao tác không thành công ({msg}). Hãy thử Sửa lỗi tệp game hoặc kiểm tra lại kết nối."
            : $"Operation failed ({msg}). Try Repair files or check your connection.";
    }

    /// <summary>Gets the localized message when website desktop sign-in is refused or expired.</summary>
    /// <param name="language">The launcher UI language.</param>
    /// <returns>The localized EN/VI message.</returns>
    public static string SignInRefused(LauncherLanguage language) =>
        language == LauncherLanguage.Vietnamese
            ? "Đăng nhập bị từ chối hoặc đã hết hạn. Hãy đăng nhập lại trên trang web rồi thử lại."
            : "Sign-in was refused or expired. Sign in on the website again and retry.";

    /// <summary>Gets the localized message when a server is offline or unreachable.</summary>
    /// <param name="language">The launcher UI language.</param>
    /// <returns>The localized EN/VI message.</returns>
    public static string ServerOffline(LauncherLanguage language) =>
        language == LauncherLanguage.Vietnamese
            ? "Máy chủ đang ngoại tuyến. Bấm Kiểm tra kết nối lại hoặc chọn máy chủ khác."
            : "Server is offline. Click Check connection again or select another server.";

    private static bool IsFileInUse(IOException ex)
        => ex.HResult is HResultSharingViolation or HResultLockViolation
        || ex.Message.Contains("being used by another process", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("sharing violation", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("lock violation", StringComparison.OrdinalIgnoreCase);

    private static bool IsDiskFull(IOException ex)
        => ex.HResult is HResultDiskFull or HResultHandleDiskFull
        || ex.Message.Contains("disk full", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("not enough space", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("No space left", StringComparison.OrdinalIgnoreCase);

    private static void LogException(Exception exception, string logFilePath)
    {
        Trace.TraceError($"Launcher failure: {exception}");
        try
        {
            var dir = Path.GetDirectoryName(logFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.AppendAllText(logFilePath, $"[{DateTime.UtcNow:O}] {exception}{Environment.NewLine}");
        }
        catch
        {
            // Never fail error reporting because the log path is not writable.
        }
    }
}

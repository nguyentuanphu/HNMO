// <copyright file="LauncherFailureMessages.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Authentication;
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
    private const int ErrnoPerm = 1;
    private const int ErrnoAccess = 13;
    private const int ErrnoTextBusy = 26;
    private const int ErrnoNoSpace = 28;
    private const int ErrnoReadOnlyFs = 30;
    private const int ErrnoDiskQuotaLinux = 122;
    private const int ErrnoDiskQuotaMacOs = 69;
    private const long MaxLogFileBytes = 1024 * 1024;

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
            if (cur is IOException ioReadOnly && IsReadOnlyVolume(ioReadOnly))
            {
                return isVi
                    ? "Thư mục này nằm trên ổ đĩa chỉ đọc (read-only). Hãy chuyển ứng dụng sang Applications hoặc thư mục có quyền ghi rồi thử lại."
                    : "This folder is on a read-only volume. Move the app to Applications or a writable folder and try again.";
            }

            if (cur is UnauthorizedAccessException
                || (cur is IOException ioPerm && IsPermissionDenied(ioPerm)))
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

            if (cur is UntrustedUpdateUrlException)
            {
                return isVi
                    ? "Địa chỉ cập nhật phải dùng https:// (http:// chỉ được phép trên máy này). Hãy hỏi chủ server để lấy liên kết HTTPS."
                    : "Update address must use https:// (plain http:// is only allowed on this computer). Ask the server host for an HTTPS link.";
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

                if (httpEx.HttpRequestError == HttpRequestError.NameResolutionError)
                {
                    return FormatDnsFailure(isVi);
                }

                if (httpEx.HttpRequestError == HttpRequestError.SecureConnectionError)
                {
                    return FormatTlsFailure(isVi);
                }

                if (cur.InnerException is AuthenticationException)
                {
                    return FormatTlsFailure(isVi);
                }

                if (cur.InnerException is SocketException innerSock)
                {
                    if (IsDnsSocketError(innerSock.SocketErrorCode))
                    {
                        return FormatDnsFailure(isVi);
                    }

                    if (innerSock.SocketErrorCode == SocketError.ConnectionRefused)
                    {
                        return FormatConnectionRefused(isVi);
                    }

                    if (innerSock.SocketErrorCode == SocketError.TimedOut)
                    {
                        return FormatTimeout(isVi);
                    }
                }

                return isVi
                    ? "Không kết nối được tới máy chủ. Hãy kiểm tra kết nối mạng hoặc địa chỉ máy chủ rồi thử lại."
                    : "Cannot reach the server. Check your internet connection or server address and try again.";
            }

            if (cur is AuthenticationException)
            {
                return FormatTlsFailure(isVi);
            }

            if (cur is SocketException sockEx)
            {
                if (IsDnsSocketError(sockEx.SocketErrorCode))
                {
                    return FormatDnsFailure(isVi);
                }

                if (sockEx.SocketErrorCode == SocketError.ConnectionRefused)
                {
                    return FormatConnectionRefused(isVi);
                }

                if (sockEx.SocketErrorCode == SocketError.TimedOut)
                {
                    return FormatTimeout(isVi);
                }

                return isVi
                    ? "Không kết nối được tới máy chủ. Hãy kiểm tra kết nối mạng hoặc địa chỉ máy chủ rồi thử lại."
                    : "Cannot reach the server. Check your internet connection or server address and try again.";
            }

            if (cur is TaskCanceledException || cur is TimeoutException)
            {
                return FormatTimeout(isVi);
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

    /// <summary>Gets a plain-language EN/VI message explaining a Keychain status without losing saved data.</summary>
    /// <param name="status">Structured Keychain status.</param>
    /// <param name="language">The launcher UI language.</param>
    /// <returns>The localized EN/VI message.</returns>
    public static string KeychainStatus(CredentialStoreStatus status, LauncherLanguage language) =>
        status switch
        {
            CredentialStoreStatus.Saved => LauncherLocalization.Get("KeychainSaved", language),
            CredentialStoreStatus.Locked => LauncherLocalization.Get("KeychainLocked", language),
            CredentialStoreStatus.Denied => LauncherLocalization.Get("KeychainDenied", language),
            CredentialStoreStatus.TimedOut => LauncherLocalization.Get("KeychainTimedOut", language),
            CredentialStoreStatus.Unavailable => LauncherLocalization.Get("KeychainUnavailable", language),
            _ => LauncherLocalization.Get("KeychainError", language),
        };

    private static string FormatDnsFailure(bool isVi) =>
        isVi
            ? "Không tìm thấy địa chỉ server (DNS). Hãy kiểm tra chính tả địa chỉ server và kết nối mạng rồi thử lại."
            : "Server address could not be found (DNS). Check the server address spelling and your internet connection, then try again.";

    private static string FormatConnectionRefused(bool isVi) =>
        isVi
            ? "Server đã từ chối kết nối (có thể đang tắt hoặc khởi động lại). Hãy kiểm tra kết nối lại sau hoặc hỏi chủ server."
            : "The server refused the connection (it may be switched off or restarting). Check connection again later or ask the server host.";

    private static string FormatTimeout(bool isVi) =>
        isVi
            ? "Hết thời gian chờ kết nối (server không phản hồi hoặc quá chậm). Hãy kiểm tra kết nối mạng rồi thử lại."
            : "Connection timed out (the server did not respond or is too slow). Check your internet connection and try again.";

    private static string FormatTlsFailure(bool isVi) =>
        isVi
            ? "Không thể thiết lập kết nối bảo mật (lỗi TLS/chứng chỉ). Hãy kiểm tra ngày giờ hệ thống hoặc báo chủ server kiểm tra chứng chỉ."
            : "Could not establish a secure connection (TLS/certificate error). Check your system clock or ask the server host to check the certificate.";

    private static bool IsDnsSocketError(SocketError code) =>
        code is SocketError.HostNotFound or SocketError.TryAgain or SocketError.NoData or SocketError.NoRecovery;

    private static bool IsReadOnlyVolume(IOException ex) =>
        (!OperatingSystem.IsWindows() && ex.HResult == ErrnoReadOnlyFs)
        || ex.Message.Contains("Read-only file system", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("read-only volume", StringComparison.OrdinalIgnoreCase);

    private static bool IsPermissionDenied(IOException ex) =>
        ex.HResult == HResultAccessDenied
        || (!OperatingSystem.IsWindows() && ex.HResult is ErrnoAccess or ErrnoPerm);

    private static bool IsFileInUse(IOException ex)
        => ex.HResult is HResultSharingViolation or HResultLockViolation
        || (!OperatingSystem.IsWindows() && ex.HResult == ErrnoTextBusy)
        || ex.Message.Contains("being used by another process", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("sharing violation", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("lock violation", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("Text file busy", StringComparison.OrdinalIgnoreCase);

    private static bool IsDiskFull(IOException ex)
        => ex.HResult is HResultDiskFull or HResultHandleDiskFull
        || (!OperatingSystem.IsWindows() && ex.HResult is ErrnoNoSpace or ErrnoDiskQuotaMacOs or ErrnoDiskQuotaLinux)
        || ex.Message.Contains("disk full", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("not enough space", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("No space left", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("Disk quota exceeded", StringComparison.OrdinalIgnoreCase);

    private static void LogException(Exception exception, string logFilePath)
    {
        var redacted = ProblemReporter.RedactSensitiveText(exception.ToString());
        Trace.TraceError($"Launcher failure: {redacted}");
        try
        {
            var dir = Path.GetDirectoryName(logFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            if (File.Exists(logFilePath) && new FileInfo(logFilePath).Length > MaxLogFileBytes)
            {
                File.WriteAllText(logFilePath, string.Empty);
            }

            File.AppendAllText(logFilePath, $"[{DateTime.UtcNow:O}] {redacted}{Environment.NewLine}");
        }
        catch
        {
            // Never fail error reporting because the log path is not writable.
        }
    }
}

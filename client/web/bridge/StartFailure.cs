// <copyright file="StartFailure.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web;

using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;

/// <summary>
/// Leaves the reason behind when HNMO ends through an error nobody handled. Without it the host only saw a number
/// ("code -532462766") and an empty log. The reason goes to launcher.log and into a small file which the HNMO window reads;
/// when the save folder can't be written, the file goes to the user's folder for temporary files instead.
/// </summary>
internal static class StartFailure
{
    /// <summary>The name of the file with the reason, in the save folder (TrayState.StartErrorFileName).</summary>
    internal const string FileName = "start-error.json";

    private const int DiskFullWindows = unchecked((int)0x80070070);
    private const int HandleDiskFullWindows = unchecked((int)0x80070027);

    /// <summary>
    /// Writes down every error which ends this program.
    /// </summary>
    /// <param name="root">The HNMO folder.</param>
    internal static void Watch(string root)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                Report(HnmoUpdater.ResolveDataDir(root), FallbackPath(root), ex, DateTimeOffset.UtcNow);
            }
        };
    }

    /// <summary>
    /// Writes the reason. It never throws: the program ends anyway.
    /// </summary>
    /// <param name="saveDir">The save folder.</param>
    /// <param name="fallbackPath">The file to use when the save folder can't be written.</param>
    /// <param name="error">The error.</param>
    /// <param name="utcNow">The time.</param>
    internal static void Report(string saveDir, string fallbackPath, Exception error, DateTimeOffset utcNow)
    {
        var (en, vi) = Explain(error, saveDir, ReadDatabasePort(saveDir)) ?? ($"HNMO stopped because of an error: {error.Message}", $"HNMO dừng vì gặp lỗi: {error.Message}");
        Report(saveDir, fallbackPath, en, vi, error.ToString(), utcNow);
    }

    /// <summary>
    /// Writes a reason in plain words. It never throws: the program ends anyway.
    /// </summary>
    /// <param name="saveDir">The save folder.</param>
    /// <param name="fallbackPath">The file to use when the save folder can't be written.</param>
    /// <param name="en">The reason in English.</param>
    /// <param name="vi">The reason in Vietnamese.</param>
    /// <param name="details">More for the log, or <c>null</c>.</param>
    /// <param name="utcNow">The time.</param>
    internal static void Report(string saveDir, string fallbackPath, string en, string vi, string? details, DateTimeOffset utcNow)
    {
        var logs = Path.Combine(saveDir, "logs");
        Try(() =>
        {
            Directory.CreateDirectory(logs);
            File.AppendAllText(
                Path.Combine(logs, "launcher.log"),
                $"{ControlOperations.FormatSydneyTime(utcNow)} {en} / {vi}{Environment.NewLine}{(details is null ? string.Empty : details + Environment.NewLine)}");
        });

        var json = ToJson(en, vi, utcNow);
        if (!Try(() => File.WriteAllText(Path.Combine(saveDir, FileName), json)))
        {
            Try(() =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(fallbackPath)!);
                File.WriteAllText(fallbackPath, json);
            });
        }
    }

    /// <summary>
    /// Explains why HNMO stopped when another program already holds the configured web port.
    /// </summary>
    /// <param name="port">The web port.</param>
    /// <param name="owner">The program which has it, or <c>null</c> when that can't be found out.</param>
    /// <returns>The text in English and Vietnamese.</returns>
    internal static (string En, string Vi) ExplainTakenWebPort(int port, string? owner)
    {
        var program = owner is null ? string.Empty : $": {owner}";
        return ($"Another program uses port {port}{program}. HNMO needs this port for the web game. Close that program and start HNMO again, or give HNMO another port: change the number {port} in WebPort and WebUrls in save/hnmo-settings.json.",
            $"Một chương trình khác đang dùng cổng {port}{program}. HNMO cần cổng này cho game trên web. Hãy tắt chương trình đó rồi mở lại HNMO, hoặc đổi cổng của HNMO: sửa số {port} ở WebPort và WebUrls trong save/hnmo-settings.json.");
    }

    /// <summary>
    /// The reason in plain words with the way out, for the errors a host can solve.
    /// </summary>
    /// <param name="error">The error.</param>
    /// <param name="folder">The folder HNMO writes to.</param>
    /// <param name="databasePort">Configured PostgreSQL port (reads from <c>hnmo-settings.json</c> when omitted).</param>
    /// <returns>The text in English and Vietnamese, or <c>null</c> for any other error.</returns>
    internal static (string En, string Vi)? Explain(Exception error, string folder, int? databasePort = null)
    {
        var port = databasePort ?? ReadDatabasePort(folder);
        for (var ex = error; ex is not null; ex = ex.InnerException)
        {
            if (IsDiskFull(ex))
            {
                return ($"The disk of {folder} is full. Free some space, then start HNMO again.",
                    $"Ổ đĩa chứa {folder} đã đầy. Hãy giải phóng dung lượng rồi mở lại HNMO.");
            }

            if (IsWindowsAdminRefusal(ex))
            {
                return ("HNMO was started as Windows Administrator or SYSTEM, which PostgreSQL refuses. Close HNMO and open it normally as a standard Windows user (without 'Run as administrator').",
                    "HNMO đang chạy bằng quyền Administrator hoặc SYSTEM của Windows, nên PostgreSQL từ chối khởi động. Hãy đóng HNMO và mở lại bằng tài khoản Windows thông thường (không chọn 'Run as administrator').");
            }

            if (IsStalePostmasterPid(ex))
            {
                return ("The database found a leftover lock file (postmaster.pid). Restart the computer, then start HNMO again.",
                    "Cơ sở dữ liệu phát hiện tệp khóa cũ (postmaster.pid). Hãy khởi động lại máy tính, rồi mở lại HNMO.");
            }

            if (IsPostgresPortBindFailure(ex, port))
            {
                return ($"The database could not start or be reached on 127.0.0.1:{port}. Close any leftover postgres.exe, or change DatabasePort in save/hnmo-settings.json.",
                    $"Không mở được hoặc không kết nối được cơ sở dữ liệu trên 127.0.0.1:{port}. Hãy tắt postgres.exe còn sót hoặc đổi DatabasePort trong save/hnmo-settings.json.");
            }

            if (IsAccessDenied(ex))
            {
                return ($"HNMO may not write to its folder {folder}. Move the whole HNMO folder to a folder of your own (for example on drive D, not in Program Files), then start HNMO again. Your data stays in the folder.",
                    $"HNMO không có quyền ghi vào thư mục {folder}. Hãy chuyển cả thư mục HNMO sang một thư mục của bạn (ví dụ ở ổ D, không phải trong Program Files) rồi mở lại HNMO. Dữ liệu vẫn nằm trong thư mục đó.");
            }
        }

        return null;
    }

    /// <summary>The file for the reason when the save folder can't be written; the HNMO window looks there too.</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <returns>The path.</returns>
    internal static string FallbackPath(string root)
    {
        var folder = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder)))[..16];
        return Path.Combine(Path.GetTempPath(), "HNMO", $"start-error-{hash}.json");
    }

    private static bool IsWindowsAdminRefusal(Exception ex) =>
        ex.Message.Contains("cannot be run as root", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("administrative permissions", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("Windows Administrator or SYSTEM", StringComparison.OrdinalIgnoreCase);

    private static bool IsStalePostmasterPid(Exception ex) =>
        ex.Message.Contains("postmaster.pid", StringComparison.OrdinalIgnoreCase)
        && (ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("another postmaster", StringComparison.OrdinalIgnoreCase));

    private static bool IsPostgresPortBindFailure(Exception ex, int databasePort) =>
        ex.Message.Contains("could not bind IPv4 address", StringComparison.OrdinalIgnoreCase)
        || (ex.Message.Contains($"127.0.0.1:{databasePort}", StringComparison.OrdinalIgnoreCase)
            && (ex.Message.Contains("FATAL:", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("could not bind", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("SocketException", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("refused", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("failed", StringComparison.OrdinalIgnoreCase)));

    private static int ReadDatabasePort(string saveDir)
    {
        try
        {
            var settingsFile = Path.Combine(saveDir, "hnmo-settings.json");
            if (File.Exists(settingsFile))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(settingsFile));
                if (doc.RootElement.TryGetProperty("DatabasePort", out var dp)
                    && dp.TryGetInt32(out var port)
                    && port is >= 1 and <= 65535)
                {
                    return port;
                }
            }
        }
        catch
        {
            // Fall back to default port.
        }

        return 55432;
    }

    private static bool IsAccessDenied(Exception ex) => ex is UnauthorizedAccessException
        || ex is Win32Exception { NativeErrorCode: 5 or 13 }
        || (ex is InvalidOperationException
            && (ex.Message.Contains("Permission denied", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("Access is denied", StringComparison.OrdinalIgnoreCase)));

    private static bool IsDiskFull(Exception ex) => (ex is IOException && ex.HResult is DiskFullWindows or HandleDiskFullWindows)
        || (ex is IOException or InvalidOperationException && ex.Message.Contains("No space left on device", StringComparison.OrdinalIgnoreCase)
            && !GameLauncher.IsSystemLimitFailure(ex.Message));

    // Written by hand: this also has to work while the program is ending, and in the obfuscated release.
    private static string ToJson(string en, string vi, DateTimeOffset utcNow)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("en", en);
            writer.WriteString("vi", vi);
            writer.WriteString("utc", utcNow.UtcDateTime);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static bool Try(Action write)
    {
        try
        {
            write();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}

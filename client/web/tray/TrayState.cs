// <copyright file="TrayState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tray;

using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

/// <summary>Live status of the local HNMO host stack.</summary>
public enum TrayStatus
{
    Starting,
    Ready,
    Stopping,
    Stopped,
    Error,
}

/// <summary>Pure helper logic for the Windows tray app (ports, URLs, single-instance naming, EN/VI text).</summary>
public static class TrayState
{
    public const int DefaultWebPort = 8080;
    public const int DefaultAdminPort = 8095;

    public static bool IsVietnamese(CultureInfo? culture = null) =>
        (culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    public static string L(string en, string vi, CultureInfo? culture = null) =>
        IsVietnamese(culture) ? vi : en;

    public static (int WebPort, int AdminPort) ReadPorts(string rootDir)
    {
        var webPort = DefaultWebPort;
        var adminPort = DefaultAdminPort;
        var settingsFile = Path.Combine(rootDir, "save", "hnmo-settings.json");
        if (!File.Exists(settingsFile))
        {
            return (webPort, adminPort);
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(settingsFile));
            var root = doc.RootElement;
            if (root.TryGetProperty("WebPort", out var wp) && wp.TryGetInt32(out var w) && w is >= 1 and <= 65535)
            {
                webPort = w;
            }

            if (root.TryGetProperty("AdminPort", out var ap) && ap.TryGetInt32(out var a) && a is >= 1 and <= 65535)
            {
                adminPort = a;
            }
        }
        catch
        {
            // Keep default ports if settings file is partially written or unreadable.
        }

        return (webPort, adminPort);
    }

    public static string? ReadHostToken(string rootDir)
    {
        var tokenFile = Path.Combine(rootDir, "save", "host-setup.token");
        if (!File.Exists(tokenFile))
        {
            return null;
        }

        try
        {
            var token = File.ReadAllText(tokenFile).Trim();
            return token.Length > 0 ? token : null;
        }
        catch
        {
            return null;
        }
    }

    public static string GameUrl(int webPort) => $"http://localhost:{webPort}/";

    public static string ControlUrl(int webPort, string? hostToken)
    {
        var baseUrl = $"http://localhost:{webPort}/control";
        return string.IsNullOrWhiteSpace(hostToken) ? baseUrl : $"{baseUrl}#host={hostToken.Trim()}";
    }

    public static string AdminUrl(int adminPort) => $"http://localhost:{adminPort}/";

    public static string LogUrl(int adminPort) => $"http://localhost:{adminPort}/server-log";

    /// <summary>The launcher's exit code when it stops because it couldn't go back from an update by itself (UpdateApplier.RollBackStoppedExitCode).</summary>
    public const int UpdateRollBackStoppedExitCode = 75;

    /// <summary>The question the tray asks when HNMO stopped by itself, and the log it offers to open.</summary>
    /// <param name="exitCode">The launcher's exit code.</param>
    /// <param name="culture">The language (the current one by default).</param>
    /// <returns>The text and the log file's name in save/logs.</returns>
    public static (string Text, string LogFile) StoppedMessage(int exitCode, CultureInfo? culture = null) => exitCode == UpdateRollBackStoppedExitCode
        ? (L("HNMO couldn't go back from an update by itself, so it doesn't start. Open the update log to see what to do?", "HNMO không tự quay lại được phiên bản trước bản cập nhật nên không khởi động. Mở nhật ký cập nhật để xem cách xử lý?", culture), "update.log")
        : (L($"HNMO stopped by itself (code {exitCode}). Open the log to see why?", $"HNMO tự dừng (mã {exitCode}). Mở nhật ký để xem lý do?", culture), "launcher.log");

    public static string SingleInstanceKey(string rootDir)
    {
        var normalized = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..16];
        return $"Local\\HNMO.Tray.{hash}";
    }

    public static string StatusText(TrayStatus status, CultureInfo? culture = null) => status switch
    {
        TrayStatus.Starting => L("HNMO is starting...", "HNMO đang khởi động...", culture),
        TrayStatus.Ready => L("HNMO is ready", "HNMO đã sẵn sàng", culture),
        TrayStatus.Stopping => L("HNMO is stopping...", "HNMO đang tắt...", culture),
        TrayStatus.Stopped => L("HNMO is stopped", "HNMO đã dừng", culture),
        TrayStatus.Error => L("HNMO stopped unexpectedly", "HNMO dừng bất thường", culture),
        _ => "HNMO",
    };
}

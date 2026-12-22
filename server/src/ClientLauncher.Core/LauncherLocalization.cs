// <copyright file="LauncherLocalization.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

/// <summary>
/// Localized EN/VI strings matching HNMO Mockup V2 launcher copy and macOS options/diagnostics.
/// </summary>
public static class LauncherLocalization
{
    private static readonly IReadOnlyDictionary<string, (string En, string Vi)> Strings =
        new Dictionary<string, (string En, string Vi)>(StringComparer.Ordinal)
        {
            ["WindowTitle"] = ("HNMO Launcher", "HNMO Launcher"),
            ["HeaderSubtitle"] = ("Desktop Player • macOS", "Desktop Player • macOS"),
            ["PoweredByHnmoDevelopedBy"] = ("Powered by HNMO, developed by HenryN", "Vận hành bởi HNMO, phát triển bởi HenryN"),
            ["BtnOptions"] = ("Options", "Tùy chọn"),
            ["BtnSupport"] = ("Support", "Hỗ trợ"),
            ["HeroEyebrow"] = ("HNMO REALMS", "HNMO • HOÀI NIỆM"),
            ["HeroHeadlineDefault"] = ("Step back into Lorencia", "Trở lại lục địa Lorencia"),
            ["ViewServerNews"] = ("View server news ›", "Xem tin máy chủ ›"),
            ["ResumePrefix"] = ("↻ Resume", "↻ Chơi tiếp"),
            ["SelectedServerEmpty"] = ("Select or add a server", "Chọn hoặc thêm máy chủ"),
            ["ServersHeader"] = ("Servers", "Máy chủ"),
            ["MenuAddByUrl"] = ("Add server by URL…", "Thêm máy chủ bằng URL…"),
            ["MenuAddManual"] = ("Enter host & port…", "Nhập IP / tên miền…"),
            ["MenuScanLan"] = ("Scan local network (LAN)", "Quét mạng nội bộ (LAN)"),
            ["MenuRemoveServer"] = ("Remove selected server", "Xóa máy chủ đang chọn"),
            ["CtaPlay"] = ("▷ Play", "▷ Chơi ngay"),
            ["CtaUpdateAndPlay"] = ("↓ Update and play", "↓ Cập nhật và chơi"),
            ["CtaUpdating"] = ("Updating…", "Đang cập nhật…"),
            ["CtaCheckAgain"] = ("↻ Check connection again", "↻ Kiểm tra kết nối lại"),
            ["CtaDownloadClient"] = ("↓ Reinstall / repair files", "↓ Tải lại / sửa tệp"),
            ["SecondaryWebSignIn"] = ("Web sign in", "Đăng nhập web"),
            ["SecondarySignedInAs"] = ("Signed in: {0}", "Đã đăng nhập: {0}"),
            ["SecondaryPlayOnWeb"] = ("Play on web ›", "Chơi trên web ›"),
            ["StatusOnline"] = ("Online", "Trực tuyến"),
            ["StatusOffline"] = ("Offline", "Ngoại tuyến"),
            ["StatusChecking"] = ("Checking connection…", "Đang kiểm tra kết nối…"),
            ["StatusUnknown"] = ("Ready", "Sẵn sàng"),
            ["StatusUpdateRequired"] = ("Update required ({0})", "Cần cập nhật ({0})"),
            ["StatusIntegrityAlert"] = ("Files need repair", "Tệp trò chơi cần sửa"),
            ["SeasonS6"] = ("Season 6.3", "Season 6.3"),
            ["SeasonS9"] = ("Season 9", "Season 9"),
            ["SeasonArena"] = ("Arena", "Arena"),
            ["SeasonClassic"] = ("Classic 0.97d", "Classic 0.97d"),
            ["PingMs"] = ("{0} ms", "{0} ms"),
            ["PingUnavailable"] = ("No ping", "Không phản hồi"),
            ["NoNewsTitle"] = ("No server announcements yet", "Chưa có thông báo mới"),
            ["NoNewsSummary"] = ("Select Play to launch directly or check the server website for updates.", "Nhấn Chơi ngay để vào game hoặc xem trang chủ để biết tin tức."),
            ["SettingsTitle"] = ("Options", "Tùy chọn trò chơi"),
            ["SettingsResolution"] = ("Resolution", "Độ phân giải"),
            ["SettingsWindowMode"] = ("Window mode", "Chế độ cửa sổ"),
            ["SettingsWindowed"] = ("Windowed", "Cửa sổ (Windowed)"),
            ["SettingsFullscreen"] = ("Fullscreen", "Toàn màn hình"),
            ["SettingsGraphicsPreset"] = ("Graphics quality", "Chất lượng đồ họa"),
            ["PresetLow"] = ("Low", "Thấp"),
            ["PresetMedium"] = ("Medium", "Trung bình"),
            ["PresetHigh"] = ("High", "Cao"),
            ["SettingsSound"] = ("Sound effects", "Âm thanh hiệu ứng"),
            ["SettingsMusic"] = ("Background music", "Nhạc nền"),
            ["SettingsVolume"] = ("Master volume", "Âm lượng"),
            ["SettingsLanguage"] = ("In-game language", "Ngôn ngữ trong game"),
            ["SettingsClientFolder"] = ("Game client folder", "Thư mục game"),
            ["SettingsSave"] = ("Save settings", "Lưu cài đặt"),
            ["SettingsCancel"] = ("Cancel", "Hủy"),
            ["SettingsReadOnlyWarning"] = ("User settings file client.ini is read-only. Check write permissions on your HNMO settings folder to save game settings.", "Tệp cài đặt client.ini đang ở chế độ chỉ đọc. Hãy kiểm tra quyền ghi của thư mục cài đặt HNMO để lưu cài đặt."),
            ["SupportTitle"] = ("Support & Maintenance", "Hỗ trợ & Bảo trì"),
            ["SupportRepairFiles"] = ("Verify & repair game files", "Kiểm tra & sửa tệp game"),
            ["SupportReportProblem"] = ("Export problem report (.zip)", "Xuất báo lỗi (.zip)"),
            ["SupportCommunityLinks"] = ("Community & links", "Cộng đồng & liên kết"),
            ["SupportAccountFallback"] = ("Direct password login (optional fallback)", "Đăng nhập mật khẩu trực tiếp (dự phòng)"),
            ["SupportAccountUser"] = ("Account username", "Tên tài khoản"),
            ["SupportAccountPassword"] = ("Password", "Mật khẩu"),
            ["SupportRememberCreds"] = ("Save securely in macOS Keychain", "Lưu an toàn trong macOS Keychain"),
            ["SupportClearCreds"] = ("Clear saved credentials", "Xóa thông tin đã lưu"),
            ["SupportMacGatekeeperTip"] = ("macOS tip: if macOS warns about an unidentified developer, remove quarantine with xattr -cr HNMO.app or allow under System Settings > Privacy & Security.", "Mẹo macOS: nếu macOS cảnh báo nhà phát triển chưa xác minh, chạy xattr -cr HNMO.app hoặc cho phép trong Cài đặt hệ thống > Quyền riêng tư & Bảo mật."),
            ["AddServerTitle"] = ("Add Server", "Thêm máy chủ"),
            ["AddServerPrompt"] = ("Enter server website URL or host:port", "Nhập URL trang chủ hoặc địa chỉ host:port"),
            ["AddServerPlaceholder"] = ("https://example.com or 127.0.0.1:44406", "https://example.com hoặc 127.0.0.1:44406"),
            ["AddServerButton"] = ("Add server", "Thêm"),
            ["UpdateModalTitle"] = ("Client Update Ready", "Có bản cập nhật mới"),
            ["UpdateModalMessage"] = ("Version {0} is available ({1}). Install now before joining the realm?", "Phiên bản {0} đã sẵn sàng ({1}). Cập nhật ngay trước khi vào game?"),
            ["UpdateModalProceed"] = ("Update now", "Cập nhật ngay"),
            ["ErrorGameMissing"] = ("Game binary (HNMO-game.app / Main) was not found in the client folder.", "Không tìm thấy tệp chạy game (HNMO-game.app / Main) trong thư mục client."),
            ["ErrorSaveFailed"] = (
                "Your servers or settings could not be saved. The file may be read-only or open in another program.",
                "Không thể lưu danh sách máy chủ hoặc cài đặt. Tệp có thể ở chế độ chỉ đọc hoặc đang được chương trình khác mở."),
            ["ErrorLaunchFailed"] = ("Unable to start the game client: {0}", "Không thể khởi chạy game: {0}"),
            ["ProgressVerifying"] = ("Verifying game files ({0}%)…", "Đang kiểm tra tệp game ({0}%)…"),
            ["ProgressDownloading"] = ("Downloading update ({0}%)…", "Đang tải bản cập nhật ({0}%)…"),
            ["ProgressRepairComplete"] = ("All {0} files verified cleanly.", "Đã kiểm tra xong toàn bộ {0} tệp, hoàn toàn khớp."),
            ["ProgressReportSaved"] = ("Diagnostic report exported to: {0}", "Đã xuất gói báo lỗi tại: {0}"),
        };

    /// <summary>
    /// Gets the standardized EN/VI developer credit for the current UI culture.
    /// </summary>
    public static string PoweredByHnmoDevelopedBy =>
        Get("PoweredByHnmoDevelopedBy", CultureInfo.CurrentUICulture);

    /// <summary>
    /// Resolves a localization key in <paramref name="language"/>, with optional format arguments.
    /// </summary>
    /// <param name="key">Dictionary key.</param>
    /// <param name="language">Target language.</param>
    /// <param name="args">Optional <see cref="string.Format(string, object[])"/> arguments.</param>
    /// <returns>Localized text string.</returns>
    public static string Get(string key, LauncherLanguage language, params object[] args)
    {
        if (!Strings.TryGetValue(key, out var entry))
        {
            return key;
        }

        var template = language == LauncherLanguage.Vietnamese ? entry.Vi : entry.En;
        return args.Length == 0 ? template : string.Format(template, args);
    }

    /// <summary>
    /// Resolves a localization key using <paramref name="culture"/> (or <see cref="CultureInfo.CurrentUICulture"/> when <c>null</c>),
    /// with optional format arguments.
    /// </summary>
    /// <param name="key">Dictionary key.</param>
    /// <param name="culture">Target culture, or <c>null</c> for <see cref="CultureInfo.CurrentUICulture"/>.</param>
    /// <param name="args">Optional <see cref="string.Format(string, object[])"/> arguments.</param>
    /// <returns>Localized text string.</returns>
    public static string Get(string key, CultureInfo? culture, params object[] args)
    {
        var effective = culture ?? CultureInfo.CurrentUICulture;
        var language = effective.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
            ? LauncherLanguage.Vietnamese
            : LauncherLanguage.English;
        return Get(key, language, args);
    }

    /// <summary>
    /// Parses a persisted language tag (<c>en</c>/<c>vi</c>) to <see cref="LauncherLanguage"/>.
    /// </summary>
    /// <param name="tag">Language tag string.</param>
    /// <returns>Normalized language enum.</returns>
    public static LauncherLanguage ParseLanguageTag(string? tag)
    {
        var normalized = tag?.Trim();
        if (string.IsNullOrEmpty(normalized))
        {
            return LauncherLanguage.English;
        }

        return string.Equals(normalized, "vi", StringComparison.OrdinalIgnoreCase) ||
               normalized.StartsWith("vi-", StringComparison.OrdinalIgnoreCase) ||
               normalized.StartsWith("vi_", StringComparison.OrdinalIgnoreCase)
            ? LauncherLanguage.Vietnamese
            : LauncherLanguage.English;
    }

    /// <summary>
    /// Converts a <see cref="LauncherLanguage"/> to its canonical two-letter code (<c>en</c> or <c>vi</c>).
    /// </summary>
    /// <param name="language">Language enum.</param>
    /// <returns><c>en</c> or <c>vi</c>.</returns>
    public static string ToLanguageTag(LauncherLanguage language) =>
        language == LauncherLanguage.Vietnamese ? "vi" : "en";

    /// <summary>
    /// Returns every registered localization key for completeness testing.
    /// </summary>
    /// <returns>All string keys.</returns>
    public static IReadOnlyCollection<string> GetAllKeys() => Strings.Keys.ToList();
}

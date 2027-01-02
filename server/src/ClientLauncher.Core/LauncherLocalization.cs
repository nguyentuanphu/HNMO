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
            ["HeaderSubtitle"] = ("Desktop Player • macOS", "Trình chơi trên máy • macOS"),
            ["PoweredByHnmoDevelopedBy"] = ("Powered by HNMO, developed by HenryN", "Vận hành bởi HNMO, phát triển bởi HenryN"),
            ["BtnOptions"] = ("Settings", "Cài đặt"),
            ["BtnSupport"] = ("Support", "Hỗ trợ"),
            ["BtnOk"] = ("OK", "OK"),
            ["HeroEyebrow"] = ("HNMO REALMS", "HNMO • SERVER"),
            ["HeroHeadlineDefault"] = ("Step back into Lorencia", "Trở lại lục địa Lorencia"),
            ["ViewServerNews"] = ("View server news ›", "Xem tin server ›"),
            ["ResumePrefix"] = ("↻ Resume", "↻ Vào lại"),
            ["SelectedServerEmpty"] = ("Select or add a server", "Chọn hoặc thêm server"),
            ["ServersHeader"] = ("Servers", "Server"),
            ["MenuAddByUrl"] = ("+ Add server by URL", "+ Thêm server bằng URL"),
            ["MenuAddManual"] = ("Enter host & port…", "Nhập IP / tên miền…"),
            ["MenuScanLan"] = ("Scan LAN", "Dò mạng LAN"),
            ["MenuRemoveServer"] = ("Remove server", "Xóa server"),
            ["CtaPlay"] = ("▷ Play", "▷ Vào game"),
            ["CtaUpdateAndPlay"] = ("↓ Update and play", "↓ Cập nhật rồi chơi"),
            ["CtaUpdating"] = ("Updating...", "Đang cập nhật..."),
            ["CtaCheckAgain"] = ("↻ Check connection again", "↻ Kiểm tra lại kết nối"),
            ["CtaDownloadClient"] = ("↓ Reinstall / repair files", "↓ Tải lại / sửa tệp"),
            ["JoinSignInHint"] = ("Sign in on the web or with your password before you join the server.", "Đăng nhập web hoặc bằng mật khẩu trước khi vào server."),
            ["SecondaryWebSignIn"] = ("Web sign in", "Đăng nhập web"),
            ["SecondarySignedInAs"] = ("Signed in: {0}", "Đã đăng nhập: {0}"),
            ["UsePasswordInstead"] = ("Use a password instead ▸", "Dùng mật khẩu thay thế ▸"),
            ["HidePasswordLogin"] = ("Use a password instead ▾", "Dùng mật khẩu thay thế ▾"),
            ["ShowPassword"] = ("Show", "Hiện"),
            ["HidePassword"] = ("Hide", "Ẩn"),
            ["SignInAndPlay"] = ("Sign in and play", "Đăng nhập và vào game"),
            ["PasswordLoginNoWebsite"] = ("This server has no website configured for password sign-in. Start the game with Play and sign in there.", "Server này chưa cấu hình trang web để đăng nhập bằng mật khẩu. Hãy bấm Vào game và đăng nhập trong game."),
            ["PasswordLoginMissingFields"] = ("Enter both your account name and password, or start the game with Play.", "Hãy nhập đầy đủ tài khoản và mật khẩu, hoặc bấm Vào game để đăng nhập trong game."),
            ["PasswordLoginInvalidFields"] = ("Account name or password is missing or too long. Check and try again, or start the game with Play.", "Tài khoản hoặc mật khẩu bị thiếu hoặc quá dài. Hãy kiểm tra lại, hoặc bấm Vào game."),
            ["PasswordLoginWrongCredentials"] = ("Incorrect account name or password. Try again, sign in on the website, or start the game with Play.", "Tài khoản hoặc mật khẩu không đúng. Hãy thử lại, đăng nhập trên trang web, hoặc bấm Vào game."),
            ["PasswordLoginTooManyTries"] = ("Too many sign-in attempts. Wait a moment, or start the game with Play and sign in there.", "Bạn thử đăng nhập quá nhiều lần. Hãy đợi một lát, hoặc bấm Vào game để đăng nhập trong game."),
            ["PasswordLoginWebsiteUnavailable"] = ("The server's website could not sign you in right now. Start the game with Play and sign in there.", "Trang web của server hiện không thể đăng nhập. Hãy bấm Vào game để đăng nhập trong game."),
            ["PlayOnPhone"] = ("Play on a phone (QR code) ›", "Chơi trên điện thoại (mã QR) ›"),
            ["PhoneTitle"] = ("Play on a phone", "Chơi trên điện thoại"),
            ["PhoneHint"] = ("Open the phone's camera and point it at the code. The game opens in the phone's browser.", "Mở camera điện thoại và hướng vào mã. Game sẽ mở trong trình duyệt của điện thoại."),
            ["PhoneHome"] = ("Same Wi-Fi", "Cùng Wi-Fi"),
            ["PhoneHomeHint"] = ("The phone must be in the same Wi-Fi as the server.", "Điện thoại phải dùng chung Wi-Fi với server."),
            ["PhoneTailscaleHint"] = ("From anywhere, if the phone joined the host's Tailscale network.", "Ở bất cứ đâu, nếu điện thoại đã vào mạng Tailscale của chủ server."),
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
            ["NoNewsSummary"] = ("Select Play to launch directly or check the server website for updates.", "Nhấn Vào game để bắt đầu hoặc xem trang chủ để biết tin tức."),
            ["NoNewsSummaryNotReady"] = ("Install or repair the game files first, or check the server website for updates.", "Hãy tải hoặc sửa tệp game trước, hoặc xem trang chủ để biết tin tức."),
            ["SettingsTitle"] = ("Client Settings", "Cài đặt trò chơi"),
            ["SettingsResolution"] = ("Screen Resolution", "Độ phân giải"),
            ["SettingsWindowMode"] = ("Window Mode", "Chế độ cửa sổ"),
            ["SettingsWindowed"] = ("Windowed", "Cửa sổ"),
            ["SettingsFullscreen"] = ("Fullscreen", "Toàn màn hình"),
            ["SettingsGraphicsPreset"] = ("Graphics quality", "Chất lượng đồ họa"),
            ["PresetLow"] = ("Low", "Thấp"),
            ["PresetMedium"] = ("Medium", "Trung bình"),
            ["PresetHigh"] = ("High", "Cao"),
            ["SettingsSound"] = ("Sound Effects", "Hiệu ứng âm thanh"),
            ["SettingsMusic"] = ("Background Music", "Nhạc nền"),
            ["SettingsVolume"] = ("Master volume", "Âm lượng"),
            ["SettingsLanguage"] = ("In-game language", "Ngôn ngữ trong game"),
            ["SettingsClientFolder"] = ("Game client folder", "Thư mục game"),
            ["SettingsSave"] = ("Save settings", "Lưu cài đặt"),
            ["SettingsCancel"] = ("Cancel", "Hủy"),
            ["SettingsReadOnlyWarning"] = ("User settings file client.ini is read-only. Check write permissions on your HNMO settings folder to save game settings.", "Tệp cài đặt client.ini đang ở chế độ chỉ đọc. Hãy kiểm tra quyền ghi của thư mục cài đặt HNMO để lưu cài đặt."),
            ["SupportTitle"] = ("Support & Maintenance", "Hỗ trợ & Bảo trì"),
            ["SupportRepairFiles"] = ("Repair files", "Sửa lỗi tệp game"),
            ["SupportReportProblem"] = ("Export problem report (.zip)", "Xuất báo lỗi (.zip)"),
            ["SupportCommunityLinks"] = ("Community & links", "Cộng đồng & liên kết"),
            ["SupportAccountFallback"] = ("Password sign-in (advanced)", "Đăng nhập bằng mật khẩu"),
            ["SupportAccountUser"] = ("Account username", "Tên tài khoản"),
            ["SupportAccountPassword"] = ("Password", "Mật khẩu"),
            ["SupportRememberCreds"] = ("Save securely in macOS Keychain", "Lưu an toàn trong macOS Keychain"),
            ["SupportSaveLogin"] = ("Save login", "Lưu đăng nhập"),
            ["SupportClearCreds"] = ("Clear saved credentials", "Xóa thông tin đã lưu"),
            ["SupportMacGatekeeperTip"] = ("macOS tip: if macOS blocks the app, click Done, open System Settings > Privacy & Security, and click Open Anyway. Terminal fallback: xattr -cr /Applications/HNMO.app.", "Mẹo macOS: nếu macOS chặn ứng dụng, bấm Xong (Done), mở Cài đặt hệ thống > Quyền riêng tư & Bảo mật rồi bấm Vẫn mở (Open Anyway). Hoặc chạy Terminal: xattr -cr /Applications/HNMO.app."),
            ["SupportCopyCommand"] = ("Copy command", "Sao chép lệnh"),
            ["SupportCommandCopied"] = ("Copied: xattr -cr /Applications/HNMO.app", "Đã sao chép: xattr -cr /Applications/HNMO.app"),
            ["AddServerTitle"] = ("Add server", "Thêm server"),
            ["AddServerPrompt"] = ("Enter server website URL or host:port", "Nhập URL trang chủ hoặc địa chỉ host:port"),
            ["AddServerPlaceholder"] = ("https://example.com or 127.0.0.1:44406", "https://example.com hoặc 127.0.0.1:44406"),
            ["AddServerButton"] = ("Add server", "Thêm server"),
            ["UpdateModalTitle"] = ("Update game", "Cập nhật game"),
            ["UpdateModalMessage"] = ("Version {0} is available ({1}). Install now before joining the realm?", "Phiên bản {0} đã sẵn sàng ({1}). Cập nhật ngay trước khi vào game?"),
            ["UpdateModalProceed"] = ("Update and play", "Cập nhật rồi chơi"),
            ["ErrorGameMissing"] = ("Game binary (HNMO-game.app / Main) was not found in the client folder. Run Repair files or reinstall the client.", "Không tìm thấy tệp chạy game (HNMO-game.app / Main) trong thư mục client. Hãy chạy Sửa lỗi tệp game hoặc cài lại client."),
            ["ErrorSaveFailed"] = (
                "Your servers or settings could not be saved. The file may be read-only or open in another program.",
                "Không thể lưu danh sách server hoặc cài đặt. Tệp có thể ở chế độ chỉ đọc hoặc đang được chương trình khác mở."),
            ["ErrorLaunchFailed"] = ("Unable to start the game client: {0}", "Không thể khởi chạy game: {0}"),
            ["ProgressVerifying"] = ("Verifying game files ({0}%)…", "Đang kiểm tra tệp game ({0}%)…"),
            ["ProgressDownloading"] = ("Downloading update ({0}%)…", "Đang tải bản cập nhật ({0}%)…"),
            ["ProgressRepairComplete"] = ("All {0} files verified cleanly.", "Đã kiểm tra xong toàn bộ {0} tệp, hoàn toàn khớp."),
            ["ProgressReportSaved"] = ("Diagnostic report exported to: {0}", "Đã xuất gói báo lỗi tại: {0}"),
            ["LatestVersionLabel"] = ("latest", "mới nhất"),
            ["NewsOpenInBrowser"] = ("Open in browser ›", "Mở trên trình duyệt ›"),
            ["AddServerInvalid"] = ("Invalid URL or host:port. Example: https://example.com or 127.0.0.1:44406", "URL hoặc host:port không hợp lệ. Ví dụ: https://example.com hoặc 127.0.0.1:44406"),
            ["AddServerHttpNotAllowed"] = ("Plain http:// addresses are only allowed on this computer. Use https:// or host:port.", "Địa chỉ http:// chỉ được phép trên máy này. Hãy dùng https:// hoặc host:port."),
            ["LinkWebsite"] = ("Website", "Trang chủ"),
            ["LinkDiscord"] = ("Discord", "Discord"),
            ["LinkFacebook"] = ("Facebook", "Facebook"),
            ["LinkRegister"] = ("Register", "Đăng ký"),
            ["LinkSupport"] = ("Support", "Hỗ trợ"),
            ["KeychainSaved"] = ("Saved securely in macOS Keychain.", "Đã lưu an toàn trong macOS Keychain."),
            ["KeychainCleared"] = ("Saved credentials cleared.", "Đã xóa thông tin đăng nhập đã lưu."),
            ["KeychainLocked"] = ("macOS Keychain is locked. Your existing saved login was kept untouched; please unlock Keychain or type your password for this session.", "macOS Keychain đang bị khóa. Thông tin đã lưu vẫn được giữ nguyên; hãy mở khóa Keychain hoặc nhập mật khẩu cho lần này."),
            ["KeychainDenied"] = ("Access to macOS Keychain was denied. Your existing saved login was kept untouched; you can type your password for this session.", "Quyền truy cập macOS Keychain đã bị từ chối. Thông tin đã lưu vẫn được giữ nguyên; bạn có thể nhập mật khẩu cho lần này."),
            ["KeychainTimedOut"] = ("macOS Keychain did not respond in time. Your existing saved login was kept untouched; please try again or type your password for this session.", "macOS Keychain phản hồi quá chậm. Thông tin đã lưu vẫn được giữ nguyên; hãy thử lại hoặc nhập mật khẩu cho lần này."),
            ["KeychainUnavailable"] = ("macOS Keychain is not available on this device. You can type your password for this session.", "macOS Keychain không khả dụng trên thiết bị này. Bạn có thể nhập mật khẩu cho lần này."),
            ["KeychainError"] = ("Unable to access macOS Keychain. Your existing saved login was kept untouched; you can type your password for this session.", "Không thể truy cập macOS Keychain. Thông tin đã lưu vẫn được giữ nguyên; bạn có thể nhập mật khẩu cho lần này."),
            ["ErrorHostProfileInvalid"] = ("Could not read hnmo-server.json. Ask the server host for a valid server file.", "Không đọc được hnmo-server.json. Hãy hỏi chủ server để lấy tệp server hợp lệ."),
            ["ErrorJoinUriInvalid"] = ("This join link is invalid or incomplete. Open the server website and try again.", "Liên kết vào game không hợp lệ hoặc bị thiếu. Hãy mở lại trang web server rồi thử lại."),
            ["ErrorInvalidHost"] = ("This server address is invalid. Edit or remove the server and try again.", "Địa chỉ server không hợp lệ. Hãy sửa hoặc xóa server này rồi thử lại."),
            ["ErrorMacGpuTooOld"] = ("This Mac's graphics chip is too old for the installed game. You can play in the browser.", "Chip đồ họa của máy Mac này quá cũ để chạy bản cài đặt. Bạn có thể chơi trên trình duyệt."),
            ["ActionPlayInBrowser"] = ("Play in the browser", "Chơi trên trình duyệt"),
            ["ErrorOpenBrowserFailed"] = ("Only https:// links can be opened in your browser.", "Chỉ mở được các liên kết https:// trên trình duyệt."),
            ["StatusLanScanEmpty"] = ("No servers found on your local network.", "Không tìm thấy server nào trong mạng nội bộ (LAN)."),
            ["StatusLanScanFound"] = ("Found {0} server(s) on your local network.", "Tìm thấy {0} server trong mạng nội bộ (LAN)."),
            ["PakErrorMissingFiles"] = ("Missing required game files ({0}). Run Repair files or reinstall.", "Thiếu tệp trò chơi bắt buộc ({0}). Hãy chạy Sửa lỗi tệp game hoặc cài lại."),
            ["PakErrorUnsignedBuild"] = ("Game files are missing a signature (unsigned test build).", "Tệp trò chơi chưa có chữ ký (bản thử nghiệm chưa ký)."),
            ["PakErrorInvalidSignature"] = ("Game data signature verification failed. Run Repair files.", "Chữ ký dữ liệu game không hợp lệ. Hãy chạy Sửa lỗi tệp game."),
            ["PakErrorInvalidManifest"] = ("Game data manifest is invalid. Run Repair files.", "Tệp kê khai dữ liệu game không hợp lệ. Hãy chạy Sửa lỗi tệp game."),
            ["PakErrorMismatch"] = ("Game data does not match its manifest. Run Repair files.", "Dữ liệu game không khớp với tệp kê khai. Hãy chạy Sửa lỗi tệp game."),
            ["ServerTabSaved"] = ("Saved Servers", "Server đã lưu"),
            ["ServerTabLocalLan"] = ("Local & LAN", "Nội bộ & LAN"),
            ["ServerTabCommunity"] = ("Community / Public Servers", "Server cộng đồng / công khai"),
            ["ServerBadgeLocal"] = ("Local Server", "Server trên máy này"),
            ["ServerBadgeLan"] = ("LAN Server", "Server mạng LAN"),
            ["ServerBadgePublic"] = ("Public Directory", "Danh bạ công khai"),
            ["RefreshingServers"] = ("Refreshing servers...", "Đang làm mới danh sách server..."),
            ["DirectoryOfflineEmpty"] = ("Could not reach the public server directory. Showing saved and local/LAN servers.", "Không thể kết nối danh bạ server công khai. Đang hiển thị server đã lưu và nội bộ/LAN."),
            ["AuthModeDirect"] = ("Direct Login", "Đăng nhập trực tiếp"),
            ["AuthModeWeb"] = ("Web Login", "Đăng nhập web"),
            ["AuthModeBothHint"] = ("Supports both Web SSO and direct in-game account login.", "Hỗ trợ cả đăng nhập SSO trên web và đăng nhập trực tiếp trong game."),
            ["JoinUntrustedHostTitle"] = ("Confirm new server", "Xác nhận server mới"),
            ["JoinUntrustedHostPrompt"] = ("Add and connect to \"{0}\" ({1}:{2})? Only proceed if you trust this server.", "Thêm và kết nối tới \"{0}\" ({1}:{2})? Chỉ tiếp tục nếu bạn tin tưởng server này."),
            ["JoinUntrustedHostWarning"] = ("Untrusted join link blocked or cancelled. Your saved servers were not changed.", "Liên kết vào game chưa tin cậy đã bị chặn hoặc hủy. Danh sách server đã lưu vẫn được giữ nguyên."),
            ["JoinUnsafeUrlBlocked"] = ("This server link uses an unsafe or unsupported address and was blocked for your protection.", "Liên kết server này dùng địa chỉ không an toàn hoặc không được hỗ trợ và đã bị chặn để bảo vệ bạn."),
            ["TakeoverProtectionHint"] = ("Your saved servers and login credentials stay protected against unexpected host changes.", "Danh sách server đã lưu và thông tin đăng nhập của bạn được bảo vệ trước các thay đổi server ngoài ý muốn."),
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

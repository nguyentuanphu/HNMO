// <copyright file="LauncherLocalization.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

/// <summary>
/// EN/VI localization strings for the HNMO desktop launcher.
/// </summary>
public static class LauncherLocalization
{
    private static readonly Dictionary<string, (string En, string Vi)> Strings = new(StringComparer.Ordinal)
    {
        ["AppTitle"] = ("HenryN Mu Online", "HenryN Mu Online"),
        ["CreditAndDisclaimer"] = (
            "Powered by HNMO, developed by HenryN · HNMO Developments only develops the software; this server is run by its host.",
            "Vận hành bởi HNMO, phát triển bởi HenryN · HNMO Developments chỉ phát triển phần mềm; máy chủ này do chủ máy chủ vận hành."),
        ["HostDisclaimerSuffix"] = (
            " · HNMO Developments only develops the software; this server is run by its host.",
            " · HNMO Developments chỉ phát triển phần mềm; máy chủ này do chủ máy chủ vận hành."),
        ["Servers"] = ("Servers", "Máy chủ"),
        ["FoundOnNetwork"] = ("Found on your network", "Tìm thấy trong mạng LAN"),
        ["AddServer"] = ("+ Add server by URL", "+ Thêm máy chủ bằng URL"),
        ["Play"] = ("Play", "Chơi"),
        ["PlayInBrowser"] = ("Play in the browser instead", "Chơi trên trình duyệt"),
        ["RepairFiles"] = ("Repair files", "Sửa lỗi tệp game"),
        ["RepairBeforePlayPrompt"] = ("Required packaged game data (Data\\hnmo.pak) is missing or damaged ({0}). Run Repair files now?", "Dữ liệu trò chơi đóng gói (Data\\hnmo.pak) bị thiếu hoặc lỗi ({0}). Bạn có muốn chạy Sửa lỗi tệp game ngay không?"),
        ["ReportProblem"] = ("Report a problem", "Báo lỗi"),
        ["Settings"] = ("Settings", "Cài đặt"),
        ["DeveloperCredit"] = ("Powered by HNMO, developed by HenryN", "Vận hành bởi HNMO, phát triển bởi HenryN"),
        ["Season"] = ("Season:", "Phiên bản:"),
        ["RememberMe"] = ("Remember me", "Ghi nhớ đăng nhập"),
        ["Username"] = ("Account:", "Tài khoản:"),
        ["Password"] = ("Password:", "Mật khẩu:"),
        ["SignInOnWebsite"] = ("Sign in on the website", "Đăng nhập trên trang web"),
        ["UsePasswordInstead"] = ("Use a password instead ▸", "Dùng mật khẩu thay thế ▸"),
        ["HidePasswordLogin"] = ("Use a password instead ▾", "Dùng mật khẩu thay thế ▾"),
        ["ServerOffline"] = ("Server offline", "Máy chủ ngoại tuyến"),
        ["NoNews"] = ("No server news yet.", "Chưa có tin tức máy chủ."),
        ["ScanningLan"] = ("Scanning local network…", "Đang quét mạng LAN…"),
        ["PlayersShort"] = ("players", "người chơi"),
        ["SettingsTitle"] = ("Client Settings", "Cài đặt trò chơi"),
        ["Resolution"] = ("Screen Resolution", "Độ phân giải"),
        ["ColorDepth"] = ("Color Depth", "Độ sâu màu"),
        ["Sound"] = ("Sound", "Âm thanh"),
        ["SoundEffects"] = ("Sound Effects", "Hiệu ứng âm thanh"),
        ["BackgroundMusic"] = ("Background Music", "Nhạc nền"),
        ["WindowMode"] = ("Window Mode", "Chế độ cửa sổ"),
        ["Ok"] = ("Save", "Lưu"),
        ["Cancel"] = ("Cancel", "Hủy"),
        ["News"] = ("News", "Tin tức"),
        ["Online"] = ("Online", "Trực tuyến"),
        ["Offline"] = ("Offline", "Ngoại tuyến"),
        ["Maintenance"] = ("Maintenance", "Bảo trì"),
        ["PlayersOnline"] = ("Players online:", "Người chơi:"),
        ["Ping"] = ("Ping:", "Độ trễ:"),
        ["LastPlayed"] = ("Last played:", "Chơi gần nhất:"),
        ["Never"] = ("Never", "Chưa chơi"),
        ["Graphics"] = ("Graphics:", "Đồ họa:"),
        ["Low"] = ("Low", "Thấp"),
        ["Medium"] = ("Medium", "Trung bình"),
        ["High"] = ("High", "Cao"),
        ["Language"] = ("Language:", "Ngôn ngữ:"),
        ["EnterServerUrl"] = ("Enter server website URL (e.g. https://play.example.com or http://localhost:8080 on this PC):", "Nhập URL trang web máy chủ (ví dụ https://play.example.com hoặc http://localhost:8080 trên máy này):"),
        ["NoServersYet"] = ("No server selected. Add a server by URL or click Play on desktop on a server's website.", "Chưa chọn máy chủ. Hãy thêm máy chủ bằng URL hoặc bấm Chơi trên máy tính trên trang web máy chủ."),
        ["ReportFolder"] = ("Folder:", "Thư mục:"),
        ["ReportFile"] = ("File:", "Tệp:"),
        ["ReportSavedPrompt"] = ("Problem report saved locally (nothing was uploaded):\n\n{0}\n\nIncluded files:\n{1}", "Báo cáo lỗi đã được lưu trên máy (không tự động gửi lên mạng):\n\n{0}\n\nCác tệp trong gói:\n{1}"),
        ["ReadyToPlay"] = ("Ready to play", "Sẵn sàng vào game"),
        ["UpdateAvailable"] = ("Update available", "Có bản cập nhật"),
        ["HeroHeadline"] = ("Return to HNMO", "Trở lại thế giới HNMO"),
        ["HeroSubtitle"] = ("Choose a server and season to continue your adventure with friends.", "Chọn máy chủ và season để tiếp tục cuộc phiêu lưu cùng bạn bè."),
        ["ViewServerNews"] = ("View {0} news ›", "Xem tin {0} ›"),
        ["ResumeSeason"] = ("↻ Resume {0}", "↻ Vào lại {0}"),
        ["SelectedServer"] = ("Selected server", "Máy chủ đang chọn"),
        ["ServerNews"] = ("Server news", "Tin máy chủ"),
        ["ViewAll"] = ("View all ›", "Xem tất cả ›"),
        ["SavedFromLastConnection"] = ("Saved from last connection", "Tin đã lưu từ lần kết nối trước"),
        ["ChooseSeason"] = ("Choose season", "Chọn season"),
        ["SavedServerDetail"] = ("Saved server", "Máy chủ đã lưu"),
        ["LanServerDetail"] = ("Found on LAN", "Tìm thấy trong mạng LAN"),
        ["PlayCta"] = ("▷ Play", "▷ Vào game"),
        ["UpdateAndPlayCta"] = ("↓ Update and play", "↓ Cập nhật rồi chơi"),
        ["UpdatingCta"] = ("Updating…", "Đang cập nhật…"),
        ["RetryConnectionCta"] = ("↻ Check connection again", "↻ Kiểm tra lại kết nối"),
        ["ServerUnreachableHint"] = ("Server did not respond. Retry or select another server.", "Máy chủ chưa phản hồi. Thử lại hoặc chọn máy chủ khác."),
        ["SignInWebShort"] = ("Web sign in", "Đăng nhập web"),
        ["PlayOnWebShort"] = ("Play on web ›", "Chơi trên web ›"),
        ["Support"] = ("Support", "Hỗ trợ"),
        ["ClientSupportTitle"] = ("Client support", "Hỗ trợ client"),
        ["RepairFilesDetail"] = ("Verify local installation and data files", "Kiểm tra dữ liệu cài đặt trên máy"),
        ["ReportProblemDetail"] = ("Create a local diagnostic zip package", "Tạo gói chẩn đoán lỗi trên máy"),
        ["ServerListActionsTitle"] = ("Server list", "Danh sách máy chủ"),
        ["AddServerShort"] = ("Add server", "Thêm máy chủ"),
        ["AddServerDetail"] = ("Save a server web address", "Lưu địa chỉ máy chủ của bạn bè"),
        ["EditServerShort"] = ("Edit server", "Sửa máy chủ"),
        ["EditServerDetail"] = ("Change name or URL of {0}", "Đổi tên hoặc URL của {0}"),
        ["RemoveServerShort"] = ("Remove server", "Xóa máy chủ"),
        ["RemoveServerDetail"] = ("Remove {0} from saved servers", "Xóa {0} khỏi danh sách đã lưu"),
        ["ServerNameLabel"] = ("Server name:", "Tên máy chủ:"),
        ["ServerUrlLabel"] = ("Server website URL:", "URL trang web máy chủ:"),
        ["InvalidServerUrlError"] = ("Please enter a valid http:// or https:// server URL.", "Vui lòng nhập URL máy chủ http:// hoặc https:// hợp lệ."),
        ["RemoveServerConfirm"] = ("Remove \"{0}\" from saved servers?", "Xóa \"{0}\" khỏi danh sách máy chủ đã lưu?"),
        ["ScanLan"] = ("Scan LAN", "Dò mạng LAN"),
        ["RescanLan"] = ("Scan LAN again", "Dò lại mạng LAN"),
        ["ScanLanDetail"] = ("Find servers on your local network", "Tìm máy chủ cùng mạng nội bộ"),
        ["UpdateConfirmTitle"] = ("Update game", "Cập nhật game"),
        ["UpdateConfirmBody"] = ("This server runs version {0} (local: {1}). Download, verify files, and launch the game?", "Máy chủ đang chạy phiên bản {0} (hiện tại: {1}). Tải bản cập nhật, xác minh tệp rồi vào game?"),
        ["UpdateConfirmCta"] = ("Update and play", "Cập nhật rồi chơi"),
        ["DownloadingFiles"] = ("Downloading and verifying {0}/{1}: {2}", "Đang tải và xác minh {0}/{1}: {2}"),
        ["Close"] = ("Close", "Đóng"),
        ["CommunitySupportLinks"] = ("Community & support", "Cộng đồng & hỗ trợ"),
        ["PasswordSignInFallback"] = ("Password sign-in (advanced)", "Đăng nhập bằng mật khẩu"),
        ["Latency"] = ("ping", "độ trễ"),
        ["PlayersOnlineCount"] = ("{0} players online", "{0} người chơi online"),
        ["RepairingDownloading"] = ("Verifying and repairing client files…", "Đang kiểm tra và sửa lỗi tệp client…"),
        ["RepairFailed"] = ("Repair could not download missing files. Connect to a server or check your connection.", "Không thể tải tệp sửa lỗi. Hãy kết nối tới máy chủ hoặc kiểm tra lại mạng."),
        ["RestartingToFinishUpdate"] = ("Restarting launcher to finish update…", "Đang khởi động lại launcher để hoàn tất cập nhật…"),
        ["RecoveryRequiredMsg"] = ("A previous client update did not finish cleanly and needs recovery before starting the game. Run Repair files or retry recovery.", "Bản cập nhật trước chưa hoàn tất và cần khôi phục trước khi vào game. Hãy chạy Sửa lỗi tệp game hoặc thử khôi phục lại."),
        ["MandatoryUpdateRequired"] = ("This server requires updating to {0} before launching.", "Máy chủ yêu cầu cập nhật lên phiên bản {0} trước khi vào game."),
        ["UpdateCancelled"] = ("Client update was cancelled. Previous files remain unchanged.", "Đã hủy cập nhật client. Các tệp cũ vẫn được giữ nguyên."),
        ["UpdateNoSource"] = ("No signed update server or hub URL is available for this server.", "Chưa có nguồn cập nhật có chữ ký hợp lệ cho máy chủ này."),
        ["SettingsSaveWarningTitle"] = ("Settings warning", "Cảnh báo cài đặt"),
        ["SettingsSaveWarningBody"] = ("Your game settings could not be saved. Please try again.\n{0}", "Không thể lưu cài đặt trò chơi. Vui lòng thử lại.\n{0}"),
        ["ServersSaveFailed"] = ("The server list could not be saved: {0}", "Không thể lưu danh sách máy chủ: {0}"),
        ["LoginSaveFailed"] = ("Your login could not be saved. You can still play.\n{0}", "Không thể lưu thông tin đăng nhập. Bạn vẫn có thể vào game.\n{0}"),
        ["LaunchErrorTitle"] = ("Can't start the game", "Không thể mở game"),
        ["LaunchNoHost"] = ("The server has no address.", "Máy chủ chưa có địa chỉ."),
        ["LaunchNoGame"] = ("The game file was not found. Run Repair files from Support.", "Không tìm thấy tệp game. Hãy chạy Sửa lỗi tệp game trong mục Hỗ trợ."),
        ["LaunchBadHost"] = ("The game can't use the address \"{0}\".", "Game không thể dùng địa chỉ \"{0}\"."),
        ["LaunchUnknownHost"] = ("The address \"{0}\" was not found. Check the address and your connection.", "Không tìm thấy địa chỉ \"{0}\". Hãy kiểm tra địa chỉ và kết nối mạng."),
    };

    /// <summary>Gets a localized string for <paramref name="key"/> in <paramref name="language"/> (<c>en</c> or <c>vi</c>).</summary>
    public static string Get(string key, string language)
    {
        if (!Strings.TryGetValue(key, out var pair))
        {
            return key;
        }

        return string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase) ? pair.Vi : pair.En;
    }
}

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
        ["EnterServerUrl"] = ("Enter server website URL (e.g. https://play.example.com or http://192.168.1.10:8080):", "Nhập URL trang web máy chủ (ví dụ https://play.example.com hoặc http://192.168.1.10:8080):"),
        ["NoServersYet"] = ("No server selected. Add a server by URL or click Play on desktop on a server's website.", "Chưa chọn máy chủ. Hãy thêm máy chủ bằng URL hoặc bấm Chơi trên máy tính trên trang web máy chủ."),
        ["ReportFolder"] = ("Folder:", "Thư mục:"),
        ["ReportFile"] = ("File:", "Tệp:"),
        ["ReportSavedPrompt"] = ("Problem report saved locally (nothing was uploaded):\n\n{0}\n\nIncluded files:\n{1}", "Báo cáo lỗi đã được lưu trên máy (không tự động gửi lên mạng):\n\n{0}\n\nCác tệp trong gói:\n{1}"),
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

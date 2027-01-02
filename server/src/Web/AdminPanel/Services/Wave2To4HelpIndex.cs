// <copyright file="Wave2To4HelpIndex.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

/// <summary>
/// EN/VI Admin Search Index and <c>(i)</c> InfoTip metadata for every Wave 2, Wave 3, and Wave 4 feature area.
/// </summary>
public sealed record Wave2To4InfoTipEntry(
    string TopicId,
    string Route,
    string TitleEn,
    string TitleVi,
    string SearchKeywords,
    string WhatItChangesEn,
    string WhatItChangesVi,
    string ImpactEn,
    string ImpactVi,
    bool RequiresRestart);

/// <summary>
/// Central EN/VI search and InfoTip coverage index for Wave 2/3/4 AdminPanel features.
/// </summary>
public static class Wave2To4HelpIndex
{
    /// <summary>
    /// All 8 Wave 2/3/4 feature topics with verified <see cref="AdminNavCatalog"/> routes and EN/VI InfoTips.
    /// </summary>
    public static IReadOnlyList<Wave2To4InfoTipEntry> All { get; } =
    [
        new(
            "cross-host-giao-luu",
            "arena",
            "Cross-Host Giao Lưu & Equalized Fair-Play",
            "Giao Lưu Liên Host & Đấu Công bằng Chuẩn hóa",
            "giao luu cross-host equalized fair-play arena match",
            "Configures cross-host Arena rooms, equalized gear/stat caps, and friendly challenge schedules.",
            "Cấu hình phòng Arena giao lưu liên host, chuẩn hóa trang bị/chỉ số công bằng và lịch thi đấu.",
            "Changes apply to upcoming Arena matches; active matches finish under their current rules.",
            "Thay đổi áp dụng cho các trận Arena sắp tới; trận đang diễn ra giữ nguyên luật cũ.",
            false),
        new(
            "engagement-suite",
            "missions-rewards",
            "Engagement Suite (Daily Quests, Off-Store, Weekly Rankings)",
            "Bộ Giữ chân Người chơi (Nhiệm vụ ngày, Off-Store, BXH Tuần)",
            "engagement daily quests pass off-store weekly rankings",
            "Manages Daily Quests Pass, Off-Store offline vending, and Weekly Rankings using Hub-safe opt-in defaults.",
            "Quản lý Nhiệm vụ hằng ngày, Treo bán Off-Store và Bảng xếp hạng tuần với mặc định an toàn từ Hub.",
            "Updates player retention rewards and ranking cycles without altering core combat balance.",
            "Cập nhật phần thưởng giữ chân và chu kỳ xếp hạng mà không ảnh hưởng cân bằng chiến đấu.",
            false),
        new(
            "host-referral",
            "",
            "Host Referral Program",
            "Chương trình Giới thiệu Host",
            "referral invite hnmo.au milestone welcome trial",
            "Displays your copyable hnmo.au/?ref= invite link and progress toward the steps the HNMO team has set when enabled on Hub (hidden while the program is off).",
            "Hiển thị liên kết mời hnmo.au/?ref= và tiến độ theo các mốc do đội ngũ HNMO thiết lập khi được bật trên Hub (ẩn khi chương trình tắt).",
            "Fail-closed hidden when disabled; zero cash payouts and zero gameplay stat advantages.",
            "Tự động ẩn khi tắt trên Hub; không quy đổi tiền mặt và không tăng chỉ số trong game.",
            false),
        new(
            "custom-branding",
            "brand",
            "Custom Branding & Multi-Surface Identity",
            "Thương hiệu Riêng & Nhận diện Đa giao diện",
            "brand logo name colors preview launcher web",
            "Sets your unique server name, uploaded logo, theme colors, and unified brand preview across Launcher, Web, and AdminPanel.",
            "Thiết lập tên server riêng, logo tải lên, màu chủ đạo và xem trước đồng bộ trên Launcher, Web và AdminPanel.",
            "Refreshes public portal and client branding immediately after saving.",
            "Cập nhật nhận diện trên cổng web và client ngay sau khi lưu.",
            false),
        new(
            "server-presets",
            "servers",
            "1-Click Server Presets (Easy / Medium / Hard & Shop +0)",
            "Cấu hình nhanh 1-Click (Easy / Medium / Hard & Shop +0)",
            "preset easy medium hard shop original +0 bot gear autoplay",
            "Applies 1-Click difficulty, Shop Original +0, Bot Gear Tier, and AutoPlay Host Policy presets across Seasons.",
            "Áp dụng nhanh độ khó Easy/Medium/Hard, Shop Nguyên bản +0, Cấp trang bị Bot và Chính sách AutoPlay.",
            "Creates an undo baseline snapshot; Classic 0.97d always keeps AutoPlay locked off.",
            "Tự tạo bản lưu hoàn tác; riêng Classic 0.97d luôn khóa tắt AutoPlay.",
            true),
        new(
            "bots-ai",
            "bots",
            "Bots & Ambient AI Players",
            "Bot AI & Người chơi Nền",
            "bots ai ambient test gear tier spawn monitor",
            "Controls ambient AI bot counts, Bot Gear Tier appearance, and test-bot simulation schedules.",
            "Điều chỉnh số lượng Bot AI nền, bậc trang bị hiển thị và lịch mô phỏng bot thử nghiệm.",
            "Adjusts active bot population cleanly without touching real player drop tables.",
            "Điều chỉnh số bot hoạt động mà không làm thay đổi tỷ lệ rớt đồ của người chơi thật.",
            false),
        new(
            "streamline-setup",
            "finish-setup",
            "Streamlined Setup Wizard & Cookie Preflight",
            "Trình Thiết lập Tinh gọn & Kiểm tra Cookie",
            "setup wizard streamline cookie preflight local admin quick help",
            "Guides first-run server naming, difficulty/shop presets, cookie-preflight local admin fallback, and ready-to-play launchpad.",
            "Hướng dẫn đặt tên server, chọn cấu hình nhanh, tạo admin cục bộ khi chặn cookie và bảng khởi chạy nhanh.",
            "Preserves existing checklist progress cleanly for both embedded Launcher and browser setup.",
            "Giữ nguyên tiến độ thiết lập hiện có cho cả Launcher nhúng và trình duyệt.",
            false),
        new(
            "cloudflare-tunnel",
            "domain-https",
            "1-Click Cloudflare Tunnel (Zero Port Forwarding)",
            "Cloudflare Tunnel 1 Chạm (Không cần mở cổng Router)",
            "cloudflare tunnel https share online zero port forwarding",
            "Starts a free HTTPS Cloudflare Tunnel so friends can join immediately without configuring router port forwarding.",
            "Khởi chạy đường hầm HTTPS Cloudflare Tunnel miễn phí để bạn bè vào chơi ngay mà không cần mở cổng router.",
            "Generates a copyable public HTTPS invite URL while keeping your local LAN/loopback play intact.",
            "Tạo liên kết HTTPS công khai sao chép nhanh mà vẫn giữ nguyên kết nối LAN/cục bộ.",
            false),
    ];

    /// <summary>
    /// Searches Wave 2/3/4 InfoTip entries by EN/VI title, keywords, or descriptions.
    /// </summary>
    public static IReadOnlyList<Wave2To4InfoTipEntry> Search(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return All;
        }

        var term = query.Trim();
        return All
            .Where(e =>
                e.TitleEn.Contains(term, StringComparison.OrdinalIgnoreCase)
                || e.TitleVi.Contains(term, StringComparison.OrdinalIgnoreCase)
                || e.SearchKeywords.Contains(term, StringComparison.OrdinalIgnoreCase)
                || e.WhatItChangesEn.Contains(term, StringComparison.OrdinalIgnoreCase)
                || e.WhatItChangesVi.Contains(term, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }
}

// <copyright file="Wave6HubBrainI18nCatalog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

/// <summary>
/// EN/VI localized copy, &lt;InfoTip /&gt; hover guides, and Search Index entries for
/// Wave 6 Hub Brain Expansion (<c>MS-AL-01</c> + <c>HBX-AL-01</c>):
/// Hub Studio Launchpad, Smart Diagnostics, Cloud Brand Studio, Public Directory opt-in,
/// and Holiday Scheduler.
/// </summary>
public static class Wave6HubBrainI18nCatalog
{
    /// <summary>Localized EN/VI &lt;InfoTip /&gt; and search metadata entry.</summary>
    public sealed record HubBrainGuideEntry(
        string Key,
        string FeatureSwitch,
        string Route,
        string TitleEn,
        string TitleVi,
        string SummaryEn,
        string SummaryVi,
        string WhatItChangesEn,
        string WhatItChangesVi,
        string ImpactEn,
        string ImpactVi,
        bool RequiresRestart,
        IReadOnlyList<string> SearchKeywords);

    /// <summary>Canonical 5 Hub Brain / Studio entries for Wave 6.</summary>
    public static IReadOnlyList<HubBrainGuideEntry> Entries { get; } =
    [
        new(
            Key: "hub-studio-launchpad",
            FeatureSwitch: "custom-modules:enabled",
            Route: "/custom-modules-status",
            TitleEn: "Hub Studio Launchpad & Custom Modules Status",
            TitleVi: "Bệ phóng Hub Studio & Trạng thái Module Tùy chỉnh",
            SummaryEn: "Inspect Ed25519-signed Custom Module packs, referral time-gate progress, and launch Hub Studio.",
            SummaryVi: "Xem trạng thái các gói Module Tùy chỉnh có chữ ký Ed25519, tiến độ mốc giới thiệu và mở Hub Studio.",
            WhatItChangesEn: "Shows read-only active/locked/expired status for all 5 Custom Modules and opens Hub Studio on hnmo.au.",
            WhatItChangesVi: "Hiển thị trạng thái đang bật/khóa/hết hạn của 5 Module Tùy chỉnh và mở Hub Studio trên hnmo.au.",
            ImpactEn: "Zero editor code runs locally; signed packs sync on demand with fail-closed vanilla fallback.",
            ImpactVi: "Không chạy trình chỉnh sửa cục bộ; gói đã ký đồng bộ khi bấm nút và tự hoàn tác an toàn khi tắt.",
            RequiresRestart: false,
            SearchKeywords: ["hub studio", "launchpad", "custom modules", "module tuy chinh", "be phong", "referral"]),
        new(
            Key: "smart-diagnostics",
            FeatureSwitch: "hub-brain:smart-diagnostics",
            Route: "/smart-diagnostics",
            TitleEn: "Hub Smart Diagnostics (0–100 Health Score)",
            TitleVi: "Chẩn đoán Thông minh Hub (Điểm Sức khỏe 0–100)",
            SummaryEn: "Run on-demand Quick Diagnose with < 10 KB secret/PII redaction preview and g01..g30 guide links.",
            SummaryVi: "Chạy Chẩn đoán nhanh theo yêu cầu với bản xem trước đã ẩn bí mật/PII (< 10 KB) và gợi ý video g01..g30.",
            WhatItChangesEn: "Scrubs tokens, passwords, IPs, emails, and disk paths locally before sending an on-demand diagnostic check.",
            WhatItChangesVi: "Tự động xóa token, mật khẩu, IP, email và đường dẫn đĩa trước khi gửi kiểm tra chẩn đoán.",
            ImpactEn: "Returns a 0–100 health score and contextual Video Guide links without modifying server config.",
            ImpactVi: "Trả về điểm sức khỏe 0–100 và liên kết Video Hướng dẫn phù hợp mà không tự sửa cấu hình.",
            RequiresRestart: false,
            SearchKeywords: ["smart diagnostics", "quick diagnose", "health score", "chan doan", "diem suc khoe"]),
        new(
            Key: "cloud-brand-studio",
            FeatureSwitch: "hub-brain:cloud-brand-studio",
            Route: "/brand",
            TitleEn: "Cloud Brand Studio (Referral Tier 1)",
            TitleVi: "Cloud Brand Studio (Mốc Giới thiệu Bậc 1)",
            SummaryEn: "Upload and optimize Logo, Icon, and Launcher/Web backgrounds on hnmo.au with Ed25519 brand packs.",
            SummaryVi: "Tải lên và tối ưu Logo, Icon, hình nền Launcher/Web trên hnmo.au qua gói thương hiệu ký Ed25519.",
            WhatItChangesEn: "Launches Cloud Brand Studio on hnmo.au when Referral Tier 1 and Hub policy are active.",
            WhatItChangesVi: "Mở Cloud Brand Studio trên hnmo.au khi đạt Mốc Giới thiệu Bậc 1 và chính sách Hub đang bật.",
            ImpactEn: "Reverts cleanly to default HNMO branding with zero broken images if expired or disabled.",
            ImpactVi: "Tự động quay về nhận diện mặc định HNMO không lỗi ảnh nếu hết hạn hoặc bị tắt.",
            RequiresRestart: false,
            SearchKeywords: ["cloud brand studio", "brand pack", "logo", "thuong hieu dam may", "tier 1"]),
        new(
            Key: "public-directory-opt-in",
            FeatureSwitch: "hub-brain:public-directory",
            Route: "/host-profile",
            TitleEn: "Public Server Directory Opt-In (hnmo.au/servers)",
            TitleVi: "Đăng ký Danh bạ Server Công khai (hnmo.au/servers)",
            SummaryEn: "Double fail-closed opt-in to list your server card with real online count and HTTPS Play on Web link.",
            SummaryVi: "Cơ chế tắt mặc định 2 lớp để hiển thị thẻ server kèm số người chơi thật và nút Chơi trên Web HTTPS.",
            WhatItChangesEn: "Controls local directoryOptIn (false by default) alongside the global Hub directory switch.",
            WhatItChangesVi: "Bật/tắt tùy chọn directoryOptIn cục bộ (mặc định tắt) song song với công tắc chung trên Hub.",
            ImpactEn: "Hides your server immediately if either local opt-in or the Hub switch is turned off.",
            ImpactVi: "Ẩn server ngay lập tức nếu tùy chọn cục bộ hoặc công tắc Hub chuyển sang tắt.",
            RequiresRestart: false,
            SearchKeywords: ["public directory", "directory opt-in", "danh ba cong khai", "hnmo.au/servers", "play on web"]),
        new(
            Key: "holiday-scheduler",
            FeatureSwitch: "hub-brain:holiday-scheduler",
            Route: "/timetable",
            TitleEn: "Holiday & Seasonal Preset Scheduler",
            TitleVi: "Lịch Sự kiện Lễ & Mùa (Holiday Scheduler)",
            SummaryEn: "Opt in to Hub-signed Tet, Christmas, and Seasonal Boss packs with automatic end-time revert.",
            SummaryVi: "Tham gia gói sự kiện Tết, Giáng Sinh và Boss theo mùa có chữ ký Hub và tự hoàn tác khi hết giờ.",
            WhatItChangesEn: "Requires explicit hostOptIn and applies seasonal rates/bosses within Classic 0.97d purity bounds.",
            WhatItChangesVi: "Yêu cầu hostOptIn chủ động và áp dụng gói sự kiện theo mùa trong giới hạn chuẩn Classic 0.97d.",
            ImpactEn: "Automatically restores prior local rates and boss tables once the scheduled end time passes.",
            ImpactVi: "Tự động khôi phục tỉ lệ và bảng boss ban đầu ngay khi qua thời điểm kết thúc.",
            RequiresRestart: false,
            SearchKeywords: ["holiday scheduler", "seasonal", "tet", "christmas", "lich le", "su kien mua"]),
    ];

    /// <summary>Searches Wave 6 Hub Brain entries across EN/VI titles, summaries, routes, and keywords.</summary>
    public static IReadOnlyList<HubBrainGuideEntry> Search(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Entries;
        }

        var term = query.Trim();
        return Entries
            .Where(e =>
                e.TitleEn.Contains(term, StringComparison.OrdinalIgnoreCase)
                || e.TitleVi.Contains(term, StringComparison.OrdinalIgnoreCase)
                || e.SummaryEn.Contains(term, StringComparison.OrdinalIgnoreCase)
                || e.SummaryVi.Contains(term, StringComparison.OrdinalIgnoreCase)
                || e.Route.Contains(term, StringComparison.OrdinalIgnoreCase)
                || e.FeatureSwitch.Contains(term, StringComparison.OrdinalIgnoreCase)
                || e.SearchKeywords.Any(k => k.Contains(term, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
    }

    /// <summary>Helper for EN/VI UI strings.</summary>
    public static string L(string en, string vi, CultureInfo? culture = null)
    {
        var c = culture ?? CultureInfo.CurrentUICulture;
        return c.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;
    }
}

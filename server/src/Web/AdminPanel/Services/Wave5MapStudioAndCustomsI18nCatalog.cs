// <copyright file="Wave5MapStudioAndCustomsI18nCatalog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

/// <summary>
/// Canonical EN/VI localization, &lt;InfoTip /&gt; hover guides, and Search Index entries for
/// Wave 5 HNMO Map Studio (Chảo lửa Lorencia / Swap Object / PK Brush),
/// all 5 Custom Modules, and Referral Time-Gate Tracking UI.
/// </summary>
public static class Wave5MapStudioAndCustomsI18nCatalog
{
    /// <summary>Localized EN/VI &lt;InfoTip /&gt; and search metadata entry.</summary>
    public sealed record LocalizedGuideEntry(
        string Key,
        string Group,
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

    /// <summary>HNMO Map Studio entries (Chảo lửa Lorencia, Swap Object, PK Brush).</summary>
    public static IReadOnlyList<LocalizedGuideEntry> MapStudioEntries { get; } =
    [
        new(
            Key: "map-studio-chao-lua-lorencia",
            Group: "map-studio",
            Route: "/world-editor",
            TitleEn: "Lorencia Fire Pit (Chao Lua PK Arena)",
            TitleVi: "Chảo lửa Lorencia (Đấu trường PK)",
            SummaryEn: "Carve or restore the Lorencia central PvP fire-pit arena with clear safezone borders.",
            SummaryVi: "Tạo hoặc khôi phục khu vực Chảo lửa Lorencia với ranh giới vùng an toàn và vùng PK rõ ràng.",
            WhatItChangesEn: "Updates Lorencia terrain PK/safezone flags and arena props in EncTerrain0.att and GameConfiguration.",
            WhatItChangesVi: "Cập nhật cờ vùng PK/an toàn và vật thể đấu trường Lorencia trong EncTerrain0.att và GameConfiguration.",
            ImpactEn: "Players inside the Lorencia Fire Pit can duel immediately while surrounding town tiles stay safe.",
            ImpactVi: "Người chơi bước vào Chảo lửa Lorencia có thể PK ngay trong khi khu vực thành xung quanh vẫn an toàn.",
            RequiresRestart: false,
            SearchKeywords: ["chao lua", "chảo lửa", "lorencia", "fire pit", "pvp arena", "map studio", "world editor"]),
        new(
            Key: "map-studio-swap-object",
            Group: "map-studio",
            Route: "/world-editor",
            TitleEn: "Swap Object (3D Prop Replacer)",
            TitleVi: "Đổi vật thể 3D (Swap Object)",
            SummaryEn: "Swap selected 3D map props, statues, trees, or structures in-place while preserving coordinates.",
            SummaryVi: "Thay thế trực tiếp vật thể 3D trên bản đồ (tượng, cây, công trình) mà vẫn giữ nguyên tọa độ.",
            WhatItChangesEn: "Replaces the selected EncTerrainN.obj model index, rotation, and scale without shifting spawn tiles.",
            WhatItChangesVi: "Thay đổi mã mô hình, góc xoay và tỉ lệ của vật thể trong EncTerrainN.obj mà không làm lệch ô bãi quái.",
            ImpactEn: "Refreshes the 3D scene and rebuilds worldN.hpk so Web and Desktop clients render the new object.",
            ImpactVi: "Làm mới cảnh 3D và đóng gói lại worldN.hpk để Web và Desktop Client hiển thị đúng vật thể mới.",
            RequiresRestart: false,
            SearchKeywords: ["swap object", "doi vat the", "đổi vật thể", "3d prop", "model", "map studio", "world editor"]),
        new(
            Key: "map-studio-pk-brush",
            Group: "map-studio",
            Route: "/terrain-editor",
            TitleEn: "PK Brush (PvP Zone Painter)",
            TitleVi: "Cọ vẽ vùng PK (PK Brush)",
            SummaryEn: "Paint free-PK combat zones or revert tiles back to non-PvP safezone with adjustable brush radius.",
            SummaryVi: "Tô trực tiếp các ô cho phép PK tự do hoặc chuyển ngược về vùng an toàn với kích thước cọ tùy chỉnh.",
            WhatItChangesEn: "Toggles tile safezone/PK flags on the 256x256 terrain grid and syncs web/server terrain files.",
            WhatItChangesVi: "Bật/tắt cờ vùng an toàn và vùng PK trên lưới địa hình 256x256 và đồng bộ tệp địa hình web/server.",
            ImpactEn: "Controls where players can attack each other without affecting monster spawn coordinates.",
            ImpactVi: "Quyết định khu vực người chơi được phép giao chiến mà không ảnh hưởng tọa độ bãi quái.",
            RequiresRestart: false,
            SearchKeywords: ["pk brush", "co pk", "cọ pk", "vung pk", "vùng pk", "safezone", "map studio", "terrain editor"]),
    ];

    /// <summary>All 5 Custom Modules EN/VI localization, InfoTip, and Search Index entries.</summary>
    public static IReadOnlyList<LocalizedGuideEntry> CustomModuleEntries { get; } =
    [
        new(
            Key: "custom-module-ranks",
            Group: "custom-module",
            Route: "/custom-ranks",
            TitleEn: "Custom Ranks & Titles",
            TitleVi: "Danh hiệu tùy chỉnh (Custom Ranks)",
            SummaryEn: "Create unlockable EN/VI nameplate titles, priority rules, and passive attribute bonuses.",
            SummaryVi: "Tạo danh hiệu hiển thị cạnh tên nhân vật EN/VI, thứ tự ưu tiên và chỉ số cộng thêm.",
            WhatItChangesEn: "Defines custom player rank/title tiers, unlock conditions, priority, and /title selection.",
            WhatItChangesVi: "Thiết lập các bậc danh hiệu tùy chỉnh, điều kiện mở khóa, độ ưu tiên và lệnh /title.",
            ImpactEn: "Applies nameplate titles and stat bonuses across Season 6.3, Season 9, Arena, and Classic 0.97d.",
            ImpactVi: "Áp dụng danh hiệu và chỉ số cộng thêm cho cả Season 6.3, Season 9, Arena và Classic 0.97d.",
            RequiresRestart: false,
            SearchKeywords: ["custom ranks", "danh hieu", "danh hiệu", "title", "/title", "custom module"]),
        new(
            Key: "custom-module-talismans",
            Group: "custom-module",
            Route: "/talismans",
            TitleEn: "Talismans & Figurines",
            TitleVi: "Bùa & Tượng cộng chỉ số (Talismans)",
            SummaryEn: "Configure passive inventory talismans, linked buffs, and stat-grant consumable caps.",
            SummaryVi: "Cấu hình bùa tăng chỉ số thụ động khi mang trong túi và giới hạn sách/tượng cộng điểm.",
            WhatItChangesEn: "Sets inventory talisman passive bonuses, linked buffs, and per-character stat consumable caps.",
            WhatItChangesVi: "Chỉnh chỉ số thụ động của bùa trong hành trang, buff đi kèm và giới hạn dùng vật phẩm cộng điểm.",
            ImpactEn: "Updates passive character stats automatically when players carry or consume configured talismans.",
            ImpactVi: "Tự động cộng chỉ số nhân vật khi người chơi mang bùa trong túi hoặc sử dụng vật phẩm cộng điểm.",
            RequiresRestart: false,
            SearchKeywords: ["talismans", "bua", "bùa", "tuong", "tượng", "figurines", "custom module"]),
        new(
            Key: "custom-module-mounts",
            Group: "custom-module",
            Route: "/mounts",
            TitleEn: "Mount Chain (Shift+U)",
            TitleVi: "Chuỗi thú cưỡi (Shift+U)",
            SummaryEn: "Configure Golden Boss shard drops, Shift+U mount crafting recipes, and PvM stat bonuses.",
            SummaryVi: "Cấu hình rơi mảnh từ Boss Hoàng Kim, công thức nâng cấp Shift+U và chỉ số PvM của thú cưỡi.",
            WhatItChangesEn: "Configures Shift+U mount chain crafting, shard costs, and PvM stat bonuses.",
            WhatItChangesVi: "Cấu hình chế tạo chuỗi thú cưỡi Shift+U, chi phí mảnh ghép và chỉ số PvM.",
            ImpactEn: "Controls progression speed and combat bonuses for upgraded mounts without editing raw item tables.",
            ImpactVi: "Kiểm soát tốc độ nâng cấp và sức mạnh thú cưỡi mà không cần sửa bảng vật phẩm thô.",
            RequiresRestart: false,
            SearchKeywords: ["mounts", "thu cuoi", "thú cưỡi", "shift+u", "mount chain", "custom module"]),
        new(
            Key: "custom-module-marriage",
            Group: "custom-module",
            Route: "/marriage",
            TitleEn: "Marriage System (/marry)",
            TitleVi: "Hệ thống Kết hôn (/marry)",
            SummaryEn: "Set /marry Devias ceremony rules, couple buffs, partner warp, and divorce fees.",
            SummaryVi: "Thiết lập nghi lễ kết hôn tại Devias, buff cặp đôi, dịch chuyển tới bạn đời và phí ly hôn.",
            WhatItChangesEn: "Controls Shift+M /marry proposals, wedding location, couple buffs, warp, and divorce fees.",
            WhatItChangesVi: "Điều chỉnh cầu hôn Shift+M /marry, địa điểm cưới, buff cặp đôi, dịch chuyển và phí ly hôn.",
            ImpactEn: "Enables social couple gameplay and public wedding rankings on the server website.",
            ImpactVi: "Mở tính năng cặp đôi trong game và hiển thị bảng xếp hạng kết hôn trên website.",
            RequiresRestart: false,
            SearchKeywords: ["marriage", "ket hon", "kết hôn", "/marry", "shift+m", "custom module"]),
        new(
            Key: "custom-module-leftovers",
            Group: "custom-module",
            Route: "/leftovers",
            TitleEn: "Combining Leftovers (Shift+O)",
            TitleVi: "Đổi đồ dư & Nâng hộp (Shift+O)",
            SummaryEn: "Define Shift+O box upgrade recipes and NPC surplus item exchange rewards.",
            SummaryVi: "Thiết lập công thức nâng cấp hộp Shift+O và gói đổi nguyên liệu dư lấy phần thưởng.",
            WhatItChangesEn: "Enables Shift+O / NPC leftover item combining into upgraded reward boxes.",
            WhatItChangesVi: "Bật ghép đồ dư qua Shift+O hoặc NPC thành các hộp phần thưởng bậc cao hơn.",
            ImpactEn: "Keeps surplus drops valuable and improves mid-to-late-game item economy.",
            ImpactVi: "Giúp vật phẩm dư thừa có giá trị tái chế và cân bằng kinh tế trong game.",
            RequiresRestart: false,
            SearchKeywords: ["leftovers", "do du", "đồ dư", "nang hop", "nâng hộp", "shift+o", "custom module"]),
    ];

    /// <summary>Referral Time-Gate Tracking UI EN/VI localized strings, InfoTip, and Search Index entries.</summary>
    public static IReadOnlyList<LocalizedGuideEntry> ReferralTimeGateEntries { get; } =
    [
        new(
            Key: "referral-time-gate-tracking",
            Group: "referral-time-gate",
            Route: "/host-profile",
            TitleEn: "Referral Time-Gate Tracking",
            TitleVi: "Theo dõi Mốc Thời gian Giới thiệu (Time-Gate)",
            SummaryEn: "Track referred host onboarding windows, active uptime verification, and time-gated reward eligibility.",
            SummaryVi: "Theo dõi thời hạn xác minh host được mời, thời gian hoạt động thực tế và điều kiện nhận thưởng theo mốc.",
            WhatItChangesEn: "Displays read-only referral time-gate countdowns, verification milestones, and fail-closed Hub status.",
            WhatItChangesVi: "Hiển thị đồng hồ đếm ngược mốc thời gian giới thiệu, trạng thái xác minh và chế độ khóa an toàn khi tắt Hub.",
            ImpactEn: "Prevents duplicate or instant self-referral abuse while giving hosts clear EN/VI milestone progress.",
            ImpactVi: "Ngăn gian lận tự mời hoặc tạo tài khoản ảo, đồng thời giúp host theo dõi tiến độ nhận thưởng rõ ràng.",
            RequiresRestart: false,
            SearchKeywords: ["referral", "time-gate", "time gate", "gioi thieu", "giới thiệu", "moc thoi gian", "mốc thời gian"]),
    ];

    /// <summary>UI labels for Referral Time-Gate Tracking status states.</summary>
    public static IReadOnlyDictionary<string, (string En, string Vi)> ReferralTimeGateLabels { get; } =
        new Dictionary<string, (string En, string Vi)>(StringComparer.OrdinalIgnoreCase)
        {
            ["panel.title"] = ("Referral Time-Gate Tracker", "Theo dõi Mốc Thời gian Giới thiệu"),
            ["status.disabled"] = ("Referral tracking is disabled (fail-closed).", "Theo dõi giới thiệu đang tắt (khóa an toàn)."),
            ["status.pending_window"] = ("Time-gate active: waiting for minimum host uptime window.", "Đang trong thời gian chờ: cần đủ thời lượng vận hành tối thiểu."),
            ["status.eligible"] = ("Time-gate cleared: referral milestone verified.", "Đã đạt mốc thời gian: lượt giới thiệu hợp lệ."),
            ["status.expired"] = ("Verification window expired before milestone completion.", "Đã quá hạn xác minh trước khi hoàn thành mốc."),
            ["label.remaining_hours"] = ("Remaining time-gate window", "Thời gian chờ còn lại"),
            ["label.verified_at"] = ("Verified at (UTC)", "Xác minh lúc (UTC)"),
        };

    /// <summary>All Wave 5 Map Studio, 5 Custom Modules, and Referral Time-Gate entries.</summary>
    public static IReadOnlyList<LocalizedGuideEntry> AllEntries { get; } =
        MapStudioEntries
            .Concat(CustomModuleEntries)
            .Concat(ReferralTimeGateEntries)
            .ToArray();

    /// <summary>Finds entries matching a search query (case-insensitive across EN/VI titles, summaries, and keywords).</summary>
    public static IReadOnlyList<LocalizedGuideEntry> Search(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return AllEntries;
        }

        var term = query.Trim();
        return AllEntries
            .Where(e =>
                e.TitleEn.Contains(term, StringComparison.OrdinalIgnoreCase)
                || e.TitleVi.Contains(term, StringComparison.OrdinalIgnoreCase)
                || e.SummaryEn.Contains(term, StringComparison.OrdinalIgnoreCase)
                || e.SummaryVi.Contains(term, StringComparison.OrdinalIgnoreCase)
                || e.Route.Contains(term, StringComparison.OrdinalIgnoreCase)
                || e.SearchKeywords.Any(k => k.Contains(term, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
    }

    /// <summary>Gets a localized Referral Time-Gate UI label for the current UI culture.</summary>
    public static string GetReferralLabel(string key, CultureInfo? culture = null)
    {
        if (!ReferralTimeGateLabels.TryGetValue(key, out var pair))
        {
            return key;
        }

        var c = culture ?? CultureInfo.CurrentUICulture;
        return c.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
            ? pair.Vi
            : pair.En;
    }
}

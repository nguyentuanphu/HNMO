// <copyright file="HostFaqCatalog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;
using System.Text;

/// <summary>One bilingual host FAQ entry with target AdminPanel route.</summary>
public sealed record HostFaqEntry(
    string Id,
    string QuestionEn,
    string QuestionVi,
    string AnswerEn,
    string AnswerVi,
    string TargetRoute,
    string[] Keywords)
{
    /// <summary>Gets the localized question.</summary>
    public string LocalizedQuestion => HostFaqCatalog.IsVietnamese ? this.QuestionVi : this.QuestionEn;

    /// <summary>Gets the localized answer.</summary>
    public string LocalizedAnswer => HostFaqCatalog.IsVietnamese ? this.AnswerVi : this.AnswerEn;
}

/// <summary>
/// 26+ EN/VI host Q&amp;As with Vietnamese diacritic-insensitive and synonym-aware search,
/// including the 3-Way Online Guide (Cloudflare Tunnel vs Tailscale Share vs VPS port-forwarding).
/// </summary>
public static class HostFaqCatalog
{
    private static readonly (string Token, string[] Synonyms)[] SynonymGroups =
    [
        ("cloudflare", ["tunnel", "trycloudflare", "web", "8080", "mo cong", "online"]),
        ("tailscale", ["share", "vpn", "mesh", "desktop", "44406", "45901"]),
        ("vps", ["port forward", "port-forward", "nat", "router", "public ip", "44406"]),
        ("shop", ["npc", "merchant", "cua hang", "ban do", "+0"]),
        ("brand", ["ten server", "doi ten", "logo", "tieu de"]),
        ("clock", ["dong ho", "skew", "google", "expired", "iat"]),
        ("camera", ["khoa goc nhin", "goc nhin", "yaw", "home"]),
        ("season", ["cum", "da cum", "multi-season", "s6", "s9", "arena", "classic"]),
        ("rate", ["ti le", "exp", "drop", "zen"]),
    ];

    /// <summary>Gets all host FAQ entries.</summary>
    public static IReadOnlyList<HostFaqEntry> All { get; } =
    [
        new(
            "online-3way-guide",
            "3-Way Online Guide: Cloudflare Tunnel vs Tailscale vs VPS Port-Forwarding",
            "Hướng dẫn mở Online 3 cách: Cloudflare Tunnel, Tailscale Share và mở port VPS",
            "Cloudflare Tunnel (quick or named) exposes Web (:8080) over HTTPS with zero router setup, while Desktop TCP (:44406/:45901..) requires VPS/router port-forwarding or Tailscale Share.",
            "Cloudflare Tunnel (nhanh hoặc cố định) mở Web (:8080) qua HTTPS không cần mở port, còn Desktop TCP (:44406/:45901..) cần VPS/mở port router hoặc Tailscale Share.",
            "host-settings",
            ["cloudflare", "tunnel", "tailscale", "vps", "port", "8080", "44406", "45901", "online"]),
        new(
            "npc-shop-plus0",
            "Why do NPC shops sell +0 plain items?",
            "Tại sao cửa hàng NPC bán đồ +0 trắng?",
            "Merchant shops default to plain +0 items; edit item level, luck, skill, and options per slot in Merchant Shops.",
            "Shop NPC mặc định bán đồ +0 trắng; chỉnh cấp độ, luck, skill và dòng từng ô tại Cửa hàng NPC.",
            "merchants",
            ["npc", "shop", "+0", "merchant", "cua hang", "do trang"]),
        new(
            "brand-rename",
            "How do I rename my server and upload a custom logo?",
            "Đổi tên máy chủ và tải logo riêng ở đâu?",
            "Open Brand (/brand) to change the server name, tagline, and logo across the website, launcher, and AdminPanel.",
            "Mở Thương hiệu (/brand) để đổi tên server, khẩu hiệu và logo đồng bộ trên web, launcher và AdminPanel.",
            "brand",
            ["brand", "rename", "logo", "doi ten", "ten server"]),
        new(
            "google-clock-skew",
            "Google Sign-In fails with expired / hub_claim_iat_future",
            "Đăng nhập Google báo lỗi expired / lệch giờ",
            "ClockSkewTolerance allows up to 5 minutes (300s). Sync your PC clock and timezone if skewed more than 5 minutes.",
            "Hệ thống cho phép lệch tối đa 5 phút (300 giây). Hãy đồng bộ lại đồng hồ và múi giờ Windows nếu lệch quá 5 phút.",
            "login",
            ["google", "clock", "skew", "300s", "expired", "dong ho", "mui gio"]),
        new(
            "camera-lock-reset",
            "How to lock camera rotation or reset view in the web game?",
            "Cách khóa xoay camera hoặc đặt lại góc nhìn trong web game?",
            "Open Settings (O), toggle Lock camera to stop right-drag/touch rotation, or click Reset camera / press Home.",
            "Mở Cài đặt (O), bật Khóa xoay camera để chuột phải không xoay góc nhìn, hoặc bấm Đặt lại góc nhìn / phím Home.",
            "website",
            ["camera", "lock", "reset", "home", "khoa camera", "goc nhin"]),
        new(
            "multi-season-switch",
            "How to enable multi-season single-account switching?",
            "Cách bật chọn nhiều Season trên một tài khoản?",
            "Enable Multi-Season Selector in /multi-season-settings and turn on the target realms in /seasons.",
            "Bật Bộ chọn nhiều Season tại /multi-season-settings và mở các cụm mong muốn tại /seasons.",
            "multi-season-settings",
            ["multi-season", "season", "s6", "s9", "arena", "classic", "da cum"]),
        new(
            "rate-tuning",
            "Where to adjust EXP, Master EXP, Soul/Life, and Zen rates?",
            "Chỉnh tỉ lệ EXP, Master EXP, Ngọc Tâm Linh/Sinh Mệnh và Zen ở đâu?",
            "Use Rate Tuning (/rate-tuning) for live Soul/Life rates, Zen multiplier, and class damage balance.",
            "Dùng Điều chỉnh tỉ lệ (/rate-tuning) để sửa tỉ lệ Soul/Life, hệ số Zen và cân bằng sát thương từng class.",
            "rate-tuning",
            ["rate", "exp", "soul", "life", "zen", "ti le"]),
        new(
            "server-ports",
            "How to check GameServer ports, max players, and channels?",
            "Xem cổng GameServer, số người tối đa và kênh ở đâu?",
            "Open Servers (/servers) to inspect ConnectServer and GameServer ports, player caps, and restart status.",
            "Mở Máy chủ (/servers) để xem cổng ConnectServer/GameServer, giới hạn người chơi và trạng thái khởi động.",
            "servers",
            ["server", "port", "channel", "max players", "may chu", "cong"]),
        new(
            "holiday-gifts",
            "How to configure Holiday Gifts drop rates, maps, and dates?",
            "Cấu hình tỉ lệ rớt, bản đồ và ngày Quà lễ hội?",
            "Open /holiday-gifts to toggle boxes, set drop percentages, map filters, and active date ranges.",
            "Mở /holiday-gifts để bật/tắt hộp quà, chỉnh tỉ lệ rớt, bản đồ và khoảng ngày áp dụng.",
            "holiday-gifts",
            ["holiday", "gifts", "firework", "qua le hoi", "phao hoa"]),
        new(
            "gift-codes",
            "How to create single or batch Gift Codes?",
            "Cách tạo mã Gift Code đơn lẻ hoặc hàng loạt?",
            "Open /gift-codes, select a season, and create single codes or prefixed batches with reward & reset limits.",
            "Mở /gift-codes, chọn season và tạo mã đơn lẻ hoặc tạo lô theo tiền tố kèm giới hạn phần thưởng/reset.",
            "gift-codes",
            ["gift", "code", "batch", "ma qua"]),
        new(
            "s6-events",
            "Where to edit Cherry Blossom, Lucky Coin, and Mining rewards?",
            "Chỉnh thưởng Hoa Anh Đào, Đồng May Mắn và Đào Khoáng ở đâu?",
            "Open /s6-events to customize Cherry Blossom (450), Lucky Coin (478, S6/S9 only), and Mining spots.",
            "Mở /s6-events để chỉnh Hoa Anh Đào (450), Lucky Coin (478, không có ở Classic) và điểm Đào Khoáng.",
            "s6-events",
            ["s6", "cherry", "lucky coin", "mining", "hoa anh dao", "dao khoang"]),
        new(
            "live-view",
            "Why is Live View / Event Live disabled on offline hosts?",
            "Tại sao Xem trực tiếp (Live View) bị khóa khi chưa liên kết Google?",
            "Live View requires a Google-linked host (including free hosts). Link Google in /host-profile first.",
            "Live View yêu cầu máy chủ đã liên kết Google (kể cả gói miễn phí). Hãy liên kết tại /host-profile.",
            "live-view",
            ["live", "spectate", "google", "link", "xem truc tiep"]),
        new(
            "armory-catalog",
            "How does the public /armory catalog stay synced?",
            "Trang /armory đồng bộ dữ liệu như thế nào?",
            "The /armory JSON snapshot syncs live from GameConfiguration per realm and invalidates on AdminPanel saves.",
            "Dữ liệu /armory đồng bộ trực tiếp từ GameConfiguration theo từng cụm và tự làm mới khi lưu AdminPanel.",
            "website",
            ["armory", "item guide", "catalog", "etag", "vat pham"]),
        new(
            "backups-restore",
            "How to create or restore a database backup?",
            "Cách sao lưu và khôi phục cơ sở dữ liệu?",
            "Open /backups to export a PostgreSQL snapshot or restore safely with confirmation.",
            "Mở /backups để xuất bản sao lưu PostgreSQL hoặc khôi phục an toàn.",
            "backups",
            ["backup", "restore", "postgres", "sao luu", "khoi phuc"]),
        new(
            "classic-purity",
            "What is excluded on Classic 0.97d?",
            "Những tính năng nào bị tắt trên Classic 0.97d?",
            "Classic 0.97d keeps Max Level 350, Master Level 0, BC 1-6, DS 1-4, maps 0-16, and disables endgame/Lucky Coin/Mu Rummy.",
            "Classic 0.97d giữ cấp tối đa 350, Master 0, BC 1-6, DS 1-4, bản đồ 0-16 và tắt Lucky Coin/Mu Rummy/Endgame.",
            "seasons",
            ["classic", "0.97d", "purity", "350", "bc", "ds"]),
        new(
            "dark-elf-412",
            "What is the default Dark Elf (412) respawn in Season 9?",
            "Thời gian hồi sinh Dark Elf (412) ở Season 9 là bao lâu?",
            "Dark Elf (412) defaults to 10800s (3 hours) in Season 9 and can be tuned safely via live config.",
            "Dark Elf (412) mặc định hồi sinh sau 10800 giây (3 giờ) ở Season 9.",
            "seasons",
            ["dark elf", "412", "respawn", "10800", "3h", "s9"]),
        new(
            "cash-shop",
            "How to enable or edit Cash Shop packages?",
            "Cách bật hoặc chỉnh gói Cash Shop?",
            "Open /cash-shop to manage packages, prices, and active items (automatically hidden when Cash Shop is off).",
            "Mở /cash-shop để quản lý gói vật phẩm và giá bán (tự ẩn khi Cash Shop tắt).",
            "cash-shop",
            ["cash shop", "wcoin", "package", "cua hang xu"]),
        new(
            "resets-relife",
            "Where to configure Reset and Relife requirements?",
            "Chỉnh điều kiện Reset và Relife ở đâu?",
            "Open /resets to set level, Zen, point rewards, and daily caps per realm.",
            "Mở /resets để đặt cấp độ, Zen, điểm thưởng và giới hạn mỗi ngày cho từng cụm.",
            "resets",
            ["reset", "relife", "points", "tai sinh"]),
        new(
            "mu-helper",
            "How to configure MU Helper / AutoPlay limits?",
            "Cấu hình giới hạn MU Helper / Tự đánh ở đâu?",
            "Open /mu-helper to set min/max levels, pay intervals, and VIP overrides.",
            "Mở /mu-helper để chỉnh cấp tối thiểu/tối đa, chu kỳ trừ Zen và ưu đãi VIP.",
            "mu-helper",
            ["mu helper", "autoplay", "auto", "tu danh"]),
        new(
            "world-bosses",
            "How to schedule World Bosses and Invasions?",
            "Đặt lịch World Boss và Quái xâm lăng ở đâu?",
            "Open /world-bosses and /timetable to customize spawn times, maps, and participation rewards.",
            "Mở /world-bosses và /timetable để chỉnh giờ xuất hiện, bản đồ và phần thưởng tham gia.",
            "world-bosses",
            ["boss", "invasion", "timetable", "lich", "xam lang"]),
        new(
            "item-drops",
            "How to edit box contents and monster drop pools?",
            "Sửa vật phẩm trong hộp và tỉ lệ rớt của quái ở đâu?",
            "Open /edit-item-drops to manage DropItemGroups, chances, and level ranges.",
            "Mở /edit-item-drops để chỉnh nhóm rớt đồ, tỉ lệ và khoảng cấp độ.",
            "edit-item-drops",
            ["drop", "box", "loot", "rot do", "hop qua"]),
        new(
            "maintenance-tools",
            "How to clean up inactive or test accounts safely?",
            "Cách dọn dẹp tài khoản thử nghiệm hoặc không hoạt động?",
            "Open /maintenance-tools to preview and clean up eligible accounts without touching active players.",
            "Mở /maintenance-tools để xem trước và dọn dẹp tài khoản đủ điều kiện an toàn.",
            "maintenance-tools",
            ["maintenance", "cleanup", "bao tri", "don dep"]),
        new(
            "discord-bot",
            "How to connect the Discord status and alert bot?",
            "Kết nối bot Discord báo trạng thái server như thế nào?",
            "Open /discord-setup to enter your bot token, channel IDs, and per-season status formatting.",
            "Mở /discord-setup để nhập token bot, ID kênh và định dạng thông báo từng season.",
            "discord-setup",
            ["discord", "bot", "webhook", "thong bao"]),
        new(
            "admin-users",
            "How to add Operators or Administrators?",
            "Thêm tài khoản Operator hoặc Administrator ở đâu?",
            "Open /admin-users to invite admins, assign Operator vs Administrator roles, and audit activity.",
            "Mở /admin-users để tạo quản trị viên, phân quyền Operator/Administrator và xem nhật ký.",
            "admin-users",
            ["admin", "operator", "role", "phan quyen"]),
        new(
            "domain-https",
            "How to bind a custom domain and HTTPS certificate?",
            "Gắn tên miền riêng và chứng chỉ HTTPS ở đâu?",
            "Open /domain-https to configure your domain, TLS certificate, or reverse proxy headers.",
            "Mở /domain-https để cấu hình tên miền, chứng chỉ TLS hoặc proxy ngược.",
            "domain-https",
            ["domain", "https", "ssl", "tls", "ten mien"]),
        new(
            "item-icons-webp",
            "How are item icons packed and served?",
            "Biểu tượng vật phẩm được đóng gói và phát như thế nào?",
            "ItemEditor icons pack into items.zip with WebP preferred and PNG fallback.",
            "Icon ItemEditor được nén vào items.zip, ưu tiên WebP và tự dự phòng PNG.",
            "merchants",
            ["icons", "webp", "png", "items.zip"]),
    ];

    internal static bool IsVietnamese => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    /// <summary>Normalizes text by removing Vietnamese diacritics (including đ/Đ) and collapsing whitespace.</summary>
    /// <param name="input">Raw input text.</param>
    /// <returns>Normalized lowercase ASCII-friendly text.</returns>
    public static string NormalizeText(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var replaced = input
            .Replace('đ', 'd')
            .Replace('Đ', 'D')
            .Normalize(NormalizationForm.FormD);

        var sb = new StringBuilder(replaced.Length);
        var lastSpace = true;
        foreach (var ch in replaced)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                if (!lastSpace)
                {
                    sb.Append(' ');
                    lastSpace = true;
                }
            }
            else
            {
                sb.Append(char.ToLowerInvariant(ch));
                lastSpace = false;
            }
        }

        return sb.ToString().Trim();
    }

    /// <summary>Expands a query into normalized search terms including EN/VI synonyms.</summary>
    /// <param name="query">User query.</param>
    /// <returns>Expanded normalized query terms.</returns>
    public static IReadOnlyList<string> ExpandTerms(string? query)
    {
        var normalized = NormalizeText(query);
        if (string.IsNullOrEmpty(normalized))
        {
            return [];
        }

        var terms = new HashSet<string>(StringComparer.Ordinal) { normalized };
        foreach (var (token, synonyms) in SynonymGroups)
        {
            if (normalized.Contains(token, StringComparison.Ordinal) || synonyms.Any(s => normalized.Contains(s, StringComparison.Ordinal)))
            {
                terms.Add(token);
                foreach (var syn in synonyms)
                {
                    terms.Add(syn);
                }
            }
        }

        return terms.ToArray();
    }

    /// <summary>Searches the FAQ catalog using diacritic-insensitive and synonym-aware matching.</summary>
    /// <param name="query">User search query.</param>
    /// <param name="limit">Maximum results to return.</param>
    /// <returns>Matching FAQ entries ordered by relevance.</returns>
    public static IReadOnlyList<HostFaqEntry> Search(string? query, int limit = 5)
    {
        var normalized = NormalizeText(query);
        if (normalized.Length < 2)
        {
            return [];
        }

        var expanded = ExpandTerms(normalized);
        var scored = new List<(HostFaqEntry Entry, int Score)>();

        foreach (var entry in All)
        {
            var haystack = NormalizeText($"{entry.QuestionEn} {entry.QuestionVi} {entry.AnswerEn} {entry.AnswerVi} {string.Join(' ', entry.Keywords)}");
            var score = 0;
            if (haystack.Contains(normalized, StringComparison.Ordinal))
            {
                score += 10;
            }

            foreach (var term in expanded)
            {
                if (haystack.Contains(term, StringComparison.Ordinal))
                {
                    score += 2;
                }
            }

            if (score > 0)
            {
                scored.Add((entry, score));
            }
        }

        return scored
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Entry.Id, StringComparer.Ordinal)
            .Take(limit)
            .Select(x => x.Entry)
            .ToArray();
    }
}

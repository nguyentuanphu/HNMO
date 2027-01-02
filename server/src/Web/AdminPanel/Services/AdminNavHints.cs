// <copyright file="AdminNavHints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Globalization;

/// <summary>
/// The short line the sidebar shows under each page's name: a few words that fit the menu's width without being cut.
/// The page's full description stays in the tooltip, the quick search and the page itself.
/// </summary>
public static class AdminNavHints
{
    /// <summary>The longest hint, in characters, that fits the sidebar on one line.</summary>
    public const int MaximumLength = 30;

    private static readonly IReadOnlyDictionary<string, (string En, string Vi)> Hints = new Dictionary<string, (string En, string Vi)>(StringComparer.OrdinalIgnoreCase)
    {
        [""] = ("Players online, health", "Người online, tình trạng"),
        ["custom-branding"] = ("Name, logo, icon & background", "Tên, logo, biểu tượng & nền"),
        ["cross-host-arena"] = ("Cross-host PvP arena opt-in", "Tham gia Đấu trường Liên Sv"),
        ["engagement-settings"] = ("Daily quests, weekly rankings", "Nhiệm vụ ngày, BXH tuần"),
        ["map-studio"] = ("Hub Map Studio & pack sync", "Mở Map Studio & đồng bộ gói"),
        ["hub-brain"] = ("Quick Diagnose & Hub opt-ins", "Chẩn đoán & tùy chọn Hub"),
        ["classic-quirks"] = ("Classic 0.97d nostalgia quirks", "Hoài niệm Classic 0.97d"),
        ["season-quirks"] = ("S6.3/S9 combat & item rules", "Quirk & quy tắc S6.3 / S9"),
        ["fun-lucky-mode"] = ("Lucky x2 & FunClone purge", "Nhân đôi x2 & xóa Fun-Clone"),
        ["public-item-trail"] = ("Soi Server item trail", "Nhật ký đồ Soi Server"),
        ["servers"] = ("Start, stop, EXP/drop rates", "Bật/tắt, tỉ lệ EXP/rớt đồ"),
        ["worlds"] = ("Worlds, seasons, opening", "Thế giới, season, ngày mở"),
        ["logged-in"] = ("Who is online, kick", "Ai đang online, ngắt"),
        ["leaderboards"] = ("Levels, resets, guilds", "Cấp, reset, bang hội"),
        ["economy-dashboard"] = ("Zen and coin trends", "Xu hướng Zen và coin"),
        ["accounts"] = ("Find, edit, passwords", "Tìm, sửa, mật khẩu"),
        ["guilds"] = ("Guilds and alliances", "Bang hội và liên minh"),
        ["chat-log"] = ("What players said", "Người chơi đã chat gì"),
        ["banned-words"] = ("Words blocked in chat", "Từ bị chặn khi chat"),
        ["account-safety"] = ("Vault PIN, item lock", "Mã kho, khóa đồ"),
        ["duplicate-items"] = ("Frozen duplicate items", "Đồ nhân bản bị đóng băng"),
        ["item-trace"] = ("Track valuable item origins", "Truy vết nguồn gốc vật phẩm"),
        ["bug-reports"] = ("Players' bug reports", "Báo lỗi của người chơi"),
        ["audit"] = ("What admins changed", "Quản trị đã đổi gì"),
        ["activity-log"] = ("Trades, coins, drops", "Giao dịch, coin, rớt đồ"),
        ["bans"] = ("Ban accounts, mute chat", "Khóa tài khoản, cấm chat"),
        ["character-tools"] = ("Move, rename, fix stats", "Dịch chuyển, đổi tên, chỉ số"),
        ["gm"] = ("Game Master rights", "Quyền Game Master"),
        ["merchants"] = ("What NPC shops sell", "NPC bán gì"),
        ["cash-shop-catalog"] = ("X shop items and prices", "Gói Cash Shop và giá"),
        ["market"] = ("Shift+T market rules, listings", "Luật chợ Shift+T, tin đăng"),
        ["escrow-contracts"] = ("Shift+C safe trades", "Giao dịch an toàn Shift+C"),
        ["auction"] = ("Timed item bids", "Đấu giá vật phẩm"),
        ["jewel-bank"] = ("Shift+B jewel storage, fees", "Kho ngọc Shift+B, phí"),
        ["live-view"] = ("Watch a character online", "Xem nhân vật trên website"),
        ["off-trade"] = ("Shops while offline", "Bán hàng khi offline"),
        ["vip"] = ("VIP tiers and boosts", "Gói VIP và ưu đãi"),
        ["castle-siege"] = ("Siege dates and prizes", "Lịch công thành, phần thưởng"),
        ["s6-events"] = ("LMS, Loren Deep, exchanges", "LMS, Loren Deep, đổi thưởng"),
        ["s9-events"] = ("Acheron, Arca, CCS, TS, Uruk", "Acheron, Arca, CCS, TS, Uruk"),
        ["s9-systems"] = ("Muun, Pentagram, Master 330", "Muun, Ngũ Hành, Master 330"),
        ["timetable"] = ("Event times (host time zone)", "Giờ sự kiện (múi giờ server)"),
        ["event-alerts"] = ("Push and Discord alerts", "Thông báo đẩy và Discord"),
        ["world-bosses-rankings"] = ("Boss spawns, weekly prizes", "Boss, phần thưởng tuần"),
        ["top-races"] = ("Daily/weekly contests", "Đua top ngày/tuần"),
        ["arena"] = ("Arena classes and battles", "Lớp & trận Đấu trường"),
        ["server-logs"] = ("Live log and log files", "Log trực tiếp và tệp log"),
        ["updates"] = ("Update HNMO and game data", "Cập nhật HNMO và dữ liệu game"),
        ["autoplay"] = ("Auto Play, Z / Alt+Z, /offlevel", "Tự động chơi, Z / Alt+Z, /offlevel"),
        ["bots"] = ("AI bots, scale & monitor", "Bot AI, số lượng & theo dõi"),
        ["missions-rewards"] = ("Daily missions, coins", "Nhiệm vụ ngày, coin"),
        ["gift-codes"] = ("Make gift codes", "Tạo mã quà tặng"),
        ["topup-milestones"] = ("Top-up reward tiers", "Mốc thưởng nạp"),
        ["payments"] = ("Top-ups per day, waiting", "Nạp theo ngày, đang chờ"),
        ["coins-currencies"] = ("Goblin points, shop prices", "Goblin Point, giá cửa hàng"),
        ["stripe"] = ("Stripe test cards", "Thẻ thử nghiệm Stripe"),
        ["stat-reset"] = ("Give back stat points", "Trả lại điểm chỉ số"),
        ["monster-strength"] = ("Monster health and damage", "Máu và sát thương của quái"),
        ["server-announcements"] = ("Timed messages to players", "Thông báo định kỳ"),
        ["connection-limits"] = ("Per-IP limit, login timeout", "Giới hạn mỗi IP, chờ đăng nhập"),
        ["bank-topups"] = ("VietQR transfers to confirm", "Xác nhận chuyển khoản VietQR"),
        ["resets-relife"] = ("Reset and relife rules", "Luật reset và relife"),
        ["onboarding-starter-kit"] = ("New-player guide, kit", "Hướng dẫn tân thủ, quà"),
        ["community"] = ("Community events, Discord", "Sự kiện cộng đồng, Discord"),
        ["guilds-levels-ladder"] = ("Guild levels, prizes", "Cấp bang, phần thưởng"),
        ["content-activation"] = ("Maps, skills, quests on/off", "Bật/tắt bản đồ, kỹ năng"),
        ["lucky-number"] = ("Daily lucky draw", "Quay số may mắn mỗi ngày"),
        ["marriage"] = ("Weddings, couple buffs", "Kết hôn, buff vợ chồng"),
        ["catchup"] = ("Daily caps, catch-up EXP", "Giới hạn ngày, EXP đuổi kịp"),
        ["season-plan"] = ("Unlock features over time", "Mở tính năng theo thời gian"),
        ["leftovers"] = ("Trade surplus items", "Đổi đồ dư"),
        ["mounts"] = ("Mount shards, upgrades", "Mảnh thú cưỡi, nâng cấp"),
        ["party-options"] = ("Party rejoin, hunt spots", "Vào lại nhóm, bãi săn"),
        ["gift-box"] = ("Send gifts to players", "Gửi quà cho người chơi"),
        ["holiday-gifts"] = ("Holiday drops, fireworks", "Quà lễ hội, pháo hoa, tặng"),
        ["gremory-case"] = ("A player's Gremory Case", "Kho Gremory của người chơi"),
        ["news"] = ("News for players", "Tin tức cho người chơi"),
        ["difficulty"] = ("Easy, medium or hard", "Dễ, vừa hoặc khó"),
        ["rate-tuning"] = ("Jewel rates, class damage", "Tỉ lệ ngọc, sát thương phái"),
        ["gameplay-rules"] = ("Map rules, happy hours, AI", "Luật map, giờ vàng, AI quái"),
        ["config-helper"] = ("Safe skill & drop presets", "Gói kỹ năng & tỉ lệ rơi"),
        ["anti-cheat"] = ("Speed and packet checks", "Kiểm tra tốc độ, gói tin"),
        ["login-limits"] = ("Windows per IP and PC", "Cửa sổ mỗi IP và máy"),
        ["test-tools"] = ("Bulk test accounts and bots", "Tài khoản thử và bot"),
        ["qol-settings"] = ("/requests, /srvinfo, /qolmine", "/requests, /srvinfo, /qolmine"),
        ["inspect-events-status"] = ("Equipment inspect & events", "Xem trang bị & lịch sự kiện"),
        ["buffer-npc"] = ("Free starter buffs", "Buff miễn phí tân thủ"),
        ["teleport-npc"] = ("Warp gates and costs", "Cổng dịch chuyển, phí"),
        ["rankings-settings"] = ("Rankings, quick stats", "Bảng xếp hạng, cộng điểm"),
        ["custom-ranks"] = ("Titles and bonuses", "Danh hiệu và chỉ số"),
        ["custom-modules-status"] = ("Hub Studio & 5 modules", "Hub Studio & 5 module"),
        ["map-editor"] = ("Monster and NPC spots", "Vị trí quái và NPC"),
        ["terrain-editor"] = ("Safe zones, walls", "Vùng an toàn, vật cản"),
        ["world-editor"] = ("3D map objects", "Vật thể bản đồ 3D"),
        ["item-definitions"] = ("Create and edit items", "Tạo và sửa vật phẩm"),
        ["edit-item-drops"] = ("What monsters drop", "Quái rớt đồ gì"),
        ["fixed-options"] = ("Options on drops", "Dòng chỉ số khi rớt"),
        ["vault-chaos-rewards"] = ("Chaos mix rates, chests", "Tỉ lệ quay đồ, rương"),
        ["talismans"] = ("Talismans, stat scrolls", "Bùa, cuộn chỉ số"),
        ["admin-guide"] = ("How-to for hosts", "Hướng dẫn chủ server"),
        ["setup"] = ("Install the database", "Cài đặt cơ sở dữ liệu"),
        ["config-captions"] = ("Names in EN and VI", "Tên tiếng Anh và Việt"),
        ["plugins"] = ("Turn features on/off", "Bật/tắt tính năng"),
        ["chat-commands"] = ("All slash commands", "Tất cả lệnh chat"),
        ["users"] = ("Who can use this panel", "Ai được vào trang quản trị"),
        ["team"] = ("Members, roles and API keys", "Thành viên, vai trò, khóa API"),
        ["api-keys"] = ("Keys for website, tools", "Khóa cho website, công cụ"),
        ["management-devices"] = ("Pair and revoke devices", "Ghép nối, thu hồi thiết bị"),
        ["discord"] = ("Connect Discord", "Kết nối Discord"),
        ["server-control"] = ("Services, backups, stop", "Dịch vụ, sao lưu, tắt HNMO"),
        ["seasons"] = ("Turn Season 9 & Arena on/off", "Bật/tắt Season 9 & Arena"),
        ["domain-https"] = ("Domain, HTTPS, tunnel, ports", "Tên miền, HTTPS, đường hầm"),
        ["host-settings"] = ("Ports, addresses, database", "Cổng, địa chỉ, cơ sở dữ liệu"),
        ["brand"] = ("Shared name, logo & colors", "Tên chung, logo & màu sắc"),
        ["host-profile"] = ("Email, address & phone QR", "Email, địa chỉ, QR điện thoại"),
        ["website-appearance"] = ("Website theme, six previews", "Giao diện website, sáu mẫu"),
        ["server-plan"] = ("Your plan and its limits", "Gói đang dùng và giới hạn"),
        ["crash-watch"] = ("Crashes and restarts", "Sự cố và khởi động lại"),
        ["smart-diagnostics"] = ("Health score & quick check", "Điểm sức khỏe, chẩn đoán"),
        ["import-server"] = ("Bring in another server", "Nhập dữ liệu server khác"),
        ["maintenance-tools"] = ("Clean-up and fixes", "Dọn dẹp và sửa lỗi"),
        ["state-retention"] = ("Player state archival", "Lưu trữ & dọn dữ liệu"),
        ["db-log-retention"] = ("How long logs are kept", "Giữ log bao lâu"),
        ["logging-configuration"] = ("How much is logged", "Mức ghi log"),
        ["network-analyzer"] = ("Watch game packets", "Xem gói tin game"),
        ["account/security"] = ("Your two-step login", "Đăng nhập 2 bước của bạn"),
        ["create-game-server"] = ("Add a game server", "Thêm server game"),
        ["create-connect-server"] = ("Add a connect server", "Thêm server kết nối"),
        ["email-settings"] = ("Sign-up email (SMTP)", "Email đăng ký (SMTP)"),
        ["finish-setup"] = ("Step-by-step host setup", "Thiết lập từng bước"),
        ["download"] = ("Desktop client download", "Tải Desktop Client"),
        ["party-voice-settings"] = ("WebRTC party voice P2P", "Thoại party WebRTC P2P"),
        ["online-guide"] = ("LAN, Tunnel & VPS guide", "Hướng dẫn LAN, Tunnel, VPS"),
        ["upgrade-readiness"] = ("1.0.9 -> 1.1.0 upgrade check", "Kiểm tra nâng cấp 1.1.0"),
        ["help-hub"] = ("All guides & FAQ hub", "Trung tâm hướng dẫn & FAQ"),
        ["remote-support"] = ("Time-bounded Hub consent", "Chấp thuận hỗ trợ từ xa"),
        ["video-guides"] = ("30 short how-to video clips", "30 video hướng dẫn nhanh"),
    };

    /// <summary>Gets all hints, for tests.</summary>
    public static IReadOnlyDictionary<string, (string En, string Vi)> All => Hints;

    /// <summary>Gets the short sidebar line of <paramref name="entry"/> in the current language, or an empty string.</summary>
    /// <param name="entry">The page.</param>
    /// <returns>The hint.</returns>
    public static string For(AdminNavEntry entry)
    {
        if (!Hints.TryGetValue(entry.Route, out var hint))
        {
            return string.Empty;
        }

        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? hint.Vi : hint.En;
    }
}

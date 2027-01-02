// <copyright file="AdminNavCatalog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using HNMO.Interfaces;

/// <summary>
/// Single source of truth for EVERY AdminPanel page route organized by menu group (in menu order, see #506 Phase 2),
/// ensuring zero duplicates, EN/VI titles, one-line descriptions, icons, and related pages.
/// </summary>
public static class AdminNavCatalog
{
    private static readonly IReadOnlyList<AdminNavGroup> CatalogGroups =
    [
        new(
            "start-here",
            "oi-dashboard",
            "Start here",
            "Bắt đầu",
            [
                new("finish-setup", "start-here", "oi-check", "Finish setup", "Hoàn tất thiết lập", "Guided 5-step setup wizard: seasons and Hub link; brand; public address and optional email; optional player Google sign-in; safety and finish.", "Trình hướng dẫn thiết lập 5 bước: các season và liên kết Hub; thương hiệu; địa chỉ công khai và email tùy chọn; Google cho người chơi; an toàn và hoàn tất.", "host-profile", "host-settings", "seasons"),
                new("", "start-here", "oi-dashboard", "Dashboard", "Bảng điều khiển", "Live players, setup checklist and server health; for administrators also the host: is everything running, addresses, server plan, version, backup and problems.", "Thống kê trực tiếp, danh sách kiểm tra thiết lập và trạng thái server.", "server-control", "servers", "worlds"),
                new("seasons", "start-here", "oi-globe", "Seasons & Worlds", "Các Season & Thế giới", "Choose playable seasons (Season 6.3, Season 9, Arena, Classic 0.97d) and inspect ports.", "Chọn các season hoạt động (Season 6.3, Season 9, Arena, Classic 0.97d) và xem cổng.", "host-settings", "season-plan", "setup"),
                new("download", "start-here", "oi-data-transfer-download", "Get Desktop Client", "Tải Desktop Client", "Download the Desktop Client and install it in a separate folder from the server.", "Tải Desktop Client và cài vào thư mục riêng biệt với thư mục server.", "domain-https", "finish-setup", "server-control"),
                new("online-guide", "start-here", "oi-globe", "Go Online Guide (LAN / Tunnel / VPS)", "Hướng dẫn mở Online (LAN / Tunnel / VPS)", "Step-by-step guide for LAN/Tailscale, Cloudflare Tunnel, and VPS ports.", "Hướng dẫn từng bước mở Online qua LAN/Tailscale, Cloudflare Tunnel và cổng VPS.", "", "servers", "domain-https"),
                new("logged-in", "start-here", "oi-pulse", "Online Accounts", "Tài khoản online", "See who is logged in right now and kick sessions.", "Xem tài khoản đang trực tuyến và ngắt kết nối.", "accounts", "bots", "chat-log"),
                new("economy-dashboard", "start-here", "oi-graph", "Economy & Alerts", "Kinh tế & Cảnh báo", "Daily Zen, coins, jewels trend charts and anomaly alerts.", "Biểu đồ xu hướng Zen, coin, ngọc và cảnh báo bất thường.", "market", "jewel-bank", "activity-log"),
            ]),
        new(
            "identity-website",
            "oi-brush",
            "Identity & Website",
            "Nhận diện & Web",
            [
                new("brand", "identity-website", "oi-badge", "Brand & Identity", "Thương hiệu & Nhận diện", "One unified server name, short description, uploaded logo, colors, community links, and multi-surface preview.", "Một tên server thống nhất, mô tả ngắn, tải logo, màu sắc, liên kết cộng đồng và xem trước trên mọi giao diện.", "host-profile", "website-appearance", "seasons") { SearchKeywords = "cloud brand studio brand pack logo thuong hieu dam may tier 1" },
                new("custom-branding", "identity-website", "oi-brush", "Custom Server Branding", "Thương hiệu Server Tùy chỉnh", "Customize game name, logo, icon, and background once unlocked via Hub Referral Milestone 1.", "Tùy chỉnh tên game, logo, biểu tượng và hình nền khi mở khóa Mốc Giới thiệu 1.", "brand", "website-appearance", "host-profile"),
                new("host-profile", "identity-website", "oi-person", "Host profile", "Hồ sơ server", "Private account e-mail, public address, phone QR code, and link to unified brand settings.", "E-mail riêng của tài khoản, địa chỉ công khai, mã QR điện thoại và liên kết tới cài đặt thương hiệu.", "brand", "website-appearance", "host-settings") { SearchKeywords = "public directory directory opt-in danh ba cong khai hnmo.au/servers play on web" },
                new("website-appearance", "identity-website", "oi-brush", "Website appearance", "Giao diện website", "Pick the theme of the public website from previews of the six themes.", "Chọn giao diện của website công khai từ bản xem của sáu giao diện.", "host-profile", "news", "plugins"),
                new("email-settings", "identity-website", "oi-envelope-closed", "Website Email (SMTP)", "Email Website (SMTP)", "Configure encrypted SMTP mail credentials for website verification.", "Cấu hình server gửi email SMTP mã hóa cho website.", "host-profile", "account/security", "users"),
                new("party-voice-settings", "identity-website", "oi-microphone", "Party voice chat", "Voice chat party", "Turn peer-to-peer party voice chat on or off (off by default) and set STUN servers.", "Bật/tắt voice chat party trực tiếp (mặc định tắt) và cấu hình server STUN.", "host-settings", "seasons", "server-control"),
            ]),
        new(
            "connection-server",
            "oi-power-standby",
            "Connection & Server",
            "Kết nối & Server",
            [
                new("hub-brain", "connection-server", "oi-pulse", "Hub Brain & Quick Diagnose", "Hub Brain & Chẩn đoán Nhanh", "Run on-demand Quick Diagnose for a 0-100 Health Score with g01-g30 guides and per-host opt-in toggles.", "Chạy Chẩn đoán Nhanh xem Điểm Sức khỏe 0-100 kèm video g01-g30 và tùy chọn tham gia Hub.", "host-profile", "server-control", "map-studio"),
                new("server-control", "connection-server", "oi-power-standby", "Server control", "Điều khiển server", "Stop HNMO; start, stop and restart each server and local service, backups, ports and startup.", "Tắt HNMO; bật, tắt, khởi động lại từng server và dịch vụ, sao lưu, cổng và khởi động cùng máy.", "host-settings", "server-logs", "seasons"),
                new("domain-https", "connection-server", "oi-lock-locked", "Domain & connection", "Tên miền & kết nối", "Web address of your server (domain) and secure connection (HTTPS) via Cloudflare Tunnel & R2, Internet reachability check, or open router ports (UPnP).", "Địa chỉ web của server (tên miền) và kết nối bảo mật (HTTPS) qua Cloudflare Tunnel & R2, kiểm tra từ Internet, hoặc mở cổng tự động (UPnP).", "host-settings", "seasons", "server-control") { SearchKeywords = "tên miền domain cloudflare https cổng port upnp r2 tunnel ssl wss tls ten mien ket noi" },
                new("host-settings", "connection-server", "oi-wrench", "Host & Server Settings", "Cài đặt Host & Server", "Edit centralized ports, public/game addresses, bridge paths, timezone, update quiet time, and PostgreSQL.", "Cấu hình cổng, địa chỉ công khai, đường dẫn, múi giờ, giờ cập nhật và PostgreSQL.", "server-plan", "crash-watch", "setup"),
                new("updates", "connection-server", "oi-data-transfer-download", "Updates", "Cập nhật", "Update HNMO (only the changed files) and apply the built-in updates of this season's game data.", "Cập nhật HNMO (chỉ tải file đã đổi) và áp dụng bản cập nhật có sẵn cho dữ liệu game của season này.", "config-captions", "setup", "servers"),
                new("server-logs", "connection-server", "oi-terminal", "Logs", "Nhật ký", "The launcher's, game server's and database's logs live, every log file to read or download.", "Log trực tiếp của chương trình khởi động, server game và cơ sở dữ liệu, mọi tệp log để đọc hoặc tải.", "logging-configuration", "crash-watch", "db-log-retention"),
                new("crash-watch", "connection-server", "oi-warning", "Crash Watch", "Giám sát sự cố", "Inspect unexpected process exits, restart history, and logs.", "Theo dõi sự cố dừng server bất thường và tự khởi động lại.", "host-settings", "server-logs", "maintenance-tools"),
                new("smart-diagnostics", "connection-server", "oi-pulse", "Smart Diagnostics", "Chẩn đoán Thông minh", "On-demand Quick Diagnose with < 10 KB secret/PII redaction preview, 0–100 Health Score, and g01..g30 guide links.", "Chẩn đoán nhanh theo yêu cầu với xem trước ẩn bí mật/PII (< 10 KB), điểm 0–100 và liên kết video g01..g30.", "crash-watch", "admin-guide", "brand") { SearchKeywords = "smart diagnostics quick diagnose health score chan doan diem suc khoe cloud brand studio" },
                new("db-log-retention", "connection-server", "oi-hard-drive", "DB Log Retention", "Dọn nhật ký DB", "Configure log archival, GFS backup retention (7 daily / 4 weekly / 3 monthly), and disk thresholds.", "Cấu hình dọn nhật ký CSDL, giữ bản sao lưu GFS (7 ngày / 4 tuần / 3 tháng) và ngưỡng dung lượng.", "state-retention", "server-logs", "audit"),
            ]),
        new(
            "payments-vip",
            "oi-dollar",
            "Payments & VIP",
            "Thanh toán & VIP",
            [
                new("server-plan", "payments-vip", "oi-key", "Server plan", "Gói server", "Your plan, its limits, and asking the HNMO developer for a plan.", "Gói đang dùng, giới hạn và xin gói từ nhà phát triển HNMO.", "host-settings", "seasons", "server-control") { SearchKeywords = "licence license giấy phép bản quyền trial dùng thử renew gia hạn upgrade nâng cấp" },
                new("payments", "payments-vip", "oi-spreadsheet", "Payments overview", "Tổng quan thanh toán", "Every top-up of the players: totals per day and method, and the ones waiting for the money.", "Mọi lần nạp của người chơi: tổng theo ngày và phương thức, và các lần đang chờ tiền về.", "bank-topups", "topup-milestones", "coins-currencies"),
                new("bank-topups", "payments-vip", "oi-dollar", "Bank Top-ups", "Nạp qua ngân hàng", "Your bank accounts for VietQR top-ups; confirm players' transfers.", "Tài khoản ngân hàng nhận nạp VietQR; xác nhận chuyển khoản của người chơi.", "topup-milestones", "cash-shop-catalog", "accounts"),
                new("stripe", "payments-vip", "oi-credit-card", "Stripe card payments", "Thanh toán thẻ Stripe", "Stripe Checkout for the website's coin packages (test cards).", "Stripe Checkout cho gói coin trên website (thẻ thử nghiệm).", "bank-topups", "topup-milestones", "server-plan"),
                new("topup-milestones", "payments-vip", "oi-dollar", "Top-up Milestones", "Thưởng mốc nạp", "Configure cumulative VND top-up reward tiers and manual bank claim review.", "Thiết lập các mốc thưởng nạp VND tích lũy và duyệt xác nhận chuyển khoản.", "bank-topups", "cash-shop-catalog", "gift-codes"),
                new("vip", "payments-vip", "oi-star", "VIP Tiers & Coins", "Gói VIP & Xu", "Configure VIP Bronze/Silver/Gold tiers, EXP/Zen boosts, and daily coins.", "Cấu hình gói VIP Đồng/Bạc/Vàng, hệ số EXP/Zen và xu hàng ngày.", "servers", "cash-shop-catalog", "topup-milestones"),
                new("coins-currencies", "payments-vip", "oi-dollar", "Coins & currencies", "Xu & tiền tệ", "Goblin Points for play time and the coins and items allowed as player shop prices.", "Goblin Point theo thời gian chơi, và coin, vật phẩm được dùng làm giá trong cửa hàng cá nhân.", "cash-shop-catalog", "bank-topups", "onboarding-starter-kit"),
            ]),
        new(
            "team-access",
            "oi-people",
            "Team & Access",
            "Đội ngũ & Quyền",
            [
                new("team", "team-access", "oi-people", "Team & Permissions", "Nhóm & Phân quyền", "Manage members, custom roles from templates, and API keys.", "Quản lý thành viên, vai trò tùy chỉnh từ mẫu và khóa API.", "users", "api-keys", "host-profile"),
                new("users", "team-access", "oi-key", "Admin Users", "Tài khoản Admin", "Manage panel operator logins, roles, and 2FA enforcement.", "Quản lý tài khoản đăng nhập bảng điều khiển và phân quyền.", "api-keys", "account/security", "audit"),
                new("account/security", "team-access", "oi-lock-locked", "2FA & Security", "Bảo mật 2 lớp (2FA)", "Set up authenticator two-factor security for your admin login.", "Thiết lập xác thực hai lớp cho tài khoản quản trị.", "users", "api-keys", "audit"),
                new("api-keys", "team-access", "oi-share-boxed", "API Keys & MCP", "Khóa API & MCP", "Create scoped API tokens for website bridge and external tools.", "Tạo khóa API cho bridge website và công cụ tự động.", "users", "audit", "host-settings"),
                new("management-devices", "team-access", "oi-tablet", "Management devices", "Thiết bị quản lý", "Pair and revoke private-network management devices with scoped Viewer, Operator, or Administrator roles.", "Ghép nối và thu hồi thiết bị quản lý qua mạng riêng với quyền Chỉ xem, Vận hành hoặc Quản trị viên.", "server-control", "api-keys", "users"),
                new("remote-support", "team-access", "oi-shield", "Remote Support Consent", "Chấp thuận Hỗ trợ Từ xa", "View, enable with expiry, or immediately revoke Hub remote-support consent (off by default).", "Xem, bật có thời hạn hoặc thu hồi ngay quyền hỗ trợ từ xa của Hub (mặc định tắt).", "management-devices", "audit", "api-keys"),
                new("audit", "team-access", "oi-clipboard", "Admin Audit", "Nhật ký quản trị", "Track every operator and API action recorded by the panel.", "Theo dõi mọi thao tác quản trị đã thực hiện.", "activity-log", "api-keys", "users"),
                new("bug-reports", "team-access", "oi-bug", "Bug Reports", "Báo lỗi", "Players' bug reports: answer, reward, send to the developer.", "Báo lỗi của người chơi: trả lời, thưởng, gửi nhà phát triển.", "activity-log", "account-safety"),
            ]),
        new(
            "shared",
            "oi-link-intact",
            "Shared (all seasons)",
            "Dùng chung (mọi season)",
            [
                new("accounts", "shared", "oi-person", "Accounts", "Tài khoản", "Search accounts, edit passwords, states, and characters.", "Tìm tài khoản, đổi mật khẩu, trạng thái và nhân vật.", "logged-in", "account-safety", "activity-log"),
                new("bans", "shared", "oi-ban", "Bans & Mutes", "Khóa & Cấm chat", "Ban accounts/characters/IPs, mute chat, and inspect expiry.", "Khóa tài khoản, nhân vật, IP và cấm chat.", "accounts", "anti-cheat", "gm"),
                new("news", "shared", "oi-document", "News & Announcements", "Tin tức & Thông báo", "Publish bilingual EN/VI announcements and login panel news.", "Đăng tin tức song ngữ Anh/Việt cho website và màn hình đăng nhập.", "community", "event-alerts", "discord"),
                new("discord", "shared", "oi-chat", "Discord Bridge", "Kết nối Discord", "Connect Discord bot webhook and channel announcements.", "Kết nối bot Discord để đồng bộ chat và thông báo.", "community", "event-alerts", "plugins"),
            ]),
        new(
            "players",
            "oi-people",
            "Players (this season)",
            "Người chơi (season này)",
            [
                new("character-tools", "players", "oi-person", "Character Tools", "Công cụ nhân vật", "Teleport, restore, rename, and adjust character stats safely.", "Dịch chuyển, khôi phục, đổi tên và chỉnh chỉ số nhân vật.", "accounts", "gm", "bans"),
                new("guilds", "players", "oi-flag", "Guilds", "Bang hội", "Inspect guilds, alliances, and membership.", "Xem bang hội, liên minh và thành viên.", "guilds-levels-ladder", "castle-siege", "leaderboards"),
                new("leaderboards", "players", "oi-badge", "Leaderboards", "Bảng xếp hạng", "View live character levels, resets, and guilds.", "Xem bảng xếp hạng cấp, reset và bang hội.", "rankings-settings", "resets-relife", "top-races"),
                new("chat-log", "players", "oi-chat", "Chat Log", "Nhật ký chat", "Live game chat history with search and filters.", "Lịch sử chat trong game theo thời gian thực.", "banned-words", "logged-in", "accounts"),
                new("banned-words", "players", "oi-ban", "Banned Words", "Lọc từ cấm", "EN/VI profanity filter for chat, names, and guilds.", "Lọc từ nhạy cảm EN/VI khi chat và đặt tên.", "chat-log", "anti-cheat", "accounts"),
                new("activity-log", "players", "oi-list", "Activity Log", "Nhật ký hoạt động", "Per-player trades, coins, drops, mixes, and resets timeline.", "Nhật ký giao dịch, coin, rớt đồ, quay đồ và reset.", "economy-dashboard", "account-safety", "audit"),
                new("account-safety", "players", "oi-lock-locked", "Account Safety", "Bảo mật tài khoản", "Second password (vault PIN), item lock, and login/trade audit.", "Mật khẩu cấp 2, khóa đồ và lịch sử đăng nhập/giao dịch.", "accounts", "market", "activity-log"),
                new("anti-cheat", "players", "oi-warning", "Anti-Cheat", "Chống gian lận", "Configure attack speed, movement speed, and packet guard thresholds.", "Thiết lập ngưỡng kiểm tra tốc độ đánh, di chuyển và gói tin.", "banned-words", "login-limits", "accounts"),
                new("duplicate-items", "players", "oi-warning", "Duplicate Items", "Đồ nhân bản", "Items sharing one serial: frozen until you decide.", "Vật phẩm trùng serial: đóng băng tới khi bạn quyết định.", "account-safety", "activity-log", "market"),
                new("item-trace", "players", "oi-magnifying-glass", "Item trace", "Truy vết vật phẩm", "Search valuable item origins, timelines, and missing-origin scans.", "Tìm nguồn gốc vật phẩm giá trị, lịch sử giao dịch và quét thiếu nguồn gốc.", "duplicate-items", "activity-log", "audit"),
                new("gm", "players", "oi-badge", "GM Manager", "Quản lý GM", "Assign Game Master flags, command scopes, and GM activity.", "Phân quyền Game Master và theo dõi lệnh GM.", "accounts", "bans", "chat-commands"),
                new("bots", "players", "oi-people", "Bots & AI Population", "Bot & Người chơi AI", "Configure bot population, daily schedule, stocks, forbidden maps, and live bots online.", "Cấu hình số lượng bot, lịch online, hành trang, bản đồ cấm và theo dõi bot online.", "logged-in", "test-tools", "servers") { SearchKeywords = "bot ai population simulation" },
            ]),
        new(
            "shops",
            "oi-cart",
            "Shops & trading",
            "Cửa hàng & giao dịch",
            [
                new("cash-shop-catalog", "shops", "oi-credit-card", "Cash Shop Catalog", "Danh mục Cash Shop", "Manage in-game X shop items, coin prices, and limits.", "Quản lý gói Cash Shop X, giá coin và giới hạn.", "topup-milestones", "accounts", "merchants"),
                new("market", "shops", "oi-basket", "Item Market", "Chợ vật phẩm", "Monitor Shift+T web & NPC item marketplace listings and fees.", "Quản lý chợ vật phẩm Shift+T, thuế và danh sách bán.", "escrow-contracts", "economy-dashboard", "account-safety"),
                new("escrow-contracts", "shops", "oi-briefcase", "Escrow Contracts", "Giao dịch trung gian", "Manage Shift+C escrow contracts, holds, and dispute resolution.", "Quản lý hợp đồng giao dịch trung gian Shift+C và tranh chấp.", "market", "account-safety", "activity-log"),
                new("auction", "shops", "oi-tag", "Item Auction", "Đấu giá vật phẩm", "Timed per-season item auctions, bids, and deliveries needing review.", "Đấu giá vật phẩm theo season, đặt giá và giao dịch cần kiểm tra.", "market", "escrow-contracts", "off-trade"),
                new("jewel-bank", "shops", "oi-box", "Jewel Bank", "Ngân hàng ngọc", "Configure Shift+B shared jewel storage, fees, and master skill clears.", "Cấu hình Ngân hàng ngọc Shift+B, phí và tẩy điểm master.", "resets-relife", "leftovers", "economy-dashboard"),
                new("off-trade", "shops", "oi-dollar", "Offline Trade", "Bán hàng offline", "Configure /offtrade Zen or coin personal stores while offline.", "Cấu hình cửa hàng cá nhân /offtrade treo máy offline.", "market", "qol-settings", "account-safety"),
            ]),
        new(
            "events",
            "oi-star",
            "Events & rewards",
            "Sự kiện & phần thưởng",
            [
                new("timetable", "events", "oi-calendar", "Timetable", "Lịch sự kiện", "Configure the event calendar (H), invasions, and alerts in Sydney time.", "Cấu hình lịch sự kiện (phím H) và xâm lăng theo giờ Sydney.", "event-alerts", "s6-events", "world-bosses-rankings") { SearchKeywords = "holiday scheduler seasonal tet christmas lich le su kien mua" },
                new("event-alerts", "events", "oi-bell", "Event Alerts", "Thông báo sự kiện", "Manage Web Push VAPID notifications and Discord event posts.", "Quản lý thông báo đẩy Web Push và Discord cho sự kiện.", "timetable", "discord", "world-bosses-rankings"),
                new("server-announcements", "events", "oi-bullhorn", "Server announcements", "Thông báo server", "Messages shown in game to every player in turn, on a schedule.", "Thông báo hiện lần lượt trong game cho mọi người chơi theo chu kỳ.", "news", "event-alerts", "timetable"),
                new("castle-siege", "events", "oi-shield", "Castle Siege", "Công Thành Chiến", "Schedule Castle Siege stages, guilds, and siege rewards.", "Lịch trình Công Thành Chiến, bang đăng ký và thưởng.", "guilds-levels-ladder", "s6-events", "timetable"),
                new("s6-events", "events", "oi-timer", "S6 Events & Exchanges", "Sự kiện & Đổi thưởng S6", "Configure Last Man Standing (/lms), Loren Deep, Cherry Blossom (/blossom), and Lucky Coin (/luckycoin).", "Cấu hình Chiến Trường Sinh Tử (/lms), Loren Deep, Hoa Đào (/blossom) và Xu May Mắn (/luckycoin).", "timetable", "vault-chaos-rewards", "world-bosses-rankings"),
                new("s9-events", "events", "oi-fire", "S9 Events & Uruk", "Sự kiện S9 & Núi Uruk", "Configure Acheron Guardian, Arca Battle, Chaos Castle Survival, Tormented Square, Invasions, and Uruk Mountain.", "Cấu hình Hộ Vệ Acheron, Chiến Trường Arca, Hỗn Nguyên Lâu Sinh Tồn, Quảng Trường Đau Khổ, Xâm Lăng và Núi Uruk.", "s6-events", "timetable", "world-bosses-rankings"),
                new("arena", "events", "oi-shield", "Arena Characters & Battles", "Nhân vật & trận Đấu trường", "Arena characters per class (level, stats, gear, balance), 5v5 and battle royale settings.", "Nhân vật Đấu trường theo lớp (cấp, chỉ số, đồ, cân bằng), cài đặt 5v5 và đấu sinh tồn.", "top-races", "servers", "leaderboards"),
                new("cross-host-arena", "events", "oi-globe", "Cross-Host Giao Luu Arena", "Đấu trường Liên Server", "Opt in to experimental Cross-Host Giao Luu Arena with verified Google Hub link and 3-point disclaimer.", "Tham gia Đấu trường Giao lưu Liên Server thử nghiệm với tài khoản Google Hub đã xác minh.", "arena", "host-profile", "top-races"),
                new("world-bosses-rankings", "events", "oi-bolt", "World Bosses & Weekly Coins", "Boss thế giới & Đua tuần", "Configure custom boss spawns, damages, and weekly rewards.", "Cấu hình Boss thế giới, sát thương và thưởng tuần.", "timetable", "top-races", "mounts"),
                new("top-races", "events", "oi-bar-chart", "Top Races", "Đua top", "Create daily, weekly, monthly, or custom date-range competitions.", "Tạo sự kiện đua top ngày, tuần, tháng hoặc ngày đặc biệt.", "resets-relife", "leaderboards", "gift-codes"),
                new("missions-rewards", "events", "oi-task", "Missions & Coins", "Nhiệm vụ & Xu", "Configure J daily/weekly missions, streaks, and online coin caps.", "Thiết lập nhiệm vụ ngày/tuần, chuỗi và giới hạn coin mỗi ngày.", "onboarding-starter-kit", "gift-codes", "community"),
                new("engagement-settings", "events", "oi-star", "Engagement Settings", "Cài đặt Tương tác", "Configure Hub-gated Daily Quests and Weekly Rankings settings.", "Cấu hình Nhiệm vụ ngày và Bảng xếp hạng tuần.", "missions-rewards", "world-bosses-rankings"),
                new("onboarding-starter-kit", "events", "oi-flag", "Onboarding & Starter Kit", "Tân thủ & Quà khởi đầu", "Configure Y new-player tutorial steps and starter gear.", "Thiết lập hướng dẫn tân thủ phím Y và trang bị khởi đầu.", "missions-rewards", "buffer-npc", "gift-codes"),
                new("live-view", "events", "oi-eye", "Live character view", "Xem nhân vật trực tiếp", "Choose which parts of the live view players get on the website, and for which VIP level.", "Chọn phần xem trực tiếp mà người chơi được dùng trên website và theo cấp VIP nào.", "vip", "off-trade", "event-alerts"),
                new("public-item-trail", "events", "oi-eye", "Soi Server (Public Item Trail)", "Soi Server (Nhật ký Vật phẩm)", "Hub-gated public high-value item trail settings (mask names & 1-30 day retention).", "Cài đặt Soi Server công khai khóa bởi Hub (ẩn tên nhân vật & lưu 1-30 ngày).", "live-view", "activity-log", "item-trace"),
                new("community", "events", "oi-comment-square", "Community & Zalo/Discord", "Cộng đồng Discord/Zalo", "Manage K community events, Discord/Zalo coin approvals, and feed.", "Duyệt thưởng Zalo/Discord, sự kiện K và tin nổi bật.", "discord", "gift-codes", "event-alerts"),
                new("guilds-levels-ladder", "events", "oi-people", "Guild Levels & Ladder", "Cấp bang hội & Xếp hạng", "Configure guild buffs, XP sources, and weekly Monday prizes.", "Thiết lập cấp bang, buff thành viên và thưởng tuần thứ Hai.", "guilds", "castle-siege", "world-bosses-rankings"),
                new("lucky-number", "events", "oi-random", "Daily Lucky Number", "Con số may mắn", "Configure daily lottery tickets, pot shares, and Sydney draws.", "Thiết lập xổ số may mắn hằng ngày theo giờ Sydney.", "community", "gift-codes", "topup-milestones"),
                new("season-plan", "events", "oi-spreadsheet", "Season Plan", "Lộ trình season", "Stage progressive feature unlocks (+9 -> Master -> C3 Wings).", "Mở khóa tính năng theo từng giai đoạn season.", "catchup", "content-activation", "worlds"),
                new("gift-codes", "events", "oi-tag", "Gift Codes", "Gift Code", "Generate single/batch promo codes with EN/VI rules and items.", "Tạo mã quà tặng đơn hoặc hàng loạt kèm điều kiện & vật phẩm.", "topup-milestones", "missions-rewards", "community"),
                new("gift-box", "events", "oi-inbox", "Gift Box & Mail", "Hòm quà & Thư", "Send in-game item/Zen/coin packages to players' Gift Box.", "Gửi thư kèm vật phẩm, Zen và coin vào Hòm quà người chơi.", "gift-codes", "missions-rewards", "accounts"),
                new("holiday-gifts", "events", "oi-star", "Holiday gifts", "Quà lễ hội", "Schedule holiday gift drops, launch fireworks, start mini-games, or give gifts to online players.", "Thiết lập rớt quà lễ hội, bắn pháo hoa, mở mini-game hoặc tặng quà cho người đang online.", "gift-box", "timetable", "edit-item-drops"),
                new("gremory-case", "events", "oi-box", "Gremory Case", "Kho Thưởng Gremory", "Season 9: see a player's waiting rewards and give an item into the case.", "Season 9: xem phần thưởng đang chờ của người chơi và tặng vật phẩm vào kho.", "gift-box", "accounts", "gift-codes"),
            ]),
        new(
            "rules",
            "oi-shield",
            "Game rules",
            "Luật chơi",
            [
                new("servers", "rules", "oi-project", "Servers & Rates", "Server & Tỉ lệ", "Start/stop servers, VIP-only locks, and EXP/Drop/Zen rates.", "Bật/tắt server, khóa phòng VIP và tỉ lệ EXP/Drop/Zen.", "", "worlds", "rate-tuning"),
                new("difficulty", "rules", "oi-bar-chart", "Server Difficulty", "Độ khó của server", "Set EXP, drops, resets, the Chaos Machine and rewards to easy, medium or hard in one go.", "Đặt EXP, rớt đồ, reset, Máy Chaos và thưởng sang dễ, vừa hoặc khó trong một lần.", "servers", "rate-tuning", "resets-relife") { SearchKeywords = "preset easy medium hard classic grind độ khó dễ vừa khó" },
                new("rate-tuning", "rules", "oi-dial", "Rate & Balance Tuning", "Cân chỉnh tỉ lệ ngọc & sát thương", "Jewel of Soul/Life rates, the Chaos mix broadcast, the Zen drop multiplier and per-class damage.", "Tỉ lệ Ngọc Tâm Linh/Sinh Mệnh, thông báo ép Chaos, hệ số rớt Zen và sát thương theo phái.", "servers", "s6-events", "gameplay-rules"),
                new("gameplay-rules", "rules", "oi-shield", "Gameplay Rules & Happy Hours", "Luật bản đồ & Giờ vàng", "Adjust per-map PvP/PK/EXP/drop rules, scheduled happy hours, combat limits, and monster AI.", "Chỉnh luật PvP/PK/EXP/rớt đồ theo bản đồ, giờ vàng sự kiện, giới hạn chiến đấu và AI quái.", "rate-tuning", "anti-cheat", "qol-settings"),
                new("config-helper", "rules", "oi-dial", "Skill & Drop Config Helper", "Trợ lý cấu hình Kỹ năng & Tỉ lệ rơi", "Apply safe Skill Mana/AG/Buff Duration and Drop-Rate presets with live previews instead of raw editing.", "Áp dụng gói cấu hình Mana/AG/Thời gian buff kỹ năng và Tỉ lệ rơi đồ an toàn với xem trước thay vì sửa dữ liệu thô.", "rate-tuning", "edit-item-drops", "gameplay-rules") { SearchKeywords = "skill cooldown mana ability buff duration drop rate preset config helper" },
                new("catchup", "rules", "oi-arrow-top", "Catch-up Cap", "Giới hạn đuổi kịp", "Set daily top level/reset caps and underdog EXP boosts.", "Giới hạn cấp/reset hằng ngày và hệ số EXP hỗ trợ người mới.", "season-plan", "resets-relife", "rate-tuning"),
                new("resets-relife", "rules", "oi-loop-circular", "Resets & Relife", "Reset và relife", "Configure reset tiers, relife rules, and offline /uythac auto-reset.", "Cấu hình mức Reset, Relife và ủy thác tự reset.", "rankings-settings", "top-races", "jewel-bank"),
                new("stat-reset", "rules", "oi-reload", "Stat reset", "Tẩy điểm", "Let players redistribute their stat points with /resetstats, and what it costs.", "Cho người chơi cộng lại điểm chỉ số bằng /resetstats, và chi phí.", "resets-relife", "jewel-bank", "rankings-settings"),
                new("party-options", "rules", "oi-link-intact", "Party Options & Spots", "Tổ đội & Bãi săn", "Manage /partypass auto-rejoin and preset P hunting spots.", "Quản lý mật khẩu tổ đội /partypass và danh sách bãi săn.", "teleport-npc", "buffer-npc", "qol-settings"),
                new("qol-settings", "rules", "oi-wrench", "QoL Commands & Mining", "Lệnh tiện ích & Đào khoáng", "Configure /requests, /srvinfo, and /qolmine excavation cooldowns and rewards.", "Cấu hình lệnh /requests, /srvinfo và đào khoáng /qolmine.", "off-trade", "party-options", "autoplay"),
                new("inspect-events-status", "rules", "oi-eye", "Inspect & Events Status", "Xem trang bị & Sự kiện", "Read-only Hub switch status for Equipment Inspect (12 slots) and Events Table Reminders.", "Trạng thái công tắc Hub (chỉ đọc) cho Xem trang bị (12 ô) và Bảng Nhắc Lịch Sự kiện.", "qol-settings", "timetable", "event-alerts") { SearchKeywords = "inspect equipment events table reminders xem trang bi nhac lich su kien qol" },
                new("autoplay", "rules", "oi-bolt", "Auto Play", "Tự động chơi", "Controls for Auto Play (Z / Alt+Z), Auto Play after you leave the game (/offlevel), and auto-reset.", "Cấu hình tập trung Tự động chơi (Z / Alt+Z), Tự động chơi khi đã thoát game (/offlevel) và tự reset.", "qol-settings", "resets-relife", "vip") { SearchKeywords = "autoplay auto play ultimate-autoplay mu helper offlevel uythac tu dong choi" },
                new("rankings-settings", "rules", "oi-list-rich", "In-Game Rankings & Add Stats", "BXH & Cộng điểm nhanh", "Toggle Shift+H live rankings window and Shift+A bulk stat add.", "Bật/tắt bảng xếp hạng Shift+H và cộng điểm nhanh Shift+A.", "leaderboards", "resets-relife", "custom-ranks"),
                new("custom-ranks", "rules", "oi-star", "Custom Ranks & Titles", "Danh hiệu tùy chỉnh", "Define unlockable EN/VI nameplate titles and attribute bonuses.", "Tạo danh hiệu hiển thị cạnh tên nhân vật và chỉ số cộng thêm.", "rankings-settings", "marriage", "accounts") { SearchKeywords = "custom ranks danh hieu title /title custom module" },
                new("custom-modules-status", "rules", "oi-layers", "Hub Studio & Custom Modules", "Hub Studio & Module Tùy chỉnh", "Launch Hub Studio, inspect 5 signed Custom Modules status, and track Referral Time-Gate progress.", "Mở Hub Studio, xem trạng thái 5 Module Tùy chỉnh đã ký và theo dõi Mốc Thời gian Giới thiệu.", "custom-ranks", "talismans", "mounts") { SearchKeywords = "hub studio launchpad custom modules module tuy chinh be phong referral time-gate" },
                new("chat-commands", "rules", "oi-terminal", "Chat Commands", "Lệnh chat", "Inspect available player and GM slash commands.", "Xem danh sách lệnh chat của người chơi và GM.", "plugins", "admin-guide", "banned-words"),
                new("marriage", "rules", "oi-heart", "Marriage", "Kết hôn", "Configure /marry Devias ceremony, couples buffs, and web list.", "Cấu hình kết hôn tại Devias, buff cặp đôi và bảng công khai.", "custom-ranks", "party-options", "community") { SearchKeywords = "marriage ket hon /marry shift+m custom module" },
                new("mounts", "rules", "oi-badge", "Mount Chain", "Chuỗi thú cưỡi", "Configure Golden Boss shards and Shift+U mount upgrades.", "Rơi mảnh từ Boss Hoàng Kim và nâng cấp thú cưỡi Shift+U.", "world-bosses-rankings", "leftovers", "item-definitions") { SearchKeywords = "mounts thu cuoi shift+u mount chain custom module" },
                new("content-activation", "rules", "oi-circle-check", "Content Activation", "Kích hoạt tính năng", "Switch maps, classes, monsters, items, mini games, skills and quests on or off.", "Bật/tắt bản đồ, lớp nhân vật, quái, vật phẩm, mini game, kỹ năng và nhiệm vụ.", "setup", "season-plan", "plugins") { SearchKeywords = "Classic content skill quest kỹ năng nhiệm vụ" },
                new("classic-quirks", "rules", "oi-wrench", "Classic 0.97d Nostalgia / Quirks", "Hoài niệm & Quirk Classic 0.97d", "Hub-gated Classic 0.97d nostalgia quirks (all off by default) with trigger guides and warnings.", "Các tùy chọn hoài niệm Classic 0.97d khóa bởi Hub (mặc định tắt) kèm hướng dẫn và cảnh báo.", "content-activation", "season-quirks", "fun-lucky-mode"),
                new("season-quirks", "rules", "oi-wrench", "S6.3 / S9 Quirks & Custom Rules", "Quirk & Quy tắc Tùy chỉnh S6.3 / S9", "Hub-gated S6.3 and S9 combat quirks and item/PK rules (all off by default).", "Các quirk chiến đấu và quy tắc đồ/PK cho S6.3 và S9 khóa bởi Hub (mặc định tắt).", "gameplay-rules", "classic-quirks", "fun-lucky-mode"),
                new("fun-lucky-mode", "rules", "oi-random", "Fun / Lucky x2 Mode", "Chế độ Vui / Nhân đôi May mắn (x2)", "Controlled Fun / Lucky x2 cloning (0-25%) with [Fun/Clone] tag and 1-click purge.", "Chế độ nhân đôi may mắn (0-25%) gắn nhãn [Vui/Bản sao] và nút xóa nhanh.", "gameplay-rules", "classic-quirks", "season-quirks"),
            ]),
        new(
            "items",
            "oi-box",
            "Items & crafting",
            "Vật phẩm & chế tạo",
            [
                new("item-definitions", "items", "oi-tag", "Item Definitions", "Định nghĩa vật phẩm", "Create/edit items, EN/VI tooltips, glow colors, and stats.", "Thêm/sửa vật phẩm, mô tả EN/VI, màu phát sáng và chỉ số.", "edit-item-drops", "merchants", "fixed-options"),
                new("edit-item-drops", "items", "oi-data-transfer-download", "Item Drops", "Tỉ lệ rớt vật phẩm", "Manage monster and map item drop pools and percentages.", "Quản lý nhóm rơi đồ theo quái và bản đồ.", "item-definitions", "fixed-options", "rate-tuning"),
                new("fixed-options", "items", "oi-pin", "Fixed Item Options", "Tùy chọn đồ cố định", "Pin Skill, Luck, Excellent, or level options on specific drops.", "Cố định dòng Tuyệt Hảo, May Mắn, Tuyệt Chiêu cho đồ rơi.", "edit-item-drops", "item-definitions", "vault-chaos-rewards"),
                new("talismans", "items", "oi-aperture", "Talismans & Figurines", "Bùa & Tượng cộng chỉ số", "Define passive inventory talismans and stat-grant scrolls.", "Tạo bùa tăng chỉ số khi mang trong túi và sách cộng điểm.", "item-definitions", "custom-ranks", "cash-shop-catalog") { SearchKeywords = "talismans bua tuong figurines custom module" },
                new("vault-chaos-rewards", "items", "oi-beaker", "Chaos Machine & Rewards", "Máy Chaos & Thưởng sự kiện", "Adjust Chaos mix success rates, multi-vaults, and event chests.", "Chỉnh tỉ lệ xoay Chaos, rương mở rộng và thưởng sự kiện.", "s6-events", "leftovers", "fixed-options"),
                new("leftovers", "items", "oi-reload", "Combining Leftovers", "Đổi đồ dư & Nâng hộp", "Set box upgrade recipes and surplus item exchange rewards.", "Công thức nâng cấp hộp Shift+O và gói đổi nguyên liệu dư.", "mounts", "jewel-bank", "vault-chaos-rewards") { SearchKeywords = "leftovers do du nang hop shift+o custom module" },
                new("s9-systems", "items", "oi-star", "S9 Systems (Muun / Pentagram)", "Hệ thống S9 (Muun / Ngũ Hành)", "Configure Muun pets, Pentagram elemental combat, S9 skills 618-621, 330 Master cap, and S9 Minimap.", "Cấu hình Muun, Ngũ Hành Pentagram, kỹ năng 618-621, Master cấp 330 và Minimap S9.", "accounts", "rate-tuning", "gameplay-rules"),
            ]),
        new(
            "world",
            "oi-map",
            "World & NPCs",
            "Bản đồ & NPC",
            [
                new("worlds", "world", "oi-globe", "Worlds", "Thế giới (Multi-World)", "Configure worlds, opening dates, and isolated saves.", "Cấu hình nhiều thế giới và ngày khai mở.", "servers", "setup", "import-server"),
                new("world-editor", "world", "oi-layers", "3D World Editor", "Trình sửa thế giới 3D", "Edit 3D map objects, foliage, and props interactively.", "Chỉnh sửa mô hình vật thể 3D trên từng bản đồ.", "map-editor", "terrain-editor", "worlds") { SearchKeywords = "map studio chao lua lorencia swap object doi vat the 3d prop" },
                new("map-studio", "world", "oi-map", "HNMO Map Studio (Hub)", "HNMO Map Studio (trên Hub)", "Launch Hub-hosted HNMO Map Studio and sync or restore signed map override packs.", "Mở HNMO Map Studio trên Hub và đồng bộ hoặc khôi phục gói bản đồ đã ký.", "world-editor", "map-editor", "hub-brain"),
                new("map-editor", "world", "oi-grid-four-up", "Map Spawn Editor", "Chỉnh sửa quái bản đồ", "Place monster spawns and NPC positions on 2D map grids.", "Chỉnh sửa vị trí quái và NPC trên bản đồ 2D.", "world-editor", "terrain-editor", "teleport-npc"),
                new("terrain-editor", "world", "oi-brush", "Terrain Safezone & Walk Map", "Vùng an toàn & Địa hình", "Paint safe zones, obstacles, and walkable terrain flags.", "Chỉnh vùng an toàn, vật cản và ô di chuyển được.", "map-editor", "world-editor", "worlds") { SearchKeywords = "pk brush co pk vung pk chao lua lorencia map studio" },
                new("merchants", "world", "oi-cart", "Merchant Stores", "Cửa hàng NPC", "Edit NPC shop tabs and item stocks cleanly.", "Chỉnh sửa gian hàng và vật phẩm NPC.", "item-definitions", "cash-shop-catalog", "edit-item-drops"),
                new("buffer-npc", "world", "oi-plus", "Buffer NPC", "NPC Hỗ trợ (Elf)", "Configure starter buff level caps, durations, and NPC numbers.", "Cấu hình giới hạn cấp nhận buff Elf và thời gian hiệu lực.", "onboarding-starter-kit", "teleport-npc", "party-options"),
                new("teleport-npc", "world", "oi-map-marker", "Teleport NPC", "NPC Dịch chuyển", "Edit custom warp gates, Zen costs, VIP, and PK checks.", "Thiết lập điểm dịch chuyển, phí Zen, điều kiện VIP và PK.", "party-options", "world-editor", "servers"),
                new("monster-strength", "world", "oi-bolt", "Monster strength", "Sức mạnh quái vật", "Make every monster stronger by a percentage of its damage, defense and health.", "Làm mọi quái mạnh hơn theo phần trăm sát thương, phòng thủ và máu.", "map-editor", "world-bosses-rankings", "servers"),
            ]),
        new(
            "system",
            "oi-cog",
            "System",
            "Hệ thống",
            [
                new("maintenance-tools", "system", "oi-wrench", "Maintenance Tools", "Công cụ bảo trì", "Preview cleanup tasks, clear locks, and run admin fixes.", "Xem trước và chạy công cụ bảo trì dữ liệu có lưu nhật ký.", "state-retention", "db-log-retention", "crash-watch"),
                new("state-retention", "system", "oi-layers", "Player State & Archival", "Lưu trữ & Dọn dữ liệu", "Configure PostgreSQL player feature state storage and archival retention days.", "Cấu hình lưu trạng thái tính năng vào PostgreSQL và số ngày dọn dữ liệu cũ.", "db-log-retention", "maintenance-tools", "host-settings"),
                new("connection-limits", "system", "oi-transfer", "Connection limits", "Giới hạn kết nối", "Game clients per IP address and the login timeout.", "Số client game mỗi địa chỉ IP và thời gian chờ đăng nhập.", "login-limits", "anti-cheat", "bans"),
                new("login-limits", "system", "oi-lock-locked", "Login limits", "Giới hạn đăng nhập", "Unified game windows per IP and per PC, host exemption, IP exceptions, and whether players over a limit are only marked or blocked.", "Giới hạn cửa sổ game theo IP và theo máy, miễn trừ máy chạy HNMO, ngoại lệ IP và chọn chỉ đánh dấu hay chặn người chơi vượt giới hạn.", "anti-cheat", "connection-limits", "bans"),
                new("test-tools", "system", "oi-beaker", "Test tools", "Công cụ thử nghiệm", "Test mode only: bulk test/GM accounts, simulated bots, and safe test-data cleanup.", "Chỉ ở chế độ thử nghiệm: tạo hàng loạt tài khoản thử/GM, bot mô phỏng và dọn dữ liệu thử.", "stripe", "bots", "audit"),
                new("import-server", "system", "oi-cloud-upload", "Import Another Server", "Nhập dữ liệu server khác", "Dry-run and import accounts, characters, shops, and drops safely.", "Xem thử và nhập tài khoản, nhân vật, shop từ server cũ.", "worlds", "setup", "maintenance-tools"),
                new("plugins", "system", "oi-puzzle-piece", "Plug-ins", "Quản lý Plug-in", "Enable/disable server extensions and edit raw plug-in JSON.", "Bật/tắt các plug-in mở rộng và sửa cấu hình chi tiết.", "chat-commands", "content-activation", "host-settings"),
                new("setup", "system", "oi-cog", "Setup & Initialization", "Khởi tạo dữ liệu", "Install database versions (0.75 / 0.97d / Season 6) and seed data.", "Cài đặt dữ liệu ban đầu và phiên bản 0.75 / 0.97d / Season 6.", "updates", "worlds", "admin-guide") { SectionEn = "Developer tools", SectionVi = "Công cụ nhà phát triển" },
                new("logging-configuration", "system", "oi-signal", "Logging Levels", "Cấu hình mức log", "Adjust Serilog verbosity per subsystem.", "Tùy chỉnh mức độ ghi nhận log theo từng phân hệ.", "server-logs", "network-analyzer", "host-settings"),
                new("network-analyzer", "system", "oi-pulse", "Packet Analyzer", "Phân tích gói tin", "Inspect live/archived packets sent between client and server.", "Theo dõi gói tin trực tiếp giữa web client và game server.", "chat-commands", "server-logs", "servers"),
                new("config-captions", "system", "oi-globe", "Translations & Captions", "Dịch thuật cấu hình", "Link or refresh bilingual captions across game items/maps.", "Cập nhật và đồng bộ bản dịch vật phẩm, bản đồ.", "updates", "item-definitions", "admin-guide"),
                new("create-game-server", "system", "oi-plus", "Create Game Server", "Tạo Game Server mới", "Create a new game server instance definition.", "Tạo cấu hình server trò chơi mới.", "servers", "worlds", "setup"),
                new("create-connect-server", "system", "oi-plus", "Create Connect Server", "Tạo Connect Server mới", "Create a new connect server gateway definition.", "Tạo cấu hình cổng kết nối Connect Server mới.", "servers", "create-game-server", "setup"),
            ]),
        new(
            "help",
            "oi-book",
            "Help",
            "Trợ giúp",
            [
                new("admin-guide", "help", "oi-book", "Admin Guide & Recipes", "Cẩm nang quản trị", "Searchable host manual with step-by-step configuration recipes.", "Tài liệu quản trị có tìm kiếm và các công thức thao tác nhanh.", "", "setup", "import-server"),
                new("upgrade-readiness", "help", "oi-task", "1.0.9 -> 1.1.0 Upgrade Readiness", "Kiểm tra nâng cấp 1.0.9 -> 1.1.0", "Pre-flight checklist for PostgreSQL 16, backups, disk headroom, and safe rollback.", "Bảng kiểm tra trước khi nâng cấp: PostgreSQL 16, sao lưu, dung lượng đĩa và hoàn tác an toàn.", "", "updates", "db-log-retention"),
                new("help-hub", "help", "oi-compass", "Host Help & Guide Hub", "Trung tâm Trợ giúp Host", "Unified searchable hub linking every AdminPanel guide, checklist, safety card, and FAQ.", "Trung tâm tra cứu hợp nhất toàn bộ hướng dẫn, lộ trình, thẻ bảo mật và hỏi đáp.", "", "online-guide", "upgrade-readiness"),
                new("video-guides", "help", "oi-video", "Video Guides (30 Clips)", "Video Hướng dẫn (30 Clip)", "Short 30-60s video walkthroughs with offline EN/VI step-by-step fallback cards.", "30 video hướng dẫn ngắn 30-60s kèm thẻ hướng dẫn chữ EN/VI ngoại tuyến.", "admin-guide", "setup", "merchants"),
            ]),
    ];

    /// <summary>The groups whose pages are shared by every season unless <see cref="ScopeOverrides"/> says otherwise.</summary>
    private static readonly HashSet<string> SharedGroups = new(StringComparer.Ordinal) { "identity-website", "connection-server", "payments-vip", "team-access", "shared", "help" };

    /// <summary>
    /// Pages whose scope is not their group's. Shared: the host computer's own settings file, the launcher, its
    /// log folder and the server's appsettings.json, which every season program uses. The Updates page stays "this
    /// season": its game data tab is per season, its HNMO tab shows its own "shared" badge. This season: pages in a shared
    /// group which save plug-in settings in this season's database (each season program has its own database, see
    /// <c>ConfigFileDatabaseConnectionStringProvider.ApplySeason</c>) and are used by this season's game program.
    /// </summary>
    private static readonly Dictionary<string, AdminNavScope> ScopeOverrides = new(StringComparer.OrdinalIgnoreCase)
    {
        ["server-control"] = AdminNavScope.Shared,
        ["finish-setup"] = AdminNavScope.Shared,
        ["download"] = AdminNavScope.Shared,
        ["seasons"] = AdminNavScope.Shared,
        ["online-guide"] = AdminNavScope.Shared,
        ["host-settings"] = AdminNavScope.Shared,
        ["domain-https"] = AdminNavScope.Shared,
        ["crash-watch"] = AdminNavScope.Shared,
        ["server-logs"] = AdminNavScope.Shared,
        ["logging-configuration"] = AdminNavScope.Shared,
        ["updates"] = AdminNavScope.ThisSeason,
        ["db-log-retention"] = AdminNavScope.ThisSeason,
        ["stripe"] = AdminNavScope.ThisSeason,
        ["topup-milestones"] = AdminNavScope.ThisSeason,
        ["vip"] = AdminNavScope.ThisSeason,
        ["bug-reports"] = AdminNavScope.ThisSeason,
        ["coins-currencies"] = AdminNavScope.ThisSeason,
    };

    /// <summary>
    /// Pages for some seasons only, from the game code: the Arena plug-in runs only in the Arena program
    /// (<c>ArenaRules.Active</c>), the Season 9 systems only in Season 9 (<c>SeasonNineSystemsPlugIn.IsActive</c>),
    /// Mount Chain never in the Arena (<c>MountChainPlugIn.IsArenaProgram</c>); these are hidden on the other panels.
    /// The Season 9 events run only in Season 9 by default (<c>SeasonNineEventsConfiguration.SeasonNineOnly</c>), a
    /// switch on the page, so that page stays in every menu with its "Season 9 only" badge.
    /// </summary>
    private static readonly Dictionary<string, (string[] Seasons, bool Hidden)> SeasonOnly = new(StringComparer.OrdinalIgnoreCase)
    {
        ["arena"] = ([HnmoSeasonInstance.Arena], true),
        ["s9-systems"] = ([HnmoSeasonInstance.SeasonNine], true),
        ["mounts"] = ([HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine], true),
        ["cash-shop-catalog"] = ([HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Classic], true),
        ["gremory-case"] = ([HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine], true),
        ["castle-siege"] = ([HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Classic], true),
        ["season-plan"] = ([HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine], true),
        ["leftovers"] = ([HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine], true),
        ["talismans"] = ([HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine], true),
        ["jewel-bank"] = ([HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine], true),
        ["market"] = ([HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine], true),
        ["escrow-contracts"] = ([HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine], true),
        ["s9-events"] = ([HnmoSeasonInstance.SeasonNine], false),
    };

    private static readonly IReadOnlyList<AdminNavGroup> GroupList = CatalogGroups
        .Select(g => g with { Entries = g.Entries.Select(e => WithScope(e, g.Id)).ToList() })
        .ToList();

    private static readonly IReadOnlyList<AdminNavEntry> AllEntries = GroupList.SelectMany(g => g.Entries).ToList();

    private static readonly Dictionary<string, AdminNavEntry> EntriesByRoute =
        AllEntries.ToDictionary(e => e.Route, StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the menu groups in menu order: Dashboard, Host Profile, Shared, Players,
    /// Shops &amp; trading, Events &amp; rewards, Game rules, Items &amp; crafting, Skills &amp; classes,
    /// World &amp; NPCs, System, Help.</summary>
    public static IReadOnlyList<AdminNavGroup> Groups => GroupList;

    /// <summary>Gets a flat list of every catalogued navigation entry (unique per route).</summary>
    public static IReadOnlyList<AdminNavEntry> Entries => AllEntries;

    /// <summary>Looks up a catalog entry by normalized route path.</summary>
    /// <param name="route">Route path (e.g. <c>/servers</c> or <c>servers</c>).</param>
    /// <returns>The entry or <c>null</c>.</returns>
    public static AdminNavEntry? FindByRoute(string? route)
    {
        var key = AdminNavigationPreferences.NormalizeRoute(route);
        return EntriesByRoute.TryGetValue(key, out var entry) ? entry : null;
    }

    /// <summary>Looks up the menu group that holds a page.</summary>
    /// <param name="route">Route path (e.g. <c>/servers</c> or <c>servers</c>).</param>
    /// <returns>The group or <c>null</c> when the page is not in the menu.</returns>
    public static AdminNavGroup? FindGroupOf(string? route) =>
        FindByRoute(route) is { } entry ? GroupList.FirstOrDefault(g => g.Id == entry.GroupId) : null;

    /// <summary>Searches EN &amp; VI titles, descriptions, and routes case-insensitively.</summary>
    /// <param name="query">Search text.</param>
    /// <param name="maxResults">Maximum entries returned.</param>
    /// <param name="isVisible">Which pages may be found (the same check as the menu), or <c>null</c> for all.</param>
    /// <returns>Matching navigation entries.</returns>
    public static IReadOnlyList<AdminNavEntry> Search(string? query, int maxResults = 10, Func<AdminNavEntry, bool>? isVisible = null)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var term = query.Trim();
        return AllEntries
            .Where(e =>
                e.TitleEn.Contains(term, StringComparison.OrdinalIgnoreCase)
                || e.TitleVi.Contains(term, StringComparison.OrdinalIgnoreCase)
                || e.DescriptionEn.Contains(term, StringComparison.OrdinalIgnoreCase)
                || e.DescriptionVi.Contains(term, StringComparison.OrdinalIgnoreCase)
                || e.Route.Contains(term, StringComparison.OrdinalIgnoreCase)
                || (e.SearchKeywords?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false))
            .Where(e => isVisible is null || isVisible(e))
            .OrderByDescending(e =>
                e.TitleEn.StartsWith(term, StringComparison.OrdinalIgnoreCase)
                || e.TitleVi.StartsWith(term, StringComparison.OrdinalIgnoreCase))
            .ThenBy(e => e.LocalizedTitle, StringComparer.OrdinalIgnoreCase)
            .Take(maxResults)
            .ToList();
    }

    private static AdminNavEntry WithScope(AdminNavEntry entry, string groupId)
    {
        var scope = ScopeOverrides.TryGetValue(entry.Route, out var own)
            ? own
            : SharedGroups.Contains(groupId) ? AdminNavScope.Shared : AdminNavScope.ThisSeason;
        return SeasonOnly.TryGetValue(entry.Route, out var only)
            ? entry with { Scope = scope, OnlySeasons = only.Seasons, HiddenOnOtherSeasons = only.Hidden }
            : entry with { Scope = scope };
    }
}

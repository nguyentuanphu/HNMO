/**
 * Deterministic 30-clip scenario registry for Admin Panel Embedded Video Guides (1.1.0).
 * 6 categories x 5 clips = 30 scenarios (g01..g30), EN + VI, 30-60s each.
 * Zero GitHub links, zero PII, zero binary media committed to git.
 */

export const GUIDE_CATEGORIES = Object.freeze([
  {
    categoryId: 'setup-online',
    order: 1,
    title: { en: 'Setup, Launch & Online', vi: 'Cài đặt, Khởi chạy & Online' },
  },
  {
    categoryId: 'branding-ui',
    order: 2,
    title: { en: 'Server Name, Branding & UI', vi: 'Tên server, Thương hiệu & Giao diện' },
  },
  {
    categoryId: 'rates-drops-resets',
    order: 3,
    title: { en: 'EXP, Drops, Upgrading & Resets', vi: 'EXP, Rơi đồ, Đập ngọc & Reset' },
  },
  {
    categoryId: 'shops-cashshop-items',
    order: 4,
    title: { en: 'Starter Kits, Shops, Cash Shop & Items', vi: 'Tân thủ, Cửa hàng, Cash Shop & Vật phẩm' },
  },
  {
    categoryId: 'bots-events-bosses',
    order: 5,
    title: { en: 'Bots, AutoPlay, Events & Bosses', vi: 'Bot AI, AutoPlay, Sự kiện & Boss' },
  },
  {
    categoryId: 'guilds-security-backup',
    order: 6,
    title: { en: 'Guilds, Security, Backup & Troubleshooting', vi: 'Guild, Bảo mật, Sao lưu & Xử lý lỗi' },
  },
]);

function makeSteps(route, enSteps, viSteps, totalSeconds) {
  const count = Math.max(enSteps.length, viSteps.length, 3);
  const perStepMs = Math.floor((totalSeconds * 1000) / count);
  const build = (texts) =>
    texts.map((label, idx) => ({
      action: idx === 0 ? 'navigate' : idx === texts.length - 1 ? 'verify' : 'highlight',
      route,
      label,
      durationMs: idx === texts.length - 1 ? totalSeconds * 1000 - perStepMs * (texts.length - 1) : perStepMs,
    }));
  return {
    en: build(enSteps),
    vi: build(viSteps),
  };
}

function def(spec) {
  const primaryRoute = spec.routes[0];
  return {
    guideId: spec.guideId,
    categoryId: spec.categoryId,
    order: spec.order,
    enabled: true,
    durationSeconds: spec.durationSeconds,
    routes: spec.routes,
    title: { en: spec.titleEn, vi: spec.titleVi },
    summary: { en: spec.summaryEn, vi: spec.summaryVi },
    keywords: { en: spec.kwEn, vi: spec.kwVi },
    steps: makeSteps(primaryRoute, spec.fbEn, spec.fbVi, spec.durationSeconds),
    fallbackSteps: { en: spec.fbEn, vi: spec.fbVi },
  };
}

export const GUIDE_SCENARIOS = Object.freeze([
  // Group 1 — Setup, Launch & Online (01-05)
  def({
    guideId: 'g01-first-time-setup',
    categoryId: 'setup-online',
    order: 1,
    durationSeconds: 50,
    routes: ['/setup', '/finish-setup'],
    titleEn: 'First-Time Server Setup',
    titleVi: 'Thiết lập server lần đầu',
    summaryEn: 'Launch HNMO Server from a dedicated writable folder separate from the Client.',
    summaryVi: 'Mở HNMO Server từ thư mục riêng có quyền ghi, không trùng thư mục Client.',
    kwEn: ['setup', 'install', 'folder', 'launcher'],
    kwVi: ['cai dat', 'thiet lap', 'thu muc'],
    fbEn: [
      'Extract HNMO Server into a writable local folder.',
      'Start the server launcher and wait for the setup wizard.',
      'Keep the Client in a separate folder and complete setup.',
    ],
    fbVi: [
      'Giải nén HNMO Server vào thư mục cục bộ có quyền ghi.',
      'Mở trình khởi chạy server và chờ trình hướng dẫn hiện ra.',
      'Giữ thư mục Client riêng biệt và hoàn tất thiết lập.',
    ],
  }),
  def({
    guideId: 'g02-web-desktop-client-launch',
    categoryId: 'setup-online',
    order: 2,
    durationSeconds: 45,
    routes: ['/finish-setup', '/download'],
    titleEn: 'Web & Desktop Client Launch',
    titleVi: 'Mở Web & Desktop Client',
    summaryEn: 'Open Web or Desktop client safely with Office PC compatibility mode when needed.',
    summaryVi: 'Mở bản Web hoặc Desktop trong thư mục riêng, bật chế độ máy văn phòng nếu cần.',
    kwEn: ['client', 'web', 'desktop', 'office gpu', 'compat'],
    kwVi: ['mo game', 'ban web', 'may van phong'],
    fbEn: [
      'Open the Downloads page from the Finish Setup screen.',
      'Install Desktop Client into its own HNMO-Client folder.',
      'Enable Office PC Compatibility mode for older integrated GPUs.',
    ],
    fbVi: [
      'Mở trang Tải xuống từ màn hình Hoàn tất thiết lập.',
      'Cài Desktop Client vào thư mục HNMO-Client riêng.',
      'Bật chế độ tương thích máy văn phòng nếu dùng GPU tích hợp cũ.',
    ],
  }),
  def({
    guideId: 'g03-one-click-cloudflare-tunnel',
    categoryId: 'setup-online',
    order: 3,
    durationSeconds: 48,
    routes: ['/finish-setup', '/host-settings'],
    titleEn: '1-Click Online with Friends',
    titleVi: 'Mở Online 1 chạm (Cloudflare Tunnel)',
    summaryEn: 'Share your server securely via Cloudflare Tunnel with zero port forwarding.',
    summaryVi: 'Chia sẻ server với bạn bè qua Cloudflare Tunnel mà không cần mở port.',
    kwEn: ['online', 'cloudflare', 'tunnel', 'friends', 'share'],
    kwVi: ['mo online', 'chia se', 'khong mo port'],
    fbEn: [
      'Open Host Settings and choose the Online tab.',
      'Enable 1-Click Cloudflare Tunnel to create an HTTPS share link.',
      'Copy the generated invite link for your friends.',
    ],
    fbVi: [
      'Mở Cài đặt máy chủ và chọn mục Online.',
      'Bật Cloudflare Tunnel 1 chạm để tạo liên kết HTTPS.',
      'Sao chép liên kết mời và gửi cho bạn bè.',
    ],
  }),
  def({
    guideId: 'g04-advanced-online-hosting',
    categoryId: 'setup-online',
    order: 4,
    durationSeconds: 52,
    routes: ['/host-settings', '/network-analyzer'],
    titleEn: 'Advanced Online Hosting',
    titleVi: 'Mở Online nâng cao (Tailscale / VPS / Tên miền)',
    summaryEn: 'Configure Tailscale, Linux VPS, or a custom HTTPS domain and verify ports.',
    summaryVi: 'Cấu hình Tailscale, Linux VPS hoặc tên miền riêng và kiểm tra cổng kết nối.',
    kwEn: ['tailscale', 'vps', 'domain', 'https', 'port'],
    kwVi: ['ten mien', 'may chu ao', 'mang rieng'],
    fbEn: [
      'Open Network Analyzer to inspect listener readiness.',
      'Configure your custom HTTPS domain or Tailscale address.',
      'Run the reachability check before announcing to players.',
    ],
    fbVi: [
      'Mở Trình phân tích mạng để kiểm tra trạng thái cổng.',
      'Cấu hình tên miền HTTPS riêng hoặc địa chỉ Tailscale.',
      'Chạy kiểm tra kết nối trước khi thông báo cho người chơi.',
    ],
  }),
  def({
    guideId: 'g05-admin-login-and-gm',
    categoryId: 'setup-online',
    order: 5,
    durationSeconds: 46,
    routes: ['/setup', '/api-keys', '/accounts'],
    titleEn: 'Admin Login & GM Permissions',
    titleVi: 'Đăng nhập Admin & phân quyền GM',
    summaryEn: 'Sign in with Google or cookie-blocked fallback and assign GM roles safely.',
    summaryVi: 'Đăng nhập Google hoặc chế độ dự phòng khi bị chặn cookie và phân quyền GM.',
    kwEn: ['login', 'google', 'cookie', 'gm', 'role', 'permission'],
    kwVi: ['dang nhap', 'phan quyen', 'quan tri'],
    fbEn: [
      'Sign in using Google on the Admin login screen.',
      'If browser cookies are blocked, use the local fallback link.',
      'Open Accounts to assign or revoke GM roles.',
    ],
    fbVi: [
      'Đăng nhập bằng Google tại màn hình quản trị.',
      'Nếu trình duyệt chặn cookie, dùng hướng dẫn dự phòng cục bộ.',
      'Mở mục Tài khoản để cấp hoặc thu hồi quyền GM.',
    ],
  }),

  // Group 2 — Server Name, Branding & UI (06-10)
  def({
    guideId: 'g06-server-name-and-tagline',
    categoryId: 'branding-ui',
    order: 6,
    durationSeconds: 40,
    routes: ['/brand', '/finish-setup'],
    titleEn: 'Server Name, Tagline & Description',
    titleVi: 'Tên server, khẩu hiệu & mô tả',
    summaryEn: 'Customize how your server name and description appear across Launcher, Web, and Hub.',
    summaryVi: 'Chỉnh tên server, khẩu hiệu và mô tả hiển thị trên Launcher, Web và Hub.',
    kwEn: ['name', 'tagline', 'description', 'title'],
    kwVi: ['ten server', 'mo ta', 'khau hieu'],
    fbEn: [
      'Navigate to Branding in the Admin Panel.',
      'Enter your server name, short tagline, and EN/VI description.',
      'Save changes and preview them on the web header.',
    ],
    fbVi: [
      'Mở mục Thương hiệu trong Admin Panel.',
      'Nhập tên server, khẩu hiệu ngắn và mô tả EN/VI.',
      'Lưu thay đổi và xem trước trên thanh tiêu đề web.',
    ],
  }),
  def({
    guideId: 'g07-custom-branding-assets',
    categoryId: 'branding-ui',
    order: 7,
    durationSeconds: 45,
    routes: ['/brand', '/website-appearance'],
    titleEn: 'Custom Branding Assets',
    titleVi: 'Tùy biến logo, icon & hình nền',
    summaryEn: 'Upload custom logo, app icon, and launcher or website background artwork.',
    summaryVi: 'Tải lên logo, biểu tượng và hình nền riêng cho Launcher và website.',
    kwEn: ['logo', 'icon', 'background', 'theme', 'brand'],
    kwVi: ['thuong hieu', 'hinh nen', 'giao dien'],
    fbEn: [
      'Open Website Appearance under Branding.',
      'Upload optimized logo, icon, and background images.',
      'Verify contrast on both desktop and mobile viewports.',
    ],
    fbVi: [
      'Mở mục Giao diện website trong phần Thương hiệu.',
      'Tải lên ảnh logo, biểu tượng và hình nền đã tối ưu.',
      'Kiểm tra độ tương phản trên cả máy tính và điện thoại.',
    ],
  }),
  def({
    guideId: 'g08-community-links-and-motd',
    categoryId: 'branding-ui',
    order: 8,
    durationSeconds: 38,
    routes: ['/website-appearance', '/host-settings'],
    titleEn: 'Community Links & MOTD',
    titleVi: 'Link cộng đồng (Discord/Zalo) & thông báo',
    summaryEn: 'Set official Discord/Zalo invite links and configure in-game MOTD notices.',
    summaryVi: 'Thiết lập liên kết Discord/Zalo và thông báo chào mừng trong game.',
    kwEn: ['discord', 'zalo', 'community', 'motd', 'notice'],
    kwVi: ['cong dong', 'thong bao', 'chao mung'],
    fbEn: [
      'Add verified HTTPS Discord or Zalo invite links.',
      'Write concise EN/VI MOTD notices shown on login.',
      'Save and verify links render without third-party clutter.',
    ],
    fbVi: [
      'Thêm liên kết mời Discord hoặc Zalo dùng HTTPS hợp lệ.',
      'Soạn thông báo chào mừng EN/VI ngắn gọn khi đăng nhập.',
      'Lưu lại và kiểm tra hiển thị sạch trên giao diện.',
    ],
  }),
  def({
    guideId: 'g09-multi-season-and-subservers',
    categoryId: 'branding-ui',
    order: 9,
    durationSeconds: 50,
    routes: ['/seasons', '/season-plan'],
    titleEn: 'Multi-Season & Sub-Servers',
    titleVi: 'Quản lý đa Season & sub-server',
    summaryEn: 'Manage S6.3, S9, Arena, and Classic 0.97d realms plus PK/Non-PK/VIP channels.',
    summaryVi: 'Quản lý các realm S6.3, S9, Arena, Classic 0.97d và các kênh PK/Non-PK/VIP.',
    kwEn: ['season', 'classic', 's9', 's6', 'sub-server', 'pk', 'vip'],
    kwVi: ['da season', 'phien ban', 'kenh'],
    fbEn: [
      'Open Seasons to view each active realm card.',
      'Configure PK, Non-PK, or VIP sub-server settings.',
      'Verify Classic 0.97d keeps its classic cap and rules.',
    ],
    fbVi: [
      'Mở mục Seasons để xem các realm đang hoạt động.',
      'Cấu hình các kênh PK, Non-PK hoặc VIP phù hợp.',
      'Kiểm tra Classic 0.97d giữ nguyên luật và giới hạn gốc.',
    ],
  }),
  def({
    guideId: 'g10-language-and-timezone',
    categoryId: 'branding-ui',
    order: 10,
    durationSeconds: 36,
    routes: ['/host-settings', '/timetable'],
    titleEn: 'EN/VI Language & Timezone',
    titleVi: 'Ngôn ngữ EN/VI & múi giờ',
    summaryEn: 'Set EN/VI defaults and align your server timezone with local event schedules.',
    summaryVi: 'Chọn ngôn ngữ mặc định EN/VI và đồng bộ múi giờ cho lịch sự kiện.',
    kwEn: ['language', 'english', 'vietnamese', 'timezone', 'clock'],
    kwVi: ['ngon ngu', 'tieng viet', 'mui gio', 'gio su kien'],
    fbEn: [
      'Open Host Settings and select your default language.',
      'Choose your local timezone so events fire on schedule.',
      'Confirm upcoming times on the Timetable page.',
    ],
    fbVi: [
      'Mở Cài đặt máy chủ và chọn ngôn ngữ mặc định.',
      'Chọn múi giờ địa phương để sự kiện chạy đúng giờ.',
      'Kiểm tra lại lịch mở trên trang Thời khóa biểu.',
    ],
  }),

  // Group 3 — EXP, Drops, Upgrading & Resets (11-15)
  def({
    guideId: 'g11-difficulty-presets',
    categoryId: 'rates-drops-resets',
    order: 11,
    durationSeconds: 42,
    routes: ['/finish-setup', '/host-settings'],
    titleEn: '1-Click Difficulty Presets',
    titleVi: 'Preset độ khó 1 chạm',
    summaryEn: 'Switch quickly between Easy, Medium, and Hard economy presets.',
    summaryVi: 'Chuyển nhanh giữa các gói độ khó Dễ, Vừa và Khó chỉ với 1 chạm.',
    kwEn: ['preset', 'easy', 'medium', 'hard', 'difficulty'],
    kwVi: ['do kho', 'de', 'vua', 'kho', 'nhanh'],
    fbEn: [
      'Open Host Settings and review the Difficulty Presets card.',
      'Compare EXP, drop, and reset summaries before applying.',
      'Apply the preset and confirm the live summary updates.',
    ],
    fbVi: [
      'Mở Cài đặt máy chủ và xem thẻ Preset độ khó.',
      'So sánh tóm tắt EXP, rơi đồ và reset trước khi áp dụng.',
      'Áp dụng preset và kiểm tra thông số hiển thị mới.',
    ],
  }),
  def({
    guideId: 'g12-exp-master-party-rates',
    categoryId: 'rates-drops-resets',
    order: 12,
    durationSeconds: 46,
    routes: ['/game-configuration', '/rates'],
    titleEn: 'EXP, Master EXP & Party Rates',
    titleVi: 'Tỉ lệ EXP, Master EXP & Party',
    summaryEn: 'Tune base EXP, Master EXP, party bonuses, and level scaling cleanly.',
    summaryVi: 'Điều chỉnh EXP cơ bản, Master EXP, thưởng tổ đội và hệ số theo cấp.',
    kwEn: ['exp', 'master exp', 'party', 'level', 'scaling'],
    kwVi: ['kinh nghiem', 'diem master', 'to doi'],
    fbEn: [
      'Open Rates under Game Configuration.',
      'Adjust base EXP, Master EXP, and party bonus multipliers.',
      'Save and verify the summary card reflects the new rates.',
    ],
    fbVi: [
      'Mở mục Tỉ lệ trong Cấu hình game.',
      'Chỉnh hệ số EXP cơ bản, Master EXP và thưởng tổ đội.',
      'Lưu lại và kiểm tra thẻ tóm tắt cập nhật đúng.',
    ],
  }),
  def({
    guideId: 'g13-drop-rates-zen-jewels',
    categoryId: 'rates-drops-resets',
    order: 13,
    durationSeconds: 50,
    routes: ['/game-configuration', '/drops'],
    titleEn: 'Drop Rates, Zen & Jewels',
    titleVi: 'Tỉ lệ rơi đồ, Zen & Ngọc',
    summaryEn: 'Balance Zen, Bless/Soul/Life/Chaos jewels, and Excellent/Luck/Skill/Socket drops.',
    summaryVi: 'Cân bằng Zen, ngọc Bless/Soul/Life/Chaos và tỉ lệ rơi đồ Exl/Luck/Skill/Socket.',
    kwEn: ['drop', 'zen', 'bless', 'soul', 'life', 'chaos', 'exl', 'socket'],
    kwVi: ['roi do', 'ngoc', 'tinh nang', 'may man'],
    fbEn: [
      'Navigate to Drops in the Admin Panel.',
      'Review Zen and jewel drop weights for each tier.',
      'Save changes and preview active drop entries.',
    ],
    fbVi: [
      'Mở mục Rơi đồ trong Admin Panel.',
      'Kiểm tra tỉ lệ rơi Zen và ngọc theo từng nhóm.',
      'Lưu thay đổi và xem trước danh sách đang hoạt động.',
    ],
  }),
  def({
    guideId: 'g14-jewel-upgrade-and-chaos',
    categoryId: 'rates-drops-resets',
    order: 14,
    durationSeconds: 48,
    routes: ['/chaos-machine', '/s6-events'],
    titleEn: 'Jewel Upgrading & Chaos Machine',
    titleVi: 'Đập ngọc & máy Chaos',
    summaryEn: 'Configure +1..+15 upgrade rates and Chaos mixes for Wings, Fenrir, and Dinorant.',
    summaryVi: 'Chỉnh tỉ lệ đập đồ +1..+15 và quay Chaos cho Cánh, Sói và Dinorant.',
    kwEn: ['upgrade', '+15', 'chaos machine', 'wings', 'fenrir', 'dinorant'],
    kwVi: ['dap ngoc', 'ep canh', 'quay do'],
    fbEn: [
      'Open Chaos Machine settings in Admin Panel.',
      'Adjust success percentages for +10..+15 and wing mixes.',
      'Save and confirm the rate preview matches your economy.',
    ],
    fbVi: [
      'Mở cài đặt Máy Chaos trong Admin Panel.',
      'Chỉnh tỉ lệ thành công cho mốc +10..+15 và ép cánh.',
      'Lưu lại và kiểm tra bản xem trước phù hợp cân bằng server.',
    ],
  }),
  def({
    guideId: 'g15-reset-and-grand-reset',
    categoryId: 'rates-drops-resets',
    order: 15,
    durationSeconds: 44,
    routes: ['/resets', '/game-configuration'],
    titleEn: 'Reset & Grand Reset Rules',
    titleVi: 'Luật Reset & Grand Reset',
    summaryEn: 'Set level requirements, Zen/jewel costs, bonus stat points, and keep/clear stats.',
    summaryVi: 'Thiết lập điều kiện cấp, phí Zen/ngọc, điểm thưởng và giữ/xóa điểm khi Reset.',
    kwEn: ['reset', 'grand reset', 'cost', 'points', 'keep stats'],
    kwVi: ['chuyen sinh', 'giu diem', 'phi reset'],
    fbEn: [
      'Open Resets in Game Configuration.',
      'Set required level, Zen/jewel cost, and bonus points.',
      'Toggle whether stats stay or reset after each cycle.',
    ],
    fbVi: [
      'Mở mục Reset trong Cấu hình game.',
      'Thiết lập cấp yêu cầu, phí Zen/ngọc và điểm cộng thưởng.',
      'Chọn giữ lại hay đặt lại điểm sau mỗi lần chuyển sinh.',
    ],
  }),

  // Group 4 — Starter Kits, Shops, Cash Shop & Items (16-20)
  def({
    guideId: 'g16-starter-kits',
    categoryId: 'shops-cashshop-items',
    order: 16,
    durationSeconds: 42,
    routes: ['/onboarding', '/starter-kit'],
    titleEn: 'Starter Kits',
    titleVi: 'Quà tân thủ & trang bị khởi đầu',
    summaryEn: 'Configure welcome gear, weapons, Zen, and starting stats for new characters.',
    summaryVi: 'Thiết lập đồ khởi đầu, vũ khí, Zen và chỉ số ban đầu cho nhân vật mới.',
    kwEn: ['starter', 'newborn', 'welcome', 'kit', 'zen'],
    kwVi: ['tan thu', 'qua khoi dau', 'trang bi dau'],
    fbEn: [
      'Open Starter Kit settings under Onboarding.',
      'Pick starting weapons, armor, Zen, and bonus points.',
      'Save changes so newly created characters receive the kit.',
    ],
    fbVi: [
      'Mở cài đặt Quà tân thủ trong mục Onboarding.',
      'Chọn vũ khí, giáp, Zen và điểm khởi đầu cho từng hệ phái.',
      'Lưu thay đổi để nhân vật tạo mới nhận ngay quà.',
    ],
  }),
  def({
    guideId: 'g17-merchant-shops-hot-reload',
    categoryId: 'shops-cashshop-items',
    order: 17,
    durationSeconds: 56,
    routes: ['/merchants', '/items'],
    titleEn: 'Merchant Shops & Hot-Reload',
    titleVi: 'Cửa hàng NPC & ngọc skill Elf',
    summaryEn: 'Add items including Elf skill Orbs (Group 12), prevent slot overlaps, and Hot-Reload.',
    summaryVi: 'Thêm vật phẩm như ngọc skill Elf (nhóm 12), tránh đè slot và áp dụng ngay.',
    kwEn: ['shop', 'npc', 'merchant', 'orb', 'group 12', 'slot', 'overlap', 'reload'],
    kwVi: ['cua hang', 'them do', 'de slot', 'ap dung ngay'],
    fbEn: [
      'Open Merchants and select an NPC shop.',
      'Add an item or Elf Orb (Group 12) into an open grid slot.',
      'Apply Hot-Reload so the shop updates without restarting.',
    ],
    fbVi: [
      'Mở mục Cửa hàng NPC và chọn shop cần sửa.',
      'Thêm vật phẩm hoặc ngọc skill Elf (nhóm 12) vào ô trống.',
      'Nhấn Áp dụng ngay để cập nhật mà không cần khởi động lại.',
    ],
  }),
  def({
    guideId: 'g18-cash-shop-and-pricing',
    categoryId: 'shops-cashshop-items',
    order: 18,
    durationSeconds: 52,
    routes: ['/cash-shop', '/x-shop'],
    titleEn: 'Cash Shop (X-Shop) & Pricing',
    titleVi: 'Cash Shop & giá WCoin',
    summaryEn: 'Configure WCoinC/WCoinP/Goblin Points products and fix not-for-sale errors.',
    summaryVi: 'Quản lý sản phẩm WCoinC/WCoinP/Goblin Points và xử lý lỗi không đang bán.',
    kwEn: ['cash shop', 'x-shop', 'wcoin', 'goblin', 'not for sale', 'price'],
    kwVi: ['shop x', 'dinh gia', 'khong ban'],
    fbEn: [
      'Open Cash Shop in the Admin Panel.',
      'Verify each product is enabled with a valid coin price.',
      'Confirm changes apply before testing purchase in-game.',
    ],
    fbVi: [
      'Mở mục Cash Shop trong Admin Panel.',
      'Kiểm tra từng vật phẩm đã bật bán và có giá coin hợp lệ.',
      'Lưu và thử mua lại trong game để xác nhận.',
    ],
  }),
  def({
    guideId: 'g19-accounts-coins-grant-unstuck',
    categoryId: 'shops-cashshop-items',
    order: 19,
    durationSeconds: 48,
    routes: ['/accounts', '/characters', '/bank-top-ups'],
    titleEn: 'Accounts, Coins, Grant & Unstuck',
    titleVi: 'Tài khoản, nạp Coin, phát đồ & kẹt nhân vật',
    summaryEn: 'Manage player balances, grant items directly, and unstuck characters safely.',
    summaryVi: 'Quản lý số dư Coin, phát vật phẩm trực tiếp và gỡ kẹt nhân vật an toàn.',
    kwEn: ['account', 'top-up', 'grant item', 'unstuck', 'coin'],
    kwVi: ['tai khoan', 'nap coin', 'phat do', 'go ket'],
    fbEn: [
      'Search for the player account or character name.',
      'Adjust coin balance or send an item with audit note.',
      'Use Unstuck to move a character safely back to town.',
    ],
    fbVi: [
      'Tìm theo tên tài khoản hoặc tên nhân vật.',
      'Cộng/trừ Coin hoặc phát đồ kèm ghi chú nhật ký.',
      'Dùng nút Gỡ kẹt để đưa nhân vật về thành an toàn.',
    ],
  }),
  def({
    guideId: 'g20-hd-visuals-transmog-dropguide',
    categoryId: 'shops-cashshop-items',
    order: 20,
    durationSeconds: 46,
    routes: ['/website-appearance', '/armory', '/drops'],
    titleEn: 'HD Visuals, Transmog & Drop Guide',
    titleVi: 'Đồ họa HD, Transmog & +15 trong suốt',
    summaryEn: 'Configure +7..+15 glow, cosmetic transmog, Classic +15 alpha, and live Drop Guide.',
    summaryVi: 'Bật/tắt hiệu ứng +7..+15, Transmog thời trang, +15 trong suốt và tra cứu rơi đồ.',
    kwEn: ['hd', 'glow', '+15', 'transparent', 'transmog', 'drop guide'],
    kwVi: ['do hoa', 'trong suot', 'thoi trang', 'tra roi do'],
    fbEn: [
      'Review HD Visuals and +15 effect defaults.',
      'Confirm Transmog preserves real item stats.',
      'Check the live Drop Guide shows active server entries.',
    ],
    fbVi: [
      'Xem thiết lập mặc định cho đồ họa HD và hiệu ứng +15.',
      'Đảm bảo Transmog giữ nguyên chỉ số gốc của trang bị.',
      'Kiểm tra bảng tra cứu rơi đồ hiển thị dữ liệu thật từ server.',
    ],
  }),

  // Group 5 — Bots, AutoPlay, Events & Bosses (21-25)
  def({
    guideId: 'g21-ai-player-bots',
    categoryId: 'bots-events-bosses',
    order: 21,
    durationSeconds: 48,
    routes: ['/bots', '/players'],
    titleEn: 'AI Player Bots',
    titleVi: 'Bot AI (preset, đồ, Anti-KS)',
    summaryEn: 'Spawn and tune AI bots with presets, gear, map coordinates, and Anti-KS rules.',
    summaryVi: 'Thiết lập Bot AI theo preset, trang bị, tọa độ bãi train và nhường bãi Anti-KS.',
    kwEn: ['bot', 'ai', 'preset', 'gear', 'anti-ks', 'coords'],
    kwVi: ['bot nguoi choi', 'toa do', 'nhuong bai'],
    fbEn: [
      'Open Bots to pick a class preset and gear tier.',
      'Assign hunting map coordinates and enable Anti-KS.',
      'Verify online bots appear in the Players monitor.',
    ],
    fbVi: [
      'Mở mục Bot để chọn preset hệ phái và cấp trang bị.',
      'Gán tọa độ bãi train và bật chế độ nhường bãi Anti-KS.',
      'Kiểm tra bot đang hoạt động trong danh sách Người chơi.',
    ],
  }),
  def({
    guideId: 'g22-autoplay-loot-offstore',
    categoryId: 'bots-events-bosses',
    order: 22,
    durationSeconds: 46,
    routes: ['/ultimate-autoplay', '/off-store'],
    titleEn: 'AutoPlay, Loot Filter & Off-Store',
    titleVi: 'AutoPlay, lọc nhặt đồ & Off-Store',
    summaryEn: 'Control per-feature AutoPlay policy, smart loot filters, and offline store rules.',
    summaryVi: 'Quản lý chính sách AutoPlay, bộ lọc nhặt đồ thông minh và treo bán Off-Store.',
    kwEn: ['autoplay', 'loot filter', 'off-store', 'off-attack'],
    kwVi: ['tu dong choi', 'loc do', 'treo ban'],
    fbEn: [
      'Open Ultimate AutoPlay settings in Admin Panel.',
      'Assign Free, VIP, or Disabled per automation feature.',
      'Configure Off-Store limits and remember Classic stays OFF.',
    ],
    fbVi: [
      'Mở cài đặt AutoPlay trong Admin Panel.',
      'Phân mức Miễn phí, VIP hoặc Tắt cho từng tính năng tự động.',
      'Thiết lập giới hạn Off-Store và lưu ý Classic luôn khóa TẮT.',
    ],
  }),
  def({
    guideId: 'g23-classic-events-schedule',
    categoryId: 'bots-events-bosses',
    order: 23,
    durationSeconds: 48,
    routes: ['/s6-events', '/timetable'],
    titleEn: 'Classic Event Schedules & Rewards',
    titleVi: 'Lịch & thưởng sự kiện (BC, DS, CC, IT)',
    summaryEn: 'Schedule Blood Castle, Devil Square, Chaos Castle, Illusion Temple, and Golden Invasion.',
    summaryVi: 'Lên lịch và chỉnh thưởng Blood Castle, Devil Square, Chaos Castle, IT và Rồng Vàng.',
    kwEn: ['blood castle', 'devil square', 'chaos castle', 'illusion', 'golden'],
    kwVi: ['su kien', 'lich', 'rong vang'],
    fbEn: [
      'Open Timetable to inspect recurring event windows.',
      'Adjust entry times and reward tiers in S6 Events.',
      'Save and verify countdowns align with your timezone.',
    ],
    fbVi: [
      'Mở Thời khóa biểu để xem lịch sự kiện định kỳ.',
      'Chỉnh giờ mở cửa và phần thưởng tại mục Sự kiện.',
      'Lưu lại và kiểm tra đồng hồ đếm ngược đúng múi giờ.',
    ],
  }),
  def({
    guideId: 'g24-world-bosses',
    categoryId: 'bots-events-bosses',
    order: 24,
    durationSeconds: 50,
    routes: ['/s9-events', '/bosses', '/monsters'],
    titleEn: 'World Bosses & Drop Tables',
    titleVi: 'Boss thế giới & bảng rơi',
    summaryEn: 'Tune Kundun, Selupan, Erohim, and Medusa respawn timers, HP/damage, and drops.',
    summaryVi: 'Chỉnh thời gian hồi sinh, HP/sát thương và bảng rơi của Kundun, Selupan, Erohim, Medusa.',
    kwEn: ['boss', 'kundun', 'selupan', 'erohim', 'medusa', 'timer', 'hp'],
    kwVi: ['boss the gioi', 'hoi sinh', 'roi do'],
    fbEn: [
      'Open Bosses to pick a World Boss profile.',
      'Set respawn timer, HP/damage multipliers, and announcements.',
      'Verify linked drop table rewards match server balance.',
    ],
    fbVi: [
      'Mở mục Boss để chọn Boss thế giới cần chỉnh.',
      'Thiết lập thời gian hồi sinh, hệ số HP/sát thương và thông báo.',
      'Kiểm tra bảng rơi đồ gắn kèm đúng cân bằng server.',
    ],
  }),
  def({
    guideId: 'g25-engagement-and-cross-host',
    categoryId: 'bots-events-bosses',
    order: 25,
    durationSeconds: 50,
    routes: ['/engagement', '/cross-host-arena'],
    titleEn: 'Engagement Suite & Cross-Host Arena',
    titleVi: 'Nhiệm vụ ngày, BXH tuần & Liên-Server',
    summaryEn: 'Manage Free Pass, Daily Quests, Weekly Rankings, and opt-in Cross-Host Arena.',
    summaryVi: 'Quản lý Battle Pass miễn phí, nhiệm vụ ngày, BXH tuần và Đấu trường Liên-Server.',
    kwEn: ['daily quest', 'battle pass', 'weekly', 'ranking', 'cross-host', 'arena'],
    kwVi: ['nhiem vu ngay', 'bang xep hang', 'lien server'],
    fbEn: [
      'Open Engagement to toggle Daily Quests and Free Pass.',
      'Review Weekly Ranking reset times and cosmetic rewards.',
      'Keep Cross-Host Arena disabled unless you explicitly opt in.',
    ],
    fbVi: [
      'Mở mục Tương tác để bật/tắt Nhiệm vụ ngày và Battle Pass.',
      'Kiểm tra giờ tổng kết BXH tuần và phần thưởng hiển thị.',
      'Giữ Đấu trường Liên-Server TẮT nếu bạn chưa chủ động tham gia.',
    ],
  }),

  // Group 6 — Guilds, Security, Backup & Troubleshooting (26-30)
  def({
    guideId: 'g26-guilds-siege-pvp',
    categoryId: 'guilds-security-backup',
    order: 26,
    durationSeconds: 48,
    routes: ['/guilds', '/castle-siege', '/arena-settings'],
    titleEn: 'Guilds, Castle Siege & PvP Rules',
    titleVi: 'Guild, Công Thành Chiến & luật PK theo map',
    summaryEn: 'Configure guild alliances, Castle Siege schedule, and per-map PvP/PK rules.',
    summaryVi: 'Cấu hình liên minh Guild, lịch Công Thành Chiến và luật PK theo từng bản đồ.',
    kwEn: ['guild', 'alliance', 'castle siege', 'pvp', 'pk'],
    kwVi: ['bang hoi', 'cong thanh', 'luat pk'],
    fbEn: [
      'Open Guilds or Castle Siege in the Admin Panel.',
      'Confirm registration and battle schedule windows.',
      'Tune per-map PvP/PK rules inside Arena Settings.',
    ],
    fbVi: [
      'Mở mục Guild hoặc Công Thành Chiến trong Admin Panel.',
      'Kiểm tra khung giờ đăng ký và thời gian diễn ra trận đánh.',
      'Điều chỉnh luật PvP/PK từng bản đồ trong Cài đặt Arena.',
    ],
  }),
  def({
    guideId: 'g27-anticheat-limits-bans-logs',
    categoryId: 'guilds-security-backup',
    order: 27,
    durationSeconds: 50,
    routes: ['/anti-cheat', '/activity-log', '/banned-words'],
    titleEn: 'Anti-Cheat, Bans & Trade Logs',
    titleVi: 'Chống hack, giới hạn & log giao dịch',
    summaryEn: 'Review anti-cheat limits, ban/mute controls, banned words, and trade/dupe logs.',
    summaryVi: 'Quản lý chống gian lận, giới hạn IP/tài khoản, khóa acc, từ cấm và log giao dịch.',
    kwEn: ['anti-cheat', 'ban', 'mute', 'limit', 'dupe', 'trade log'],
    kwVi: ['chong gian lan', 'khoa acc', 'nhat ky'],
    fbEn: [
      'Open Anti-Cheat to review account and IP connection limits.',
      'Use Activity Log to audit suspicious trades or drops.',
      'Apply temporary mute or ban actions with clear notes.',
    ],
    fbVi: [
      'Mở Chống gian lận để xem giới hạn kết nối IP/tài khoản.',
      'Dùng Nhật ký hoạt động để kiểm tra giao dịch bất thường.',
      'Áp dụng khóa chat hoặc khóa tài khoản kèm ghi chú rõ ràng.',
    ],
  }),
  def({
    guideId: 'g28-undo-restore-backups',
    categoryId: 'guilds-security-backup',
    order: 28,
    durationSeconds: 52,
    routes: ['/setup', '/maintenance-tools', '/backups'],
    titleEn: 'Undo, Restore & .hnmo Backups',
    titleVi: 'Hoàn tác, sao lưu .hnmo & chuyển máy',
    summaryEn: 'Create verified .hnmo backups, undo recent edits, and migrate to a new PC.',
    summaryVi: 'Tạo bản sao lưu .hnmo đã kiểm chứng, hoàn tác thay đổi và chuyển sang máy mới.',
    kwEn: ['backup', 'restore', 'undo', 'hnmo', 'migrate', 'new pc'],
    kwVi: ['sao luu', 'khoi phuc', 'hoan tac', 'chuyen may'],
    fbEn: [
      'Open Backups under Maintenance Tools.',
      'Create a verified .hnmo snapshot before major changes.',
      'Use Restore or Undo to roll back safely at any time.',
    ],
    fbVi: [
      'Mở mục Sao lưu trong Công cụ bảo trì.',
      'Tạo bản sao lưu .hnmo đã kiểm chứng trước khi sửa lớn.',
      'Dùng Khôi phục hoặc Hoàn tác để quay lại an toàn bất cứ lúc nào.',
    ],
  }),
  def({
    guideId: 'g29-one-click-safe-auto-update',
    categoryId: 'guilds-security-backup',
    order: 29,
    durationSeconds: 44,
    routes: ['/updates', '/hnmo-update'],
    titleEn: '1-Click Safe Auto-Update',
    titleVi: 'Cập nhật 1 chạm an toàn',
    summaryEn: 'Update HNMO Server with automatic backup and zero data loss.',
    summaryVi: 'Cập nhật HNMO Server kèm sao lưu tự động, không mất dữ liệu.',
    kwEn: ['update', 'upgrade', 'rollback', 'safe', 'version'],
    kwVi: ['cap nhat', 'nang cap', 'khong mat du lieu'],
    fbEn: [
      'Open Updates to check the latest verified version.',
      'Click Update to back up data and apply safely.',
      'Verify server health and version badge after restart.',
    ],
    fbVi: [
      'Mở mục Cập nhật để kiểm tra phiên bản mới nhất.',
      'Bấm Cập nhật để tự động sao lưu và nâng cấp an toàn.',
      'Kiểm tra trạng thái server sau khi khởi động lại.',
    ],
  }),
  def({
    guideId: 'g30-top-5-quick-fixes',
    categoryId: 'guilds-security-backup',
    order: 30,
    durationSeconds: 58,
    routes: ['/crash-watch', '/video-guides', '/setup'],
    titleEn: 'Top 5 Quick Fixes',
    titleVi: '5 lỗi nhanh thường gặp',
    summaryEn: 'Fix no-data, same-folder collision, network share paths, blocked cookies, and office GPUs.',
    summaryVi: 'Khắc phục lỗi thiếu dữ liệu, trùng thư mục, đường dẫn mạng, chặn cookie và GPU văn phòng.',
    kwEn: ['fix', 'no data', 'collision', 'unc', 'cookie', 'office gpu', 'black screen'],
    kwVi: ['sua loi', 'khong co du lieu', 'trung thu muc', 'chan cookie'],
    fbEn: [
      'Keep HNMO Server and Client in separate local writable folders.',
      'Avoid network share paths when launching the server.',
      'Check cookies and Office PC GPU compatibility for browser issues.',
    ],
    fbVi: [
      'Đặt HNMO Server và Client ở hai thư mục cục bộ riêng có quyền ghi.',
      'Tránh chạy server từ đường dẫn chia sẻ mạng.',
      'Kiểm tra cookie và bật chế độ GPU văn phòng khi trình duyệt lỗi.',
    ],
  }),
]);

export function resolveScenarioSelection(selector, scenarios = GUIDE_SCENARIOS) {
  const value = String(selector ?? 'all').trim();
  if (!value || value === 'all') {
    return [...scenarios];
  }
  if (value.startsWith('group:')) {
    const categoryId = value.slice('group:'.length).trim();
    const matched = scenarios.filter((s) => s.categoryId === categoryId);
    if (matched.length === 0) {
      throw new Error(`No scenarios found for category group '${categoryId}'.`);
    }
    return matched;
  }
  const single = scenarios.find((s) => s.guideId === value);
  if (!single) {
    throw new Error(`Unknown guideId '${value}'.`);
  }
  return [single];
}

export function validateScenarioRegistry(scenarios = GUIDE_SCENARIOS, categories = GUIDE_CATEGORIES) {
  const errors = [];
  if (categories.length !== 6) {
    errors.push(`Expected 6 categories, found ${categories.length}.`);
  }
  if (scenarios.length !== 30) {
    errors.push(`Expected 30 scenarios, found ${scenarios.length}.`);
  }

  const categoryIds = new Set(categories.map((c) => c.categoryId));
  const countsByCategory = new Map();
  const seenIds = new Set();
  const seenOrders = new Set();

  for (const s of scenarios) {
    if (seenIds.has(s.guideId)) errors.push(`Duplicate guideId: ${s.guideId}`);
    seenIds.add(s.guideId);

    if (seenOrders.has(s.order)) errors.push(`Duplicate order: ${s.order}`);
    seenOrders.add(s.order);

    if (!categoryIds.has(s.categoryId)) errors.push(`Invalid categoryId '${s.categoryId}' on ${s.guideId}`);
    countsByCategory.set(s.categoryId, (countsByCategory.get(s.categoryId) ?? 0) + 1);

    if (s.durationSeconds < 30 || s.durationSeconds > 60) {
      errors.push(`${s.guideId} durationSeconds=${s.durationSeconds} outside target 30..60s.`);
    }

    for (const lang of ['en', 'vi']) {
      if (!s.title?.[lang]) errors.push(`${s.guideId} missing title.${lang}`);
      if (!s.summary?.[lang]) errors.push(`${s.guideId} missing summary.${lang}`);
      if (!Array.isArray(s.keywords?.[lang]) || s.keywords[lang].length === 0) {
        errors.push(`${s.guideId} missing keywords.${lang}`);
      }
      if (!Array.isArray(s.fallbackSteps?.[lang]) || s.fallbackSteps[lang].length < 2) {
        errors.push(`${s.guideId} needs >= 2 fallbackSteps.${lang}`);
      }
      if (!Array.isArray(s.steps?.[lang]) || s.steps[lang].length === 0) {
        errors.push(`${s.guideId} missing steps.${lang}`);
      } else {
        const totalMs = s.steps[lang].reduce((acc, st) => acc + st.durationMs, 0);
        if (totalMs !== s.durationSeconds * 1000) {
          errors.push(`${s.guideId} steps.${lang} totalMs=${totalMs} != ${s.durationSeconds * 1000}`);
        }
      }
    }
  }

  for (const cat of categories) {
    const count = countsByCategory.get(cat.categoryId) ?? 0;
    if (count !== 5) {
      errors.push(`Category '${cat.categoryId}' has ${count} clips (expected 5).`);
    }
  }

  return errors;
}

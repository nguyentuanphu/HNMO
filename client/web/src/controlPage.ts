import { claimHostFromHash } from './hostClaim.js';

claimHostFromHash();

type Locale = 'en' | 'vi';

interface ControlStatus {
  database?: boolean;
  gameServer?: boolean;
  gameServerDownReason?: string;
  webGame?: boolean;
  adminPanel?: boolean;
  realmStatuses?: RealmStatusEntry[];
  gameUrl?: string;
  adminUrl?: string;
  tailscaleUrl?: string;
  tailscaleQrSvg?: string;
  websiteAdminPath?: string;
  autoStartEnabled?: boolean;
  serviceInstalled?: boolean;
  disk?: {
    driveRoot: string;
    freeDriveBytes: number;
    totalDriveBytes: number;
    saveBytes: number;
    logsBytes: number;
    backupsBytes: number;
    databaseBytes: number;
    isLowDisk: boolean;
    lowDiskWarningMb: number;
  };
  lastAutoBackupSydney?: string;
  lastVacuumSydney?: string;
  maintenanceSettings?: {
    maxLogDays: number;
    maxLogTotalMb: number;
    dbLogRetentionDays: number;
    lowDiskWarningMb: number;
    backupKeepDaily: number;
    backupKeepWeekly: number;
    backupKeepMonthly: number;
    vacuumIntervalHours: number;
    autoRestartOnCrash?: boolean;
    maxCrashRestartsPerHour?: number;
    crashRestartDelaySeconds?: number;
  };
  crashWatch?: {
    unacknowledgedCount: number;
    incidents?: CrashIncident[];
  };
  backups?: Array<{ fileName: string; createdSydney: string; sizeBytes: number; databases?: string[] | null }>;
  backupTotalBytes?: number;
  restoreSnapshots?: Array<{ id: string; createdSydney: string; backupFileName?: string; hasSaveFiles?: boolean; databases?: string[]; canRollback?: boolean; state?: string }>;
}

interface RealmStatusEntry {
  season: string;
  name?: string;
  state: string;
  enabled?: boolean;
  elapsedSeconds?: number;
  firstStartNote?: boolean;
  downReason?: string;
  lastError?: string;
}

interface ControlOperationResult {
  operationId?: string;
  action?: string;
  season?: string | null;
  state?: string;
  ok?: boolean;
  error?: string | null;
}

interface CrashIncident {
  exitCode: number;
  delaySeconds: number;
  occurredAtSydney: string;
  autoRestarted?: boolean;
  acknowledged?: boolean;
  summaryEn?: string;
  summaryVi?: string;
}

interface HostUpdateStatus {
  banner?: boolean;
  latest?: string;
  current?: string;
  scheduledLocal?: string;
  timeZone?: string;
  deadlineLocal?: string;
  lastError?: string;
  attempts?: number;
  phase?: string;
}

interface TunnelStatus {
  installed?: boolean;
  running?: boolean;
  mode?: string;
  publicUrl?: string;
  error?: string;
}

const i18n: Record<Locale, Record<string, string>> = {
  en: {
    title: 'HNMO Control',
    helpTitle: 'How to use this page',
    helpBody: 'This local control page manages the database, game server, web game, backups, auto-start, and updates. It is only reachable from this computer.',
    wizardTitle: 'First-start setup wizard',
    wizardHint: 'After starting HNMO, create the host account on this page (it appears when the database is ready). The website connection (player registration and login) is made together with the account. Only if this page says it was not made: open the admin panel, API keys, create an Operator + CashShop key and paste it in the Website connection card on this page.',
    gameNameLabel: 'Game name',
    pubAddrLabel: 'Public address',
    langLabel: 'Language',
    wizSaveStart: 'Save and start HNMO',
    statusTitle: 'Services & Actions',
    svcDb: 'Database',
    svcServer: 'Game server',
    svcClassic: 'Classic Windows client (open firewall port)',
    svcWeb: 'Web game',
    svcAdmin: 'Admin panel',
    adminPathLabel: 'Admin panel through the website (keep it secret):',
    btnStart: 'Start',
    btnStop: 'Stop',
    btnRestart: 'Restart',
    btnOpenGame: 'Open game',
    btnOpenAdmin: 'Open admin panel',
    systemTitle: 'Startup & Service (VPS)',
    backupTitle: 'Backup & Restore (Sydney time)',
    backupPrivate: "Backups hold secrets: the admin panel's keys, the admin sign-in codes, the e-mail password and the payment test keys. Keep backup files private and don't share or upload them anywhere public.",
    restoreIdTitle: 'This backup comes from another HNMO folder',
    restoreIdLegend: 'Which server identity should this folder use? Choose one each time.',
    restoreIdTake: "Move the server here: use the backup's identity",
    restoreIdTakeHelp: "This folder becomes the old server: the HNMO hub and the licence's folder limit count it as the same server, wherever this folder is. Choose this when you move the server here. If the old folder runs too, both count as one server.",
    restoreIdKeep: "Keep this folder's own identity",
    restoreIdKeepHelp: 'Only the data comes over. This folder keeps its own identity and hub records and stays a different server from the old one. Choose this when the old folder keeps running.',
    restoreIdCancel: 'Cancel',
    restoreIdConfirm: 'Restore',
    diskTitle: 'Disk Usage & Database Maintenance',
    btnVacuum: 'Run PostgreSQL VACUUM ANALYZE',
    retentionTitle: 'Log & Backup Retention Settings',
    lblMaxLogDays: 'Log retention (days)',
    lblMaxLogMb: 'Max logs folder (MB)',
    lblDbDays: 'DB log retention (days)',
    lblLowDiskMb: 'Low disk warning (MB)',
    lblKeepDaily: 'Daily backups kept',
    lblKeepWeekly: 'Weekly backups kept',
    lblKeepMonthly: 'Monthly backups kept',
    lblVacuumHours: 'Vacuum interval (hours)',
    btnSaveMaint: 'Save retention settings',
    btnBackup: 'Backup now',
    colFile: 'File',
    colTime: 'Created (Sydney)',
    colSize: 'Size',
    updatesTitle: 'Updates',
    btnCheckUpdates: 'Check for updates',
    clientUpdateTitle: 'Desktop client updates',
    clientUpdateHint: 'Place files to distribute inside the folder below, then publish a manifest for your host-branded launcher.',
    lblClientVersion: 'Version',
    lblClientMinVersion: 'Min version',
    lblClientBrand: 'Brand name',
    lblClientForce: 'Force update (block older versions)',
    btnPublishClientUpdate: 'Publish client update',
    tailscaleTitle: 'Play on iPhone / Tailscale',
    tailscaleHint: 'Open this link on your iPhone (with Tailscale connected) or scan the QR code:',
    btnCopyTailscale: 'Copy link',
    tunnelTitle: 'Public Web Link (Cloudflare Tunnel)',
    tunnelHint: 'Expose your Web Portal + /relay over HTTPS without forwarding router ports (requires cloudflared).',
    tunnelModeLabel: 'Tunnel mode',
    tunnelModeQuick: 'Quick Tunnel (free temporary trycloudflare.com URL)',
    tunnelModeNamed: 'Named Tunnel (Cloudflare Tunnel token)',
    tunnelTokenLabel: 'Tunnel token',
    tunnelUrlLabel: 'Public domain (optional)',
    btnTunnelStart: 'Start Tunnel',
    btnTunnelStop: 'Stop Tunnel',
    btnCopyTunnel: 'Copy URL',
    logsTitle: 'Logs (View / Search / Download)',
    btnSearchLogs: 'Search',
    btnDownloadLog: 'Download',
    btnAckCrash: 'Dismiss notice',
    lblAutoRestartCrash: 'Auto-restart on crash',
    lblMaxRestartsHour: 'Max crash restarts/hour',
    lblCrashDelay: 'Crash restart delay (sec)',
    crashHistoryTitle: 'Recent Crash Watch Incidents (Sydney time)',
    colExit: 'Exit',
    colSummary: 'Summary',
  },
  vi: {
    btnAckCrash: 'Đã xem cảnh báo',
    lblAutoRestartCrash: 'Tự khởi động lại khi sập',
    lblMaxRestartsHour: 'Số lần khởi động lại/giờ',
    lblCrashDelay: 'Độ trễ khởi động lại (giây)',
    crashHistoryTitle: 'Lịch sử Sự cố Máy chủ gần đây (giờ Sydney)',
    colExit: 'Mã',
    colSummary: 'Chi tiết',
    title: 'Bảng điều khiển HNMO',
    helpTitle: 'Cách sử dụng trang này',
    helpBody: 'Trang điều khiển cục bộ này quản lý cơ sở dữ liệu, máy chủ trò chơi, trò chơi web, sao lưu, tự khởi động và cập nhật. Chỉ truy cập được từ máy tính này.',
    wizardTitle: 'Trình hướng dẫn cài đặt lần đầu',
    wizardHint: 'Sau khi khởi động HNMO, tạo tài khoản chủ máy chủ ngay trên trang này (hiện khi cơ sở dữ liệu sẵn sàng). Kết nối cho trang web (đăng ký và đăng nhập của người chơi) được tạo cùng lúc với tài khoản. Chỉ khi trang này báo chưa tạo được: mở trang quản trị, mục API keys, tạo khóa Administrator rồi dán vào thẻ Kết nối trang web ngay trên trang này.',
    gameNameLabel: 'Tên trò chơi',
    pubAddrLabel: 'Địa chỉ công khai',
    langLabel: 'Ngôn ngữ',
    wizSaveStart: 'Lưu và khởi động HNMO',
    statusTitle: 'Dịch vụ & Thao tác',
    svcDb: 'Cơ sở dữ liệu',
    svcServer: 'Máy chủ game',
    svcClassic: 'Client Windows cổ điển (mở cổng tường lửa)',
    svcWeb: 'Trò chơi web',
    svcAdmin: 'Trang quản trị',
    adminPathLabel: 'Trang quản trị qua website (giữ bí mật):',
    btnStart: 'Khởi động',
    btnStop: 'Dừng',
    btnRestart: 'Khởi động lại',
    btnOpenGame: 'Mở trò chơi',
    btnOpenAdmin: 'Mở trang quản trị',
    systemTitle: 'Khởi động & Dịch vụ (VPS)',
    backupTitle: 'Sao lưu & Khôi phục (giờ Sydney)',
    backupPrivate: 'Bản sao lưu chứa dữ liệu bí mật: khoá của trang quản trị, mã đăng nhập của quản trị viên, mật khẩu e-mail và khoá thanh toán thử. Hãy giữ kín các tệp sao lưu, không chia sẻ hay tải chúng lên nơi công khai.',
    restoreIdTitle: 'Bản sao lưu này đến từ một thư mục HNMO khác',
    restoreIdLegend: 'Thư mục này dùng danh tính máy chủ nào? Mỗi lần khôi phục đều phải chọn.',
    restoreIdTake: 'Chuyển máy chủ về đây: dùng danh tính của bản sao lưu',
    restoreIdTakeHelp: 'Thư mục này trở thành máy chủ cũ: trung tâm HNMO và giới hạn thư mục của giấy phép tính đây là cùng một máy chủ, dù thư mục nằm ở đâu. Chọn khi bạn chuyển máy chủ về đây. Nếu thư mục cũ vẫn chạy, cả hai được tính là một máy chủ.',
    restoreIdKeep: 'Giữ danh tính riêng của thư mục này',
    restoreIdKeepHelp: 'Chỉ chép dữ liệu sang. Thư mục này giữ danh tính và hồ sơ trung tâm của riêng nó, vẫn là một máy chủ khác với thư mục cũ. Chọn khi thư mục cũ vẫn tiếp tục chạy.',
    restoreIdCancel: 'Huỷ',
    restoreIdConfirm: 'Khôi phục',
    diskTitle: 'Dung lượng ổ đĩa & Bảo trì CSDL',
    btnVacuum: 'Chạy PostgreSQL VACUUM ANALYZE',
    retentionTitle: 'Cài đặt Lưu trữ Nhật ký & Sao lưu',
    lblMaxLogDays: 'Giữ nhật ký (ngày)',
    lblMaxLogMb: 'Giới hạn thư mục log (MB)',
    lblDbDays: 'Giữ log chat/audit CSDL (ngày)',
    lblLowDiskMb: 'Cảnh báo đầy đĩa (MB)',
    lblKeepDaily: 'Số bản sao lưu hằng ngày',
    lblKeepWeekly: 'Số bản sao lưu hằng tuần',
    lblKeepMonthly: 'Số bản sao lưu hằng tháng',
    lblVacuumHours: 'Chu kỳ Vacuum (giờ)',
    btnSaveMaint: 'Lưu cài đặt lưu trữ',
    btnBackup: 'Sao lưu ngay',
    colFile: 'Tệp',
    colTime: 'Thời gian (Sydney)',
    colSize: 'Dung lượng',
    updatesTitle: 'Cập nhật',
    btnCheckUpdates: 'Kiểm tra cập nhật',
    clientUpdateTitle: 'Cập nhật client máy tính',
    clientUpdateHint: 'Đặt tệp cần phát hành vào thư mục bên dưới, rồi phát hành manifest cho launcher riêng của máy chủ.',
    lblClientVersion: 'Phiên bản',
    lblClientMinVersion: 'Phiên bản tối thiểu',
    lblClientBrand: 'Tên thương hiệu',
    lblClientForce: 'Bắt buộc cập nhật (chặn bản cũ)',
    btnPublishClientUpdate: 'Phát hành bản cập nhật client',
    tailscaleTitle: 'Chơi trên iPhone / Tailscale',
    tailscaleHint: 'Mở liên kết này trên iPhone (đã bật Tailscale) hoặc quét mã QR:',
    btnCopyTailscale: 'Sao chép liên kết',
    tunnelTitle: 'Liên kết Web công khai (Cloudflare Tunnel)',
    tunnelHint: 'Mở Web Portal + /relay qua HTTPS không cần mở cổng router (cần cloudflared).',
    tunnelModeLabel: 'Chế độ Tunnel',
    tunnelModeQuick: 'Quick Tunnel (tạo URL trycloudflare.com miễn phí)',
    tunnelModeNamed: 'Named Tunnel (token Cloudflare Tunnel)',
    tunnelTokenLabel: 'Tunnel token',
    tunnelUrlLabel: 'Tên miền công khai (tùy chọn)',
    btnTunnelStart: 'Bật Tunnel',
    btnTunnelStop: 'Tắt Tunnel',
    btnCopyTunnel: 'Sao chép URL',
    logsTitle: 'Nhật ký (Xem / Tìm / Tải xuống)',
    btnSearchLogs: 'Tìm kiếm',
    btnDownloadLog: 'Tải xuống',
  },
};

const consoleCopy: Record<Locale, string[]> = {
  en: ['Apply update', 'Stop launcher', 'Check ports', 'Continue? Players may be disconnected.', 'Listening', 'Free'],
  vi: ['Cài bản cập nhật', 'Dừng trình khởi chạy', 'Kiểm tra cổng', 'Tiếp tục? Người chơi có thể bị ngắt kết nối.', 'Đang lắng nghe', 'Trống'],
};

const dynamicCopy: Record<string, [string, string]> = {
  haTitle: ['Create the host account', 'Tạo tài khoản chủ máy chủ'],
  haHint: [
    'This account signs in to the admin panel. Nothing is made for you: choose a name and a password of 12 or more characters. The e-mail stays private on this computer (only for password resets); no mail is sent to check it.',
    'Tài khoản này đăng nhập vào trang quản trị. Không có mật khẩu mặc định: hãy chọn tên và mật khẩu từ 12 ký tự. E-mail được giữ riêng trên máy này (chỉ để đặt lại mật khẩu); không có thư xác nhận nào được gửi.',
  ],
  haWait: [
    'The database is starting. This takes a few minutes the first time; the form appears when it is ready.',
    'Cơ sở dữ liệu đang khởi động. Lần đầu mất vài phút; biểu mẫu sẽ hiện khi sẵn sàng.',
  ],
  firstRunStarting: ['Starting HNMO… {percent}%', 'Đang khởi động HNMO… {percent}%'],
  haName: ['Name', 'Tên'],
  haEmail: ['E-mail (private)', 'E-mail (riêng tư)'],
  haPassword: ['Password (12 or more characters)', 'Mật khẩu (từ 12 ký tự)'],
  haConfirm: ['Password again', 'Nhập lại mật khẩu'],
  haHostName: ['Host name (optional)', 'Tên chủ máy chủ (tuỳ chọn)'],
  haBrandStepTitle: [
    'Server Brand (applied across Admin, Website, Web Game, Launcher & Host Window)',
    'Thương hiệu máy chủ (áp dụng cho Quản trị, Website, Web Game, Launcher & Cửa sổ máy chủ)',
  ],
  haBrandStepHint: [
    'Set one server name, description, and accent color while Season 6.3, Season 9, Arena, and 0.97d keep their realm names. Saved and included in backups.',
    'Đặt một tên máy chủ, mô tả và màu nhấn chung trong khi Season 6.3, Season 9, Arena và 0.97d giữ nguyên tên cụm. Đã lưu và được gộp vào bản sao lưu.',
  ],
  haBrandName: ['Server name', 'Tên máy chủ'],
  haBrandAccent: ['Accent color (#RRGGBB)', 'Màu nhấn (#RRGGBB)'],
  haBrandDesc: ['Short description (optional)', 'Mô tả ngắn (tuỳ chọn)'],
  haBrandSaveFailed: [
    'Brand settings could not be saved right now; you can update them on /brand.',
    'Chưa lưu được cài đặt thương hiệu lúc này; bạn có thể cập nhật ở trang /brand.',
  ],
  ctrlCredit: ['Powered by HNMO, developed by HenryN', 'Vận hành bởi HNMO, phát triển bởi HenryN'],
  haHostContact: ['Contact (optional, Discord/Telegram/e-mail)', 'Liên hệ (tuỳ chọn, Discord/Telegram/e-mail)'],
  haHeardFrom: ['How did you hear about HNMO? (optional)', 'Bạn biết đến HNMO qua đâu? (tuỳ chọn)'],
  haHeardFromNone: ['Prefer not to say', 'Không muốn trả lời'],
  haHeardFromFb: ['Facebook', 'Facebook'],
  haHeardFromYt: ['YouTube', 'YouTube'],
  haHeardFromGoogle: ['Google', 'Google'],
  haHeardFromFriend: ['Friend / word of mouth', 'Bạn bè / người quen giới thiệu'],
  haHeardFromOther: ['Other', 'Khác'],
  haPrivacyNote: [
    'Privacy: your e-mail stays on this computer. If you pick an answer for “How did you hear about HNMO?”, only that tag (together with your optional host name/contact and basic server info) is sent in the one-time setup report.',
    'Quyền riêng tư: e-mail được giữ trên máy này. Nếu bạn chọn câu trả lời cho mục “Bạn biết đến HNMO qua đâu?”, chỉ thẻ nguồn đó (cùng tên/liên hệ tuỳ chọn và thông tin máy chủ cơ bản) được gửi trong báo cáo cài đặt một lần.',
  ],
  haSubmit: ['Create account and open the admin panel', 'Tạo tài khoản và mở trang quản trị'],
  haDifferent: ['The two passwords differ.', 'Hai mật khẩu không giống nhau.'],
  haShort: ['The password needs 12 or more characters.', 'Mật khẩu cần từ 12 ký tự.'],
  haInvalidName: ['The name needs 3 to 100 characters.', 'Tên cần từ 3 đến 100 ký tự.'],
  haInvalidEmail: ["That doesn't look like an e-mail address.", 'Đây không giống địa chỉ e-mail.'],
  haExists: [
    'An admin account exists already. Sign in to the admin panel; a lost password is reset with start-hnmo.sh --reset-admin-password.',
    'Đã có tài khoản quản trị. Hãy đăng nhập trang quản trị; mật khẩu bị mất được đặt lại bằng start-hnmo.sh --reset-admin-password.',
  ],
  haNotReady: ["The database isn't ready yet. Wait a moment and try again.", 'Cơ sở dữ liệu chưa sẵn sàng. Hãy chờ một chút rồi thử lại.'],
  haRate: ['Too many tries. Wait a minute.', 'Thử quá nhiều lần. Hãy chờ một phút.'],
  haDisclaimer: [
    'HNMO Developments only develops the HNMO software. You, the host, run this server. For anything about the game – accounts, characters, items, payments, events, rules, complaints or anything else – your players must contact you, not HNMO Developments. HNMO Developments does not manage accounts, take payments, or answer for how any server is run.',
    'HNMO Developments chỉ phát triển phần mềm HNMO. Bạn – chủ máy chủ (host) – vận hành máy chủ này. Mọi vấn đề liên quan đến trò chơi – tài khoản, nhân vật, vật phẩm, nạp thẻ, sự kiện, luật chơi, khiếu nại và mọi việc khác – người chơi phải liên hệ bạn, không phải HNMO Developments. HNMO Developments không quản lý tài khoản, không nhận thanh toán và không chịu trách nhiệm về hoạt động của từng máy chủ.',
  ],
  haDisclaimerShort: [
    'HNMO Developments only develops the HNMO software; this server is run by its host.',
    'HNMO Developments chỉ phát triển phần mềm HNMO; máy chủ này do chủ máy chủ vận hành.',
  ],
  haDisclaimerCheck: ['I have read and accept this', 'Tôi đã đọc và đồng ý'],
  haDisclaimerRequired: ['Please read and accept the host responsibility notice first.', 'Vui lòng đọc và đánh dấu đồng ý thông báo trách nhiệm chủ máy chủ trước.'],
  wcTitle: ['Website connection', 'Kết nối trang web'],
  wcConnected: ['Connected', 'Đã kết nối'],
  wcNotConnected: ['Not connected', 'Chưa kết nối'],
  wcReplace: ['Replace key', 'Thay khóa'],
  wcIntro: ['The website connection is normally made when the host account is created. If it is missing or you want a new key:', 'Kết nối trang web thường được tạo cùng lúc với tài khoản chủ máy chủ. Nếu chưa có hoặc bạn muốn đổi khóa mới:'],
  wcStep1: ['Open the admin panel from the button above and sign in.', 'Mở trang quản trị từ nút phía trên và đăng nhập.'],
  wcStep2: ['Open API keys, create a key with the Operator + CashShop (Administrator) role, and copy it.', 'Mở mục API keys, tạo khóa với quyền Administrator rồi sao chép.'],
  wcStep3: ['Paste the key below and save. This only works on the host computer.', 'Dán khóa vào ô bên dưới và lưu. Thao tác này chỉ hoạt động trên máy chủ.'],
  wcKeyLabel: ['API key', 'Khóa API'],
  wcSave: ['Save the key', 'Lưu khóa'],
  wcSaved: ['Saved. Registration is ready.', 'Đã lưu. Có thể đăng ký tài khoản.'],
  wcSaveFailed: ['Could not save the API key.', 'Không lưu được khóa API.'],
  haFailed: ['The account could not be created. The server log says why.', 'Không tạo được tài khoản. Nhật ký máy chủ cho biết lý do.'],
  databasePort: ['Database port', 'Cổng cơ sở dữ liệu'],
  connectPort: ['Connect server port', 'Cổng máy chủ kết nối'],
  adminPort: ['Admin port', 'Cổng quản trị'],
  webPort: ['Web port', 'Cổng web'],
  adminOff: ['off (the admin panel opens only on this computer)', 'tắt (trang quản trị chỉ mở trên máy này)'],
  autoStart: ['Start the server when this computer starts: {setting}', 'Tự khởi động máy chủ cùng máy tính: {setting}'],
  on: ['ON', 'Bật'],
  buildInstalled: ['Installed', 'Đã cài'],
  buildRunning: ['Running', 'Đang chạy'],
  buildAvailable: ['Available', 'Bản mới'],
  copyBuild: ['Copy build info', 'Sao chép thông tin bản dựng'],
  buildCopied: ['Build info copied.', 'Đã sao chép thông tin bản dựng.'],
  buildNotNamed: ['the update hub does not name its build', 'máy chủ cập nhật không ghi bản dựng'],
  buildNoneOffered: ['none offered (Check for updates)', 'chưa có (bấm Kiểm tra cập nhật)'],
  off: ['OFF', 'Tắt'],
  removeService: ['Remove system service', 'Gỡ bỏ dịch vụ hệ thống'],
  installService: ['Install as a service', 'Cài làm dịch vụ hệ thống'],
  diskSummary: ['Drive ({root}): Free {free} / {total} | save/: {save} (logs: {logs}, backups: {backups}, DB: {db})', 'Ổ đĩa ({root}): Trống {free} / {total} | save/: {save} (nhật ký: {logs}, sao lưu: {backups}, CSDL: {db})'],
  lowDisk: ['Warning: Low free disk space (< {limit} MB)!', 'Cảnh báo: Dung lượng ổ đĩa trống thấp (< {limit} MB)!'],
  lastBackup: ['Last auto backup: {time}', 'Sao lưu tự động gần nhất: {time}'],
  crashAlert: ['Crash Watch Alert ({count} unacknowledged) — {time} Sydney', 'Cảnh báo sự cố ({count} chưa xác nhận) — {time} giờ Sydney'],
  noCrashes: ['No unexpected server crashes recorded.', 'Chưa ghi nhận sự cố sập máy chủ nào.'],
  crashRestart: ['Server exited unexpectedly (code {code}). Restart in {seconds} s.', 'Máy chủ thoát bất ngờ (mã {code}). Khởi động lại sau {seconds} giây.'],
  crashStopped: ['Server exited unexpectedly (code {code}). Automatic restart was not scheduled.', 'Máy chủ thoát bất ngờ (mã {code}). Không có lịch tự khởi động lại.'],
  archives: ['{count} archives · {size}', '{count} bản sao lưu · {size}'],
  retention: ['{daily} daily / {weekly} weekly / {monthly} monthly', '{daily} theo ngày / {weekly} theo tuần / {monthly} theo tháng'],
  restore: ['Restore', 'Khôi phục'],
  restoreIdIntro: ['"{file}" was made in another HNMO folder. Current save/database data here will be overwritten.', '"{file}" được tạo ở một thư mục HNMO khác. Dữ liệu lưu/cơ sở dữ liệu hiện tại ở đây sẽ bị ghi đè.'],
  installIdChoiceRequired: ['This backup comes from another HNMO folder: choose which server identity to use.', 'Bản sao lưu này đến từ thư mục HNMO khác: hãy chọn danh tính máy chủ.'],
  installIdChoiceInvalid: ["The identity choice wasn't understood: pick one of the two options again.", 'Không hiểu lựa chọn danh tính: hãy chọn lại một trong hai mục.'],
  restoreMissingRealms: ['This backup lacks a realm this server has', 'Bản sao lưu thiếu một cụm mà máy chủ này có'],
  restoreAnyway: ['{detail}\n\nRestore anyway? The realms it lacks keep today\'s data.', '{detail}\n\nVẫn khôi phục? Các cụm thiếu trong bản sao lưu giữ dữ liệu hiện tại.'],
  backupRealmsUnknown: ['Realms: unknown (older backup)', 'Cụm: không rõ (bản cũ)'],
  backupRealmsNone: ['Save files only', 'Chỉ file lưu'],
  backupRealms: ['Realms: {list}', 'Cụm: {list}'],
  restoredDatabase: ['Backup and database restored. Start the server to play.', 'Đã khôi phục bản sao lưu và cơ sở dữ liệu. Hãy khởi động máy chủ để chơi.'],
  restoredFiles: ['Save files restored. Start the server to use the restored save.', 'Đã khôi phục tệp lưu. Hãy khởi động máy chủ để dùng bản đã khôi phục.'],
  restoreRealmsStillRunning: ['Cannot restore while a realm is running and could not be stopped. Stop all realms and try again.', 'Không thể khôi phục khi một cụm máy chủ vẫn đang chạy và chưa thể dừng. Hãy tắt tất cả cụm rồi thử lại.'],
  restoreStopFailed: ['Cannot restore because stopping the server failed.', 'Không thể khôi phục vì tắt máy chủ thất bại.'],
  snapBannerTitle: ['Incomplete restore snapshot detected', 'Phát hiện bản chụp khôi phục chưa hoàn tất'],
  snapBannerDetail: ['An interrupted restore left a recovery snapshot ({id}, {time}). Roll back to it or discard it before restoring again.', 'Một lần khôi phục bị gián đoạn đã để lại bản chụp khôi phục ({id}, {time}). Hãy hoàn tác về bản chụp này hoặc xoá đi.'],
  snapIncompleteTitle: ['Incomplete pre-restore snapshot', 'Bản chụp trước khi khôi phục chưa hoàn tất'],
  snapIncompleteDetail: ['This snapshot ({id}, {time}) stopped before any live files changed (no live data was changed). Roll back is disabled — discard this snapshot.', 'Bản chụp ({id}, {time}) đã dừng trước khi dữ liệu gốc thay đổi (dữ liệu hiện tại chưa thay đổi). Không thể hoàn tác — hãy bỏ bản chụp này.'],
  incompleteSnapshotCannotRollback: ['This incomplete snapshot has no in-progress manifest (no live data was changed). Roll back is refused; discard this snapshot instead.', 'Bản chụp này chưa hoàn tất trước khi dữ liệu gốc thay đổi (dữ liệu hiện tại vẫn nguyên vẹn). Không thể hoàn tác; hãy bỏ bản chụp này.'],
  snapRollbackBtn: ['Roll back to snapshot', 'Khôi phục về bản chụp trước sự cố'],
  snapDiscardBtn: ['Discard snapshot', 'Bỏ bản chụp này'],
  snapRolledBack: ['Rolled back to the pre-restore snapshot.', 'Đã khôi phục về bản chụp trước khi sự cố.'],
  snapDiscarded: ['Pre-restore snapshot discarded.', 'Đã xoá bản chụp trước sự cố.'],
  allLogs: ['All logs', 'Tất cả nhật ký'],
  searchLogs: ['Search logs...', 'Tìm trong nhật ký...'],
  vacuumComplete: ['VACUUM ANALYZE complete.', 'Đã chạy xong VACUUM ANALYZE.'],
  retentionSaved: ['Retention settings saved.', 'Đã lưu cài đặt lưu trữ.'],
  crashesAcknowledged: ['Crash notices acknowledged.', 'Đã xác nhận cảnh báo sự cố.'],
  haWebsiteCreated: ['The account was created, and the website connection too: players can register and sign in at once. Opening the admin panel...', 'Đã tạo tài khoản và cả kết nối cho trang web: người chơi đăng ký, đăng nhập được ngay. Đang mở trang quản trị...'],
  haWebsiteKept: ['The account was created. The website already had a key (save/api-key.txt); it was kept. Opening the admin panel...', 'Đã tạo tài khoản. Trang web đã có khóa (save/api-key.txt) nên được giữ nguyên. Đang mở trang quản trị...'],
  haWebsiteManual: ['The account was created, but the website connection could not be made. In the admin panel open API keys, create an Operator + CashShop key and paste it in the Website connection card on /control.', 'Đã tạo tài khoản nhưng chưa tạo được kết nối cho trang web. Trong trang quản trị, mở API keys, tạo khóa Administrator rồi dán vào thẻ Kết nối trang web trên /control.'],
  running: ['Running.', 'Đang chạy.'],
  starting: ['Starting...', 'Đang khởi động...'],
  stopped: ['Stopped.', 'Đã dừng.'],
  restarting: ['Restarting...', 'Đang khởi động lại...'],
  backupCreated: ['Backup created: {file}', 'Đã tạo bản sao lưu: {file}'],
  updateStarted: ['Update started.', 'Đã bắt đầu cập nhật.'],
  shutdownRequested: ['Launcher shutdown requested.', 'Đã yêu cầu dừng trình khởi chạy.'],
  updateAvailable: ['Update available!', 'Có bản cập nhật!'],
  upToDate: ['Up to date', 'Đã cập nhật'],
  download: ['Download', 'Tải xuống'],
  setupSaved: ['Setup saved. Starting the server...', 'Đã lưu thiết lập. Đang khởi động máy chủ...'],
  autoStartFailed: ['Could not update auto-start. See the launcher log.', 'Không cập nhật được tự khởi động. Xem nhật ký trình khởi chạy.'],
  serviceFailed: ['Could not configure the system service. See the launcher log.', 'Không cấu hình được dịch vụ hệ thống. Xem nhật ký trình khởi chạy.'],
  backupFailed: ['Could not create a backup. See the launcher log.', 'Không tạo được bản sao lưu. Xem nhật ký trình khởi chạy.'],
  restoreFailed: ['Could not restore the backup. See the launcher log.', 'Không khôi phục được bản sao lưu. Xem nhật ký trình khởi chạy.'],
  releaseCheckFailed: ['Could not check for a new release. See the launcher log.', 'Không kiểm tra được bản phát hành mới. Xem nhật ký trình khởi chạy.'],
  updateFailed: ['Could not start the update. See the launcher log.', 'Không bắt đầu được bản cập nhật. Xem nhật ký trình khởi chạy.'],
  requestFailed: ['The operation failed (HTTP {status}).', 'Thao tác thất bại (HTTP {status}).'],
  networkFailed: ['Could not reach the control service.', 'Không kết nối được dịch vụ điều khiển.'],
  launcherDisabled: ['Launcher is disabled.', 'Trình khởi chạy đang tắt.'],
  invalidLog: ['Invalid log file name.', 'Tên tệp nhật ký không hợp lệ.'],
  logMissing: ['Log file not found.', 'Không tìm thấy tệp nhật ký.'],
  maintenanceUnavailable: ['Maintenance service is unavailable.', 'Dịch vụ bảo trì không khả dụng.'],
  updateDisabled: ['Update checks are off on this server.', 'Máy chủ này đã tắt kiểm tra cập nhật.'],
  noRelease: ['No release published yet.', 'Chưa có bản phát hành.'],
  invalidPorts: ['Ports must be unique numbers between 1 and 65535.', 'Mỗi cổng phải là số riêng từ 1 đến 65535.'],
  helpTitle: ['How to use this page', 'Cách dùng trang này'],
  keepLogDays: ['Days to keep rotated .log.gz files', 'Số ngày giữ tệp .log.gz đã xoay vòng'],
  maxLogSize: ['Maximum total size of save/logs folder', 'Dung lượng tối đa của thư mục save/logs'],
  keepDbLogs: ['Days before database chat and audit logs are exported and purged', 'Số ngày giữ nhật ký chat và kiểm tra trước khi xuất và xoá'],
  diskLimit: ['Warn when free disk space drops below this amount in MB', 'Cảnh báo khi dung lượng trống thấp hơn số MB này'],
  autoRestartHelp: ['Automatically restart the game server if it crashes unexpectedly', 'Tự khởi động lại máy chủ game khi gặp sự cố bất ngờ'],
  restartLimit: ['Maximum auto-restarts in a 60-minute window', 'Số lần tự khởi động lại tối đa trong 60 phút'],
  restartDelay: ['Base backoff delay before auto-restarting', 'Thời gian chờ cơ bản trước khi tự khởi động lại'],
  hostUpdateScheduled: [
    'HNMO {latest} is available (this server runs {current}). It installs by itself at the quiet time, {when} ({zone}), at the latest {deadline}. Players get 10, 5 and 1 minutes\' notice and are saved first.',
    'Đã có HNMO {latest} (máy chủ này chạy bản {current}). Bản mới tự cài vào giờ yên tĩnh, {when} ({zone}), chậm nhất {deadline}. Người chơi được báo trước 10, 5 và 1 phút và được lưu trước.',
  ],
  hostUpdateCountdown: [
    'HNMO {latest} installs at {when} ({zone}): the players are being told, then HNMO restarts.',
    'HNMO {latest} sẽ cài lúc {when} ({zone}): người chơi đang được báo, sau đó HNMO khởi động lại.',
  ],
  hostUpdateInstalling: ['Installing HNMO {latest}: HNMO restarts in a minute or two.', 'Đang cài HNMO {latest}: HNMO khởi động lại sau một hai phút.'],
  hostUpdateRefused: [
    "HNMO {latest} is available, but the update check refused this server ({reason}). HNMO stays on {current} and doesn't try again by itself.",
    'Đã có HNMO {latest}, nhưng máy chủ cập nhật đã từ chối máy chủ này ({reason}). HNMO giữ bản {current} và không tự thử lại.',
  ],
  hostUpdateFailed: [
    'The update to HNMO {latest} failed {attempts} times ({reason}). HNMO stays on {current}; update by hand with Apply update.',
    'Cập nhật lên HNMO {latest} đã thất bại {attempts} lần ({reason}). HNMO giữ bản {current}; hãy cập nhật bằng nút Cập nhật.',
  ],
  hostUpdateRetry: ['Try again', 'Thử lại'],
  tunnelMissing: ['cloudflared is not installed on this machine.', 'Máy tính này chưa cài đặt cloudflared.'],
  tunnelRunning: ['Tunnel active', 'Tunnel đang chạy'],
  tunnelStopped: ['Tunnel stopped', 'Tunnel đã tắt'],
  cfgSetupGameAddress: ['Game address (optional, public / DNS / IP)', 'Địa chỉ game (tùy chọn, public / tên miền / IP)'],
  cfgSetupGameAddressRefresh: ['Address refresh (sec, optional)', 'Chu kỳ tra lại địa chỉ (giây, tùy chọn)'],
  haInvalidGameAddress: ['Game address must be empty, "public", a DNS name, or an IPv4 address.', 'Địa chỉ game phải để trống, "public", tên miền hoặc IPv4.'],
  haInvalidGameAddressRefresh: ['Address refresh interval must be 0 or between 30 and 86400 seconds.', 'Chu kỳ tra lại địa chỉ phải là 0 hoặc từ 30 đến 86400 giây.'],
};

const locales: Locale[] = ['en', 'vi'];
function copy(key: string, values: Record<string, string | number> = {}): string {
  const entry = dynamicCopy[key];
  if (!entry) return key;
  return entry[locales.indexOf(lang)].replace(/\{(\w+)\}/g, (_, name: string) => String(values[name] ?? ''));
}

const byId = <T extends HTMLElement = HTMLElement>(id: string): T | null => document.getElementById(id) as T | null;

const langParam = new URLSearchParams(location.search).get('lang') || localStorage.getItem('hnmo_lang') || 'en';
let lang: Locale = locales.includes(langParam as Locale) ? (langParam as Locale) : 'en';

let currentStatus: ControlStatus | null = null;
let wcConnectedState = false;
let wcRotateMode = false;
let startWatch = 0;
let buildStatus: { installed?: unknown; current?: string; running?: unknown; latest?: string; availableBuild?: unknown } | null = null;
let hostUpdate: HostUpdateStatus | null = null;
let hostAccountBusy = false;
let lastStartingPercent = 0;

function renderWebsiteConnection(): void {
  const dot = byId('wcDot');
  const statusText = byId('wcStatusText');
  const btnReplace = byId('btnWcReplace');
  const setupBox = byId('wcSetupBox');
  dot?.classList.toggle('on', wcConnectedState);
  if (statusText) statusText.textContent = copy(wcConnectedState ? 'wcConnected' : 'wcNotConnected');
  if (btnReplace) btnReplace.style.display = wcConnectedState ? 'inline-block' : 'none';
  if (setupBox) setupBox.style.display = !wcConnectedState || wcRotateMode ? 'block' : 'none';
}

function applyLang(): void {
  ['btnApplyUpdate', 'btnShutdown', 'btnCheckPorts'].forEach((id, index) => {
    const el = byId(id);
    if (el) el.textContent = consoleCopy[lang][index];
  });
  document.documentElement.lang = lang;
  const dict = i18n[lang] || i18n.en;
  document.title = dict.title;
  document.querySelectorAll<HTMLElement>('[data-copy]').forEach((el) => {
    const k = el.dataset.copy;
    if (k) el.textContent = copy(k);
  });
  document.querySelectorAll<HTMLElement>('[data-copy-title]').forEach((el) => {
    const k = el.dataset.copyTitle;
    if (k) el.title = copy(k);
  });
  const btnAutoStart = byId('btnAutoStart');
  if (btnAutoStart) {
    btnAutoStart.textContent = copy('autoStart', { setting: copy(currentStatus?.autoStartEnabled ? 'on' : 'off') });
  }
  const btnService = byId('btnService');
  if (btnService) {
    btnService.textContent = copy(currentStatus?.serviceInstalled ? 'removeService' : 'installService');
  }
  const logSearch = byId<HTMLInputElement>('logSearch');
  if (logSearch) logSearch.placeholder = copy('searchLogs');
  const optTrue = document.querySelector('#cfgAutoRestart [value="true"]');
  if (optTrue) optTrue.textContent = copy('on');
  const optFalse = document.querySelector('#cfgAutoRestart [value="false"]');
  if (optFalse) optFalse.textContent = copy('off');
  const optAllLogs = document.querySelector('#logFileSelect [value="all"]');
  if (optAllLogs) optAllLogs.textContent = copy('allLogs');
  document.querySelectorAll<HTMLElement>('[data-i18n]').forEach((el) => {
    const key = el.getAttribute('data-i18n');
    if (key && dict[key]) el.textContent = dict[key];
  });
  renderWebsiteConnection();
}

for (const [id, locale] of [['langEn', 'en'], ['langVi', 'vi']] as const) {
  byId(id)?.addEventListener('click', () => {
    lang = locale;
    localStorage.setItem('hnmo_lang', lang);
    applyLang();
    void refresh();
    renderBuild();
    renderHostUpdate();
  });
}

byId('helpBtn')?.addEventListener('click', () => {
  const box = byId('helpBox');
  if (box) box.style.display = box.style.display === 'block' ? 'none' : 'block';
});

function showMsg(text: string, err = false): void {
  const el = byId('statusMsg');
  if (!el) return;
  el.textContent = text;
  el.className = err ? 'msg err' : 'msg';
  el.style.display = 'block';
}

const esc = (text: unknown): string => String(text ?? '').replace(/[&<>"']/g, (c) => `&#${c.charCodeAt(0)};`);

function showHostSignIn(): void {
  if (document.getElementById('hostSignIn')) return;
  const vi = (document.documentElement.lang || navigator.language || '').toLowerCase().startsWith('vi');
  const box = document.createElement('div');
  box.id = 'hostSignIn';
  box.setAttribute('role', 'alert');
  box.style.cssText = 'position:sticky;top:0;z-index:1000;padding:10px 14px;background:#5a1d1d;color:#fff;border-bottom:1px solid #a33;';
  box.textContent = vi
    ? 'Trình duyệt này chưa được đăng nhập vào trang điều khiển. Hãy mở trang từ HNMO: Windows: bấm chuột phải biểu tượng HNMO cạnh đồng hồ > Mở trang điều khiển; macOS/Linux: chạy lại Start HNMO.'
    : 'This browser is not signed in to the control page. Open it from HNMO: on Windows, right-click the HNMO icon next to the clock > Open the control page; on macOS/Linux, run Start HNMO again.';
  document.body.prepend(box);
}

async function api<T = Record<string, unknown>>(url: string, method = 'GET', body: unknown = null): Promise<T> {
  const res = await fetch(url, {
    method,
    headers: body ? { 'Content-Type': 'application/json' } : undefined,
    body: body ? JSON.stringify(body) : undefined,
  }).catch(() => {
    throw new Error(copy('networkFailed'));
  });
  const data = (await res.json().catch(() => ({}))) as Record<string, unknown>;
  if (res.status === 403) showHostSignIn();
  if (!res.ok) {
    const messageKey = typeof data.messageKey === 'string' ? data.messageKey : '';
    const key = /^\w+$/.test(messageKey) && Object.hasOwn(dynamicCopy, messageKey) ? messageKey : 'requestFailed';
    const fallback = copy(key, { status: res.status });
    const detail = typeof data.message === 'string' && data.message.trim()
      ? data.message.trim()
      : typeof data.error === 'string' && data.error.trim()
        ? data.error.trim()
        : '';
    throw new ApiError(detail ? `${fallback}: ${detail}` : fallback, messageKey, detail);
  }
  return data as T;
}

/** An error answer of the control API, with its message key (i273: restoreMissingRealms asks the host first). */
class ApiError extends Error {
  constructor(message: string, readonly messageKey: string, readonly detail: string) {
    super(message);
  }
}

/** The realms a backup holds, in the host's words (i273). */
function backupRealmsText(databases: string[] | null | undefined): string {
  if (databases == null) return copy('backupRealmsUnknown');
  if (databases.length === 0) return copy('backupRealmsNone');
  const names: Record<string, string> = { hnmo: 'Season 6.3', hnmo_s9: 'Season 9', hnmo_arena: 'Arena', hnmo_classic: 'Classic 0.97d', classic: 'Classic 0.97d' };
  return copy('backupRealms', { list: databases.map((db) => names[db] ?? db).join(', ') });
}

async function pollOperationAndReport(
  initial: ControlOperationResult | null | undefined,
  doneMessage: string,
  inProgressMessage: string,
  watchOnAccepted = false,
): Promise<void> {
  if (!initial || !initial.state || initial.state === 'done') {
    showMsg(doneMessage);
    void refresh();
    return;
  }

  if (initial.state === 'failed') {
    startWatch++;
    showMsg(initial.error || copy('requestFailed', { status: 409 }), true);
    void refresh();
    return;
  }

  showMsg(inProgressMessage);
  if (watchOnAccepted) watchStart();
  void refresh();

  const opId = initial.operationId;
  if (!opId) return;

  const deadline = Date.now() + 10 * 60 * 1000;
  while (Date.now() < deadline) {
    await new Promise((r) => setTimeout(r, 500));
    try {
      const op = await api<ControlOperationResult>(`/api/control/operations/${encodeURIComponent(opId)}`);
      if (op.state === 'done') {
        startWatch++;
        showMsg(doneMessage);
        void refresh();
        return;
      }

      if (op.state === 'failed') {
        startWatch++;
        showMsg(op.error || copy('requestFailed', { status: 409 }), true);
        void refresh();
        return;
      }
    } catch (e) {
      startWatch++;
      showMsg(e instanceof Error ? e.message : String(e), true);
      void refresh();
      return;
    }
  }
}

function watchStart(): void {
  const mine = ++startWatch;
  const until = Date.now() + 90000;
  const tick = async (): Promise<void> => {
    if (mine !== startWatch) return;
    try {
      const s = await api<ControlStatus>('/api/control/status');
      if (mine !== startWatch) return;
      if (s.database && s.gameServer && s.webGame && s.adminPanel) {
        showMsg(copy('running'));
        return;
      }
    } catch {
      // refresh reports status
    }
    if (Date.now() < until) {
      setTimeout(() => void tick(), 2000);
    } else if (mine === startWatch) {
      const statusEl = byId('statusMsg');
      if (statusEl) statusEl.style.display = 'none';
    }
  };
  setTimeout(() => void tick(), 2000);
}

function renderRealms(realms: RealmStatusEntry[]): void {
  const container = byId('realmsList');
  if (!container) return;
  if (!Array.isArray(realms) || realms.length === 0) {
    container.innerHTML = '';
    return;
  }
  const stateLabels: Record<string, string> =
    lang === 'vi'
      ? { starting: 'Đang khởi động', ready: 'Sẵn sàng', stopped: 'Đã tắt', restarting: 'Đang khởi động lại', failed: 'Thất bại', off: 'Đang tắt' }
      : { starting: 'Starting', ready: 'Ready', stopped: 'Stopped', restarting: 'Restarting', failed: 'Failed', off: 'Off' };
  const restartLabel = lang === 'vi' ? 'Khởi động lại realm này' : 'Restart this realm';
  const s9Note = lang === 'vi' ? 'Lần khởi động đầu tiên của Season 9 mất vài phút.' : 'The first start of Season 9 takes a few minutes.';

  container.innerHTML = '';
  for (const r of realms) {
    const row = document.createElement('div');
    row.style.cssText = 'display:flex;flex-wrap:wrap;align-items:center;justify-content:space-between;gap:8px;padding:8px 10px;border:1px solid #334155;border-radius:8px;background:rgba(15,23,42,.45)';
    const left = document.createElement('div');
    const dot = document.createElement('span');
    dot.className = `dot${r.state === 'ready' ? ' on' : ''}`;
    dot.style.marginRight = '8px';
    left.appendChild(dot);
    const title = document.createElement('strong');
    title.textContent = r.name || r.season;
    left.appendChild(title);
    const stateText = document.createElement('span');
    stateText.className = 'muted';
    stateText.style.marginLeft = '8px';
    const label = stateLabels[r.state] || r.state;
    const elapsed = (r.state === 'starting' || r.state === 'restarting') && typeof r.elapsedSeconds === 'number' ? ` (${r.elapsedSeconds}s)` : '';
    const note = r.firstStartNote
      ? ` — ${s9Note}`
      : r.state === 'failed' && (r.lastError || r.downReason)
        ? ` — ${r.lastError || r.downReason}`
        : r.state === 'stopped' && r.downReason
          ? ` (${r.downReason})`
          : '';
    stateText.textContent = `${label}${elapsed}${note}`;
    left.appendChild(stateText);
    row.appendChild(left);

    if (r.enabled) {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.textContent = restartLabel;
      btn.onclick = async () => {
        btn.disabled = true;
        const realmName = r.name || r.season;
        try {
          const res = await api<ControlOperationResult>(`/api/control/realms/${encodeURIComponent(r.season)}/restart`, 'POST');
          await pollOperationAndReport(
            res,
            lang === 'vi' ? `Đã khởi động lại ${realmName}.` : `${realmName} restarted.`,
            lang === 'vi' ? `Đang khởi động lại ${realmName}…` : `Restarting ${realmName}…`,
          );
        } catch (e) {
          showMsg(e instanceof Error ? e.message : String(e), true);
          void refresh();
        } finally {
          btn.disabled = false;
        }
      };
      row.appendChild(btn);
    }
    container.appendChild(row);
  }
}

function crashSummary(incident: CrashIncident): string {
  if (lang === 'en' && incident.summaryEn) return incident.summaryEn;
  if (lang === 'vi' && incident.summaryVi) return incident.summaryVi;
  return copy(incident.autoRestarted ? 'crashRestart' : 'crashStopped', {
    code: incident.exitCode,
    seconds: incident.delaySeconds,
  });
}

function askInstallIdChoice(file: string): Promise<string | null> {
  const dialog = byId<HTMLDialogElement>('restoreIdDialog')!;
  const form = byId<HTMLFormElement>('restoreIdForm')!;
  const confirmBtn = byId<HTMLButtonElement>('restoreIdConfirm')!;
  form.reset();
  confirmBtn.disabled = true;
  const intro = byId('restoreIdIntro');
  if (intro) intro.textContent = copy('restoreIdIntro', { file });
  form.onchange = () => {
    confirmBtn.disabled = !form.querySelector('input[name="installId"]:checked');
  };
  return new Promise((resolve) => {
    dialog.addEventListener(
      'close',
      () => {
        const chosen = form.querySelector<HTMLInputElement>('input[name="installId"]:checked');
        const value = dialog.returnValue === 'restore' && chosen ? chosen.value : null;
        dialog.returnValue = '';
        resolve(value);
      },
      { once: true },
    );
    dialog.showModal();
  });
}

async function refreshLogs(): Promise<void> {
  const sel = byId<HTMLSelectElement>('logFileSelect')!;
  const file = sel.value || 'all';
  const q = byId<HTMLInputElement>('logSearch')?.value || '';
  const logs = await api<{
    files?: Array<{ fileName: string; sizeBytes: number }>;
    lines?: string[];
    server?: string[];
    database?: string[];
  }>(`/api/control/logs?file=${encodeURIComponent(file)}&q=${encodeURIComponent(q)}&lines=200`);
  if (logs.files) {
    const current = sel.value || 'all';
    sel.innerHTML =
      `<option value="all">${copy('allLogs')}</option>` +
      logs.files.map((f) => `<option value="${esc(f.fileName)}">${esc(f.fileName)} (${Math.max(1, Math.round(f.sizeBytes / 1024))} KB)</option>`).join('');
    sel.value = [...sel.options].some((o) => o.value === current) ? current : 'all';
  }
  const output = byId('logOutput');
  if (output) output.textContent = (logs.lines || [...(logs.server || []), ...(logs.database || [])]).join('\n');
}

function renderTunnelStatus(t: TunnelStatus): void {
  const dot = byId('tunnelDot');
  const stateEl = byId('tunnelStateText');
  const linkRow = byId('tunnelUrlRow');
  const linkEl = byId<HTMLAnchorElement>('tunnelUrlLink');
  const urlTextEl = byId('tunnelUrlText');
  const btnStart = byId<HTMLButtonElement>('btnTunnelStart');
  const btnStop = byId<HTMLButtonElement>('btnTunnelStop');
  const msgEl = byId('tunnelErrorText');

  dot?.classList.toggle('on', !!t.running);
  if (stateEl) {
    stateEl.textContent = !t.installed ? copy('tunnelMissing') : t.running ? copy('tunnelRunning') : copy('tunnelStopped');
  }
  if (btnStart) btnStart.disabled = !t.installed || !!t.running;
  if (btnStop) btnStop.disabled = !t.running;
  if (linkRow && linkEl && urlTextEl) {
    if (t.publicUrl) {
      linkRow.style.display = 'flex';
      linkEl.href = t.publicUrl;
      urlTextEl.textContent = t.publicUrl;
    } else {
      linkRow.style.display = 'none';
    }
  }
  if (msgEl) {
    msgEl.textContent = t.error || '';
    msgEl.style.display = t.error ? 'block' : 'none';
  }
}

async function refreshTunnel(): Promise<void> {
  try {
    const t = await api<TunnelStatus>('/api/control/tunnel/status');
    renderTunnelStatus(t);
  } catch {
    // non-fatal when control token isn't claimed yet
  }
}

async function refresh(): Promise<void> {
  try {
    const s = await api<ControlStatus>('/api/control/status');
    currentStatus = s;
    byId('dotDb')?.classList.toggle('on', !!s.database);
    byId('dotGame')?.classList.toggle('on', !!s.gameServer);
    const downEl = byId('gameDownReason');
    if (downEl) {
      if (!s.gameServer && s.gameServerDownReason) {
        const reasonLabels: Record<string, string> =
          lang === 'vi'
            ? { stopped: 'Đã dừng bởi bạn', crashed: 'Gặp sự cố', limit: 'Đã đạt giới hạn tự khởi động lại theo giờ' }
            : { stopped: 'Stopped by you', crashed: 'Crashed', limit: 'Hourly restart limit reached' };
        downEl.textContent = reasonLabels[s.gameServerDownReason] || s.gameServerDownReason;
        downEl.style.display = 'block';
      } else {
        downEl.style.display = 'none';
      }
    }
    byId('dotWeb')?.classList.toggle('on', !!s.webGame);
    byId('dotAdmin')?.classList.toggle('on', !!s.adminPanel);
    renderRealms(s.realmStatuses || []);
    const openGame = byId<HTMLAnchorElement>('openGame');
    if (openGame && s.gameUrl) openGame.href = s.gameUrl;
    const openAdmin = byId<HTMLAnchorElement>('openAdmin');
    if (openAdmin && s.adminUrl) openAdmin.href = s.adminUrl;

    const tsCard = byId('tailscaleCard');
    if (tsCard) {
      if (s.tailscaleUrl) {
        tsCard.style.display = 'block';
        const tsLink = byId<HTMLAnchorElement>('tailscaleLink');
        if (tsLink) tsLink.href = s.tailscaleUrl;
        const tsUrlText = byId('tailscaleUrlText');
        if (tsUrlText) tsUrlText.textContent = s.tailscaleUrl;
        const tsQr = byId('tailscaleQr');
        if (tsQr) tsQr.innerHTML = s.tailscaleQrSvg || '';
        const btnCopyTs = byId('btnCopyTailscale');
        if (btnCopyTs) btnCopyTs.onclick = () => navigator.clipboard?.writeText(s.tailscaleUrl!);
      } else {
        tsCard.style.display = 'none';
      }
    }

    const adminPathEl = byId('adminPath');
    if (adminPathEl) {
      adminPathEl.textContent = s.websiteAdminPath ? `${location.protocol}//${location.host}${s.websiteAdminPath}/` : copy('adminOff');
    }
    const btnAutoStart = byId('btnAutoStart');
    if (btnAutoStart) btnAutoStart.textContent = copy('autoStart', { setting: copy(s.autoStartEnabled ? 'on' : 'off') });
    const btnService = byId('btnService');
    if (btnService) btnService.textContent = copy(s.serviceInstalled ? 'removeService' : 'installService');

    const fmtMb = (b: number): string => `${(Number(b || 0) / (1024 * 1024)).toFixed(1)} MB`;
    const fmtGb = (b: number): string => `${(Number(b || 0) / (1024 * 1024 * 1024)).toFixed(1)} GB`;
    if (s.disk) {
      const diskSummary = byId('diskSummary');
      if (diskSummary) {
        diskSummary.textContent = copy('diskSummary', {
          root: s.disk.driveRoot,
          free: fmtGb(s.disk.freeDriveBytes),
          total: fmtGb(s.disk.totalDriveBytes),
          save: fmtMb(s.disk.saveBytes),
          logs: fmtMb(s.disk.logsBytes),
          backups: fmtMb(s.disk.backupsBytes),
          db: fmtMb(s.disk.databaseBytes),
        });
      }
      const warn = byId('diskWarning');
      if (warn) {
        warn.style.display = s.disk.isLowDisk ? 'block' : 'none';
        warn.textContent = copy('lowDisk', { limit: s.disk.lowDiskWarningMb });
      }
    }

    const maintStatus = byId('maintStatus');
    if (maintStatus) {
      maintStatus.textContent = [
        s.lastAutoBackupSydney ? copy('lastBackup', { time: s.lastAutoBackupSydney }) : null,
        s.lastVacuumSydney ? `VACUUM: ${s.lastVacuumSydney}` : null,
      ]
        .filter(Boolean)
        .join(' · ');
    }

    if (s.maintenanceSettings && document.activeElement?.closest('#retentionCard') === null) {
      const ms = s.maintenanceSettings;
      (byId<HTMLInputElement>('cfgMaxLogDays')!).value = String(ms.maxLogDays);
      (byId<HTMLInputElement>('cfgMaxLogMb')!).value = String(ms.maxLogTotalMb);
      (byId<HTMLInputElement>('cfgDbDays')!).value = String(ms.dbLogRetentionDays);
      (byId<HTMLInputElement>('cfgLowDiskMb')!).value = String(ms.lowDiskWarningMb);
      (byId<HTMLInputElement>('cfgKeepDaily')!).value = String(ms.backupKeepDaily);
      (byId<HTMLInputElement>('cfgKeepWeekly')!).value = String(ms.backupKeepWeekly);
      (byId<HTMLInputElement>('cfgKeepMonthly')!).value = String(ms.backupKeepMonthly);
      (byId<HTMLInputElement>('cfgVacuumHours')!).value = String(ms.vacuumIntervalHours);
      (byId<HTMLSelectElement>('cfgAutoRestart')!).value = String(ms.autoRestartOnCrash !== false);
      (byId<HTMLInputElement>('cfgMaxRestarts')!).value = String(ms.maxCrashRestartsPerHour || 5);
      (byId<HTMLInputElement>('cfgCrashDelay')!).value = String(ms.crashRestartDelaySeconds || 3);
    }

    const cw = s.crashWatch || { unacknowledgedCount: 0, incidents: [] };
    const crashBanner = byId('crashBanner');
    if (crashBanner) {
      if (cw.unacknowledgedCount > 0 && cw.incidents?.length) {
        const latest = cw.incidents.find((i) => !i.acknowledged) || cw.incidents[0];
        crashBanner.style.display = 'block';
        const titleEl = byId('crashBannerTitle');
        const detailEl = byId('crashBannerDetail');
        if (titleEl) titleEl.textContent = copy('crashAlert', { count: cw.unacknowledgedCount, time: latest.occurredAtSydney });
        if (detailEl) detailEl.textContent = crashSummary(latest);
      } else {
        crashBanner.style.display = 'none';
      }
    }

    const snapBanner = byId('restoreSnapshotBanner');
    if (snapBanner) {
      const snaps = s.restoreSnapshots || [];
      if (snaps.length > 0) {
        const latestSnap = snaps[0];
        const canRollback = latestSnap.canRollback !== false;
        snapBanner.style.display = 'block';
        snapBanner.dataset.snapshotId = latestSnap.id;
        const snapTitle = byId('restoreSnapshotTitle');
        if (snapTitle) snapTitle.textContent = copy(canRollback ? 'snapBannerTitle' : 'snapIncompleteTitle');
        const snapDetail = byId('restoreSnapshotDetail');
        if (snapDetail) {
          snapDetail.textContent = copy(canRollback ? 'snapBannerDetail' : 'snapIncompleteDetail', {
            id: latestSnap.id,
            time: latestSnap.createdSydney,
          });
        }
        const btnRollback = byId('btnRollbackSnapshot') as HTMLButtonElement | null;
        if (btnRollback) {
          btnRollback.hidden = !canRollback;
          btnRollback.style.display = canRollback ? '' : 'none';
        }
      } else {
        snapBanner.style.display = 'none';
        delete snapBanner.dataset.snapshotId;
      }
    }

    const crashRows = byId('crashRows');
    if (crashRows) {
      crashRows.innerHTML = '';
      if (!cw.incidents || cw.incidents.length === 0) {
        const tr = document.createElement('tr');
        const td = document.createElement('td');
        td.colSpan = 3;
        td.style.color = 'var(--muted)';
        td.textContent = copy('noCrashes');
        tr.appendChild(td);
        crashRows.appendChild(tr);
      } else {
        for (const inc of cw.incidents) {
          const tr = document.createElement('tr');
          const td1 = document.createElement('td');
          td1.textContent = inc.occurredAtSydney || '';
          const td2 = document.createElement('td');
          td2.textContent = String(inc.exitCode);
          const td3 = document.createElement('td');
          td3.textContent = crashSummary(inc);
          tr.append(td1, td2, td3);
          crashRows.appendChild(tr);
        }
      }
    }

    const retention = s.maintenanceSettings;
    const archiveSummary = copy('archives', { count: (s.backups || []).length, size: fmtMb(s.backupTotalBytes ?? 0) });
    const backupTotals = byId('backupTotals');
    if (backupTotals) {
      backupTotals.textContent = retention
        ? `${archiveSummary} (${copy('retention', { daily: retention.backupKeepDaily, weekly: retention.backupKeepWeekly, monthly: retention.backupKeepMonthly })})`
        : archiveSummary;
    }

    const tbody = byId('backupRows');
    if (tbody) {
      tbody.innerHTML = '';
      for (const b of s.backups || []) {
        const tr = document.createElement('tr');
        const kb = Math.max(1, Math.round(b.sizeBytes / 1024));
        tr.innerHTML = `<td>${esc(b.fileName)}<br><small>${esc(backupRealmsText(b.databases))}</small></td><td>${esc(b.createdSydney)}</td><td>${kb} KB</td><td><button type="button" data-restore="${esc(b.fileName)}">${copy('restore')}</button></td>`;
        tbody.appendChild(tr);
      }
      tbody.querySelectorAll<HTMLButtonElement>('button[data-restore]').forEach((btn) => {
        btn.onclick = async () => {
          const file = btn.getAttribute('data-restore') || '';
          let installId: string | null = null;
          try {
            const origin = await api<{ fromOtherFolder?: boolean }>(`/api/control/backup-origin?file=${encodeURIComponent(file)}`);
            if (origin.fromOtherFolder) {
              installId = await askInstallIdChoice(file);
              if (!installId) return;
            } else {
              const promptText =
                lang === 'vi'
                  ? `Khôi phục bản sao lưu "${file}"? Dữ liệu hiện tại sẽ bị ghi đè.`
                  : `Restore backup "${file}"? Current save/database data will be overwritten.`;
              if (!window.confirm(promptText)) return;
            }
          } catch (e) {
            showMsg(e instanceof Error ? e.message : String(e), true);
            return;
          }
          try {
            const body: Record<string, unknown> = installId ? { fileName: file, installId } : { fileName: file };
            let r: { dbRestored?: boolean };
            try {
              r = await api<{ dbRestored?: boolean }>('/api/control/restore', 'POST', body);
            } catch (e) {
              // i273: the backup lacks a realm database this server has; nothing changed. Ask before restoring anyway.
              if (!(e instanceof ApiError) || e.messageKey !== 'restoreMissingRealms') throw e;
              if (!window.confirm(copy('restoreAnyway', { detail: e.detail || e.message }))) return;
              r = await api<{ dbRestored?: boolean }>('/api/control/restore', 'POST', { ...body, allowMissingRealms: true });
            }
            showMsg(copy(r.dbRestored ? 'restoredDatabase' : 'restoredFiles'));
            void refresh();
          } catch (e) {
            showMsg(e instanceof Error ? e.message : String(e), true);
          }
        };
      });
    }

    await refreshLogs();
  } catch (e) {
    showMsg(e instanceof Error ? e.message : String(e), true);
  }
}

byId('btnLogSearch')?.addEventListener('click', () => {
  refreshLogs().catch((e: Error) => showMsg(e.message, true));
});
byId('logFileSelect')?.addEventListener('change', () => {
  refreshLogs().catch((e: Error) => showMsg(e.message, true));
});
byId('btnLogDownload')?.addEventListener('click', () => {
  const file = byId<HTMLSelectElement>('logFileSelect')?.value;
  const target = !file || file === 'all' ? 'server.log' : file;
  window.location.href = `/api/control/logs/download?file=${encodeURIComponent(target)}`;
});
byId('btnVacuum')?.addEventListener('click', () => {
  api('/api/control/vacuum', 'POST')
    .then(() => {
      showMsg(copy('vacuumComplete'));
      void refresh();
    })
    .catch((e: Error) => showMsg(e.message, true));
});
byId('btnSaveMaint')?.addEventListener('click', () => {
  api('/api/control/maintenance-settings', 'POST', {
    maxLogDays: Number(byId<HTMLInputElement>('cfgMaxLogDays')?.value),
    maxLogTotalMb: Number(byId<HTMLInputElement>('cfgMaxLogMb')?.value),
    dbLogRetentionDays: Number(byId<HTMLInputElement>('cfgDbDays')?.value),
    lowDiskWarningMb: Number(byId<HTMLInputElement>('cfgLowDiskMb')?.value),
    backupKeepDaily: Number(byId<HTMLInputElement>('cfgKeepDaily')?.value),
    backupKeepWeekly: Number(byId<HTMLInputElement>('cfgKeepWeekly')?.value),
    backupKeepMonthly: Number(byId<HTMLInputElement>('cfgKeepMonthly')?.value),
    vacuumIntervalHours: Number(byId<HTMLInputElement>('cfgVacuumHours')?.value),
    autoRestartOnCrash: byId<HTMLSelectElement>('cfgAutoRestart')?.value === 'true',
    maxCrashRestartsPerHour: Number(byId<HTMLInputElement>('cfgMaxRestarts')?.value),
    crashRestartDelaySeconds: Number(byId<HTMLInputElement>('cfgCrashDelay')?.value),
  })
    .then(() => {
      showMsg(copy('retentionSaved'));
      void refresh();
    })
    .catch((e: Error) => showMsg(e.message, true));
});
byId('btnAckCrash')?.addEventListener('click', () => {
  api('/api/control/crash-watch/ack', 'POST')
    .then(() => {
      showMsg(copy('crashesAcknowledged'));
      void refresh();
    })
    .catch((e: Error) => showMsg(e.message, true));
});
byId('btnStart')?.addEventListener('click', () => {
  api<ControlOperationResult>('/api/control/start', 'POST')
    .then((res) => pollOperationAndReport(res, copy('running'), copy('starting'), true))
    .catch((e: Error) => {
      showMsg(e.message, true);
      void refresh();
    });
});
byId('btnStop')?.addEventListener('click', () => {
  if (!window.confirm(consoleCopy[lang][3])) return;
  api<ControlOperationResult>('/api/control/stop', 'POST')
    .then((res) =>
      pollOperationAndReport(
        res,
        copy('stopped'),
        lang === 'vi' ? 'Đang tắt máy chủ…' : 'Stopping services…',
      ),
    )
    .catch((e: Error) => {
      showMsg(e.message, true);
      void refresh();
    });
});
byId('btnRestart')?.addEventListener('click', () => {
  if (!window.confirm(consoleCopy[lang][3])) return;
  api<ControlOperationResult>('/api/control/restart', 'POST')
    .then((res) => pollOperationAndReport(res, copy('running'), copy('restarting'), true))
    .catch((e: Error) => {
      showMsg(e.message, true);
      void refresh();
    });
});
byId('btnAutoStart')?.addEventListener('click', () => {
  api('/api/control/autostart', 'POST', { enabled: !(currentStatus && currentStatus.autoStartEnabled) })
    .then(() => refresh())
    .catch((e: Error) => showMsg(e.message, true));
});
byId('btnService')?.addEventListener('click', () => {
  api('/api/control/service', 'POST', { action: currentStatus && currentStatus.serviceInstalled ? 'remove' : 'install' })
    .then(() => refresh())
    .catch((e: Error) => showMsg(e.message, true));
});
byId('btnBackup')?.addEventListener('click', () => {
  api<{ backup?: { fileName: string }; fileName?: string }>('/api/control/backup', 'POST')
    .then((res) => {
      const b = res.backup || res;
      showMsg(copy('backupCreated', { file: b.fileName ?? '' }));
      void refresh();
    })
    .catch((e: Error) => showMsg(e.message, true));
});
byId('btnRollbackSnapshot')?.addEventListener('click', () => {
  const snapshotId = byId('restoreSnapshotBanner')?.dataset.snapshotId;
  if (!snapshotId) return;
  api<{ message?: string }>('/api/control/restore-snapshots/rollback', 'POST', { snapshotId })
    .then((res) => {
      showMsg(res.message || copy('snapRolledBack'));
      void refresh();
    })
    .catch((e: Error) => showMsg(e.message, true));
});
byId('btnDiscardSnapshot')?.addEventListener('click', () => {
  const snapshotId = byId('restoreSnapshotBanner')?.dataset.snapshotId;
  if (!snapshotId) return;
  api<{ message?: string }>('/api/control/restore-snapshots/discard', 'POST', { snapshotId })
    .then((res) => {
      showMsg(res.message || copy('snapDiscarded'));
      void refresh();
    })
    .catch((e: Error) => showMsg(e.message, true));
});
byId('btnCheckPorts')?.addEventListener('click', async () => {
  try {
    const ports = await api<Array<{ service: string; port: number; listening: boolean; owner?: string }>>('/api/control/ports');
    const portLabels: Record<string, string> = { web: 'svcWeb', admin: 'svcAdmin', game: 'svcServer', classic: 'svcClassic', database: 'svcDb' };
    const portInfo = byId('portInfo');
    if (portInfo) {
      portInfo.textContent = ports
        .map(
          (p) =>
            `${i18n[lang][portLabels[p.service]] ?? p.service} · ${p.port} · ${consoleCopy[lang][p.listening ? 4 : 5]}${p.owner ? ` · ${p.owner}` : ''}`,
        )
        .join('\n');
    }
  } catch (error) {
    showMsg(error instanceof Error ? error.message : String(error), true);
  }
});

// Tunnel UI (A5)
byId('tunnelMode')?.addEventListener('change', () => {
  const mode = byId<HTMLSelectElement>('tunnelMode')?.value || 'quick';
  const namedFields = byId('tunnelNamedFields');
  if (namedFields) namedFields.style.display = mode === 'named' ? 'grid' : 'none';
});
byId('btnTunnelStart')?.addEventListener('click', async () => {
  const mode = byId<HTMLSelectElement>('tunnelMode')?.value || 'quick';
  const token = byId<HTMLInputElement>('tunnelToken')?.value || '';
  const publicUrl = byId<HTMLInputElement>('tunnelPublicUrl')?.value || '';
  const btn = byId<HTMLButtonElement>('btnTunnelStart');
  if (btn) btn.disabled = true;
  try {
    const st = await api<TunnelStatus>('/api/control/tunnel/start', 'POST', { mode, token, publicUrl });
    renderTunnelStatus(st);
  } catch (e) {
    showMsg(e instanceof Error ? e.message : String(e), true);
  } finally {
    await refreshTunnel();
  }
});
byId('btnTunnelStop')?.addEventListener('click', async () => {
  try {
    const st = await api<TunnelStatus>('/api/control/tunnel/stop', 'POST');
    renderTunnelStatus(st);
  } catch (e) {
    showMsg(e instanceof Error ? e.message : String(e), true);
  }
});
byId('btnCopyTunnel')?.addEventListener('click', () => {
  const url = byId('tunnelUrlText')?.textContent;
  if (url) void navigator.clipboard?.writeText(url);
});

if (window.self !== window.top) {
  const btnShutdown = byId('btnShutdown');
  if (btnShutdown) btnShutdown.hidden = true;
}
for (const [id, action] of [['btnApplyUpdate', 'update'], ['btnShutdown', 'shutdown']] as const) {
  byId(id)?.addEventListener('click', async () => {
    if (!window.confirm(consoleCopy[lang][3])) return;
    try {
      await api(`/api/control/${action}`, 'POST');
      showMsg(copy(action === 'update' ? 'updateStarted' : 'shutdownRequested'));
    } catch (error) {
      showMsg(error instanceof Error ? error.message : String(error), true);
    }
  });
}

const buildLine = (b: unknown, version?: string): string => {
  if (!b || typeof b !== 'object') return '—';
  const obj = b as { version?: string; buildLine?: string };
  return `HNMO ${obj.version ?? version ?? '?'} · ${obj.buildLine ?? ''}`;
};

function buildText(label: string, b: unknown, version?: string): string {
  if (!b || typeof b !== 'object') return `${label}: —\n`;
  const obj = b as {
    version?: string;
    buildLine?: string;
    kind?: string;
    commitSha?: string;
    buildId?: string;
    builtAtUtc?: string;
    revisionState?: string;
    source?: string;
    ciRunId?: string;
    ciRunAttempt?: string;
    packageTarget?: string;
    platform?: string;
    architecture?: string;
  };
  const lines = [`${label}: HNMO ${obj.version ?? version ?? '?'}`, `  ${obj.buildLine ?? ''}`];
  if (obj.kind === 'metadata') {
    lines.push(
      `  Commit: ${obj.commitSha ?? 'none (built without git)'}`,
      `  Build id: ${obj.buildId ?? ''}`,
      `  Built (UTC): ${obj.builtAtUtc ?? ''}`,
      `  State: ${obj.revisionState ?? ''}, source: ${obj.source ?? ''}${obj.ciRunId ? ` (run ${obj.ciRunId}, attempt ${obj.ciRunAttempt})` : ''}`,
      `  Target: ${obj.packageTarget ?? ''} (${obj.platform ?? ''}, ${obj.architecture ?? ''})`,
    );
  }
  return `${lines.join('\n')}\n`;
}

function renderBuild(): void {
  const u = buildStatus;
  if (!u) return;
  const inst = byId('buildInstalled');
  const run = byId('buildRunning');
  const avail = byId('buildAvailable');
  if (inst) inst.textContent = buildLine(u.installed, u.current);
  if (run) run.textContent = buildLine(u.running);
  if (avail) {
    avail.textContent = !u.latest
      ? copy('buildNoneOffered')
      : u.availableBuild
        ? buildLine(u.availableBuild, u.latest)
        : `HNMO ${u.latest} · ${copy('buildNotNamed')}`;
  }
}

async function refreshBuild(status?: typeof buildStatus): Promise<void> {
  try {
    buildStatus = status ?? (await api('/api/control/update'));
    renderBuild();
  } catch {
    // keep previous build text
  }
}

byId('btnCopyBuild')?.addEventListener('click', async () => {
  await refreshBuild();
  const u = buildStatus;
  if (!u) return;
  const text =
    buildText('Installed', u.installed, u.current) +
    buildText('Running', u.running) +
    (u.latest
      ? u.availableBuild
        ? buildText('Available', u.availableBuild, u.latest)
        : `Available: HNMO ${u.latest} (build not named by the update hub)\n`
      : 'Available: none offered\n');
  try {
    await navigator.clipboard.writeText(text);
    showMsg(copy('buildCopied'));
  } catch {
    const portInfo = byId('portInfo');
    if (portInfo) portInfo.textContent = text;
  }
});

byId('btnUpdates')?.addEventListener('click', async () => {
  try {
    const u = await api<{ latestTag?: string; publishedAtSydney?: string; isUpdateAvailable?: boolean; downloadUrl?: string; releaseNotes?: string }>('/api/control/updates');
    const install = await api<{ available?: boolean }>('/api/control/update?check=1');
    const btnApply = byId('btnApplyUpdate');
    if (btnApply) btnApply.hidden = !install.available;
    await refreshBuild(install as typeof buildStatus);
    const info = byId('updateInfo');
    if (info) {
      const link = /^https:\/\/[^\s]+$/.test(String(u.downloadUrl || '')) ? esc(u.downloadUrl) : '#';
      info.innerHTML = `<strong>${esc(u.latestTag)}</strong> (${esc(u.publishedAtSydney)}) — ${copy(u.isUpdateAvailable ? 'updateAvailable' : 'upToDate')} — <a href="${link}" target="_blank" rel="noopener">${copy('download')}</a><pre style="margin-top:8px">${esc(u.releaseNotes || '')}</pre>`;
    }
  } catch (e) {
    showMsg(e instanceof Error ? e.message : String(e), true);
  }
});

function renderHostUpdate(): void {
  const box = byId('hostUpdateBanner');
  const u = hostUpdate;
  if (!box) return;
  if (!u || !u.banner) {
    box.style.display = 'none';
    return;
  }
  const values = {
    latest: u.latest ?? '?',
    current: u.current ?? '?',
    when: u.scheduledLocal ?? '?',
    zone: u.timeZone ?? '',
    deadline: u.deadlineLocal ?? '?',
    reason: u.lastError ?? '?',
    attempts: u.attempts ?? 0,
  };
  const key = { countdown: 'hostUpdateCountdown', installing: 'hostUpdateInstalling', refused: 'hostUpdateRefused', failed: 'hostUpdateFailed' }[u.phase ?? ''] || 'hostUpdateScheduled';
  const textEl = byId('hostUpdateText');
  if (textEl) textEl.textContent = copy(key, values);
  box.classList.toggle('err', u.phase === 'refused' || u.phase === 'failed');
  const retryBtn = byId('btnHostUpdateRetry');
  if (retryBtn) retryBtn.hidden = !(u.phase === 'refused' || u.phase === 'failed');
  box.style.display = 'block';
}

async function refreshHostUpdate(): Promise<void> {
  try {
    hostUpdate = await api<HostUpdateStatus>('/api/control/host-update');
    renderHostUpdate();
  } catch {
    // keep banner text
  }
}

byId('btnHostUpdateRetry')?.addEventListener('click', () => {
  api<HostUpdateStatus>('/api/control/host-update/retry', 'POST')
    .then((u) => {
      hostUpdate = u;
      renderHostUpdate();
    })
    .catch((e: Error) => showMsg(e.message, true));
});

const DRIVE_RELATIVE_NAME_RE = /^(?:[A-Za-z0-9_-][A-Za-z0-9._-]*\.[A-Za-z][A-Za-z0-9_-]*|[A-Za-z_][A-Za-z0-9._-]+)$/;

function isDrivePrefixedPath(value: string): boolean {
  if (value.length < 2 || !/^[A-Za-z]:/.test(value)) return false;
  if (value.length === 2) return true;
  if (value[2] === ':') return false;
  if (value[2] === '/' || value[2] === '\\') return true;
  const rest = value.slice(2);
  return rest.includes('/') || rest.includes('\\') || DRIVE_RELATIVE_NAME_RE.test(rest);
}

function displayFolderName(raw: string): string {
  const trimmed = raw.trim().replace(/[\\/]+$/, '');
  if (!trimmed || /^[A-Za-z]:$/.test(trimmed)) return '?';
  if ((trimmed.startsWith('\\\\') || trimmed.startsWith('//')) && !/[\\/]/.test(trimmed.slice(2))) return '?';
  const lastSep = Math.max(trimmed.lastIndexOf('/'), trimmed.lastIndexOf('\\'));
  if (lastSep >= 0) return trimmed.slice(lastSep + 1) || '?';
  return isDrivePrefixedPath(trimmed) ? trimmed.slice(2) || '?' : trimmed;
}

async function refreshClientUpdate(): Promise<void> {
  const info = byId('clientUpdateInfo');
  if (!info) return;
  try {
    const data = await api<{
      filesDir?: string;
      stagedFileCount?: number;
      manifest?: { version?: string; minVersion?: string; brandName?: string; forceUpdate?: boolean; files?: unknown[]; publishedUtc?: string };
    }>('/api/control/client-update');
    const m = data.manifest;
    const rawFilesDir = data.filesDir || '';
    const trimmedFilesDir = rawFilesDir.trim();
    const hasFullPath = rawFilesDir.includes('/') || rawFilesDir.includes('\\') || isDrivePrefixedPath(trimmedFilesDir);
    const folderLabel = rawFilesDir ? displayFolderName(rawFilesDir) : '';
    const folderDetails = hasFullPath
      ? `<details class="small mt-1"><summary>${lang === 'vi' ? 'Hiện chi tiết' : 'Show details'}</summary><code>${esc(rawFilesDir)}</code></details>`
      : '';
    const folderLine = `<div>${lang === 'vi' ? 'Thư mục tệp' : 'Files folder'}: <code>${esc(folderLabel)}</code> (${Number(data.stagedFileCount || 0)} ${lang === 'vi' ? 'tệp' : 'files'})${folderDetails}</div>`;
    if (m) {
      (byId<HTMLInputElement>('cuVersion')!).value ||= m.version || '';
      (byId<HTMLInputElement>('cuMinVersion')!).value ||= m.minVersion || '';
      (byId<HTMLInputElement>('cuBrand')!).value ||= m.brandName || '';
      (byId<HTMLInputElement>('cuForce')!).checked = !!m.forceUpdate;
      info.innerHTML =
        folderLine +
        `<div>${lang === 'vi' ? 'Đã phát hành' : 'Published'}: <strong>${esc(m.version)}</strong> (${(m.files || []).length} ${lang === 'vi' ? 'tệp' : 'files'}, ${esc(m.publishedUtc || '')})</div>`;
    } else {
      info.innerHTML = folderLine + `<div>${lang === 'vi' ? 'Chưa phát hành manifest nào.' : 'No manifest published yet.'}</div>`;
    }
  } catch (e) {
    info.textContent = e instanceof Error ? e.message : String(e);
  }
}

byId('btnPublishClientUpdate')?.addEventListener('click', async () => {
  try {
    const version = byId<HTMLInputElement>('cuVersion')?.value.trim() ?? '';
    const minVersion = byId<HTMLInputElement>('cuMinVersion')?.value.trim() || null;
    const brandName = byId<HTMLInputElement>('cuBrand')?.value.trim() || null;
    const forceUpdate = !!byId<HTMLInputElement>('cuForce')?.checked;
    if (!version) {
      showMsg(lang === 'vi' ? 'Vui lòng nhập phiên bản.' : 'Please enter a version.', true);
      return;
    }
    const res = await api<{ manifest: { version: string; files?: unknown[] } }>('/api/control/client-update/publish', 'POST', {
      version,
      minVersion,
      forceUpdate,
      brandName,
    });
    showMsg(
      lang === 'vi'
        ? `Đã phát hành bản cập nhật client ${res.manifest.version} (${(res.manifest.files || []).length} tệp).`
        : `Published client update ${res.manifest.version} (${(res.manifest.files || []).length} files).`,
    );
    await refreshClientUpdate();
  } catch (e) {
    showMsg(e instanceof Error ? e.message : String(e), true);
  }
});

function setControlMainVisible(visible: boolean): void {
  document.querySelectorAll<HTMLElement>('.control-main-card').forEach((el) => {
    el.style.display = visible ? '' : 'none';
  });
}

async function refreshFirstRunProgress(): Promise<void> {
  const title = byId('firstRunProgressTitle');
  const bar = byId('firstRunProgressBar');
  const detail = byId('firstRunProgressDetail');
  if (!title || !bar) return;
  try {
    const res = await fetch('/starting/progress', { cache: 'no-store' });
    if (res.ok) {
      const p = (await res.json()) as { percent?: number; text?: string };
      const pct = Math.max(0, Math.min(99, Number(p.percent ?? lastStartingPercent) || 0));
      lastStartingPercent = pct;
      title.textContent = copy('firstRunStarting', { percent: pct });
      bar.style.width = `${pct}%`;
      if (detail && p.text) detail.textContent = p.text;
      return;
    }
  } catch {
    // keep last progress
  }
  title.textContent = copy('firstRunStarting', { percent: lastStartingPercent });
}

async function refreshHostAccount(): Promise<void> {
  const card = byId('hostAccountCard');
  const progressCard = byId('firstRunProgressCard');
  if (!card) return;
  try {
    const res = await fetch('/api/control/host-account', { cache: 'no-store' });
    if (!res.ok) throw new Error('host-account failed');
    const d = (await res.json()) as {
      adminUrl?: string;
      setupComplete?: boolean;
      hostAccountReady?: boolean;
      adminReachable?: boolean;
      databaseReady?: boolean;
      needsFirstAccount?: boolean;
    };
    card.dataset.adminUrl = d.adminUrl || '';
    const setupDone = Boolean(d.setupComplete || d.hostAccountReady || (d.adminReachable && d.databaseReady && !d.needsFirstAccount));
    const needsSetup = !setupDone;
    if (needsSetup && (!d.adminReachable || !d.databaseReady)) {
      if (progressCard) progressCard.style.display = 'block';
      card.style.display = 'none';
      setControlMainVisible(false);
      await refreshFirstRunProgress();
      return;
    }
    if (d.adminReachable && d.databaseReady && d.needsFirstAccount) {
      if (progressCard) progressCard.style.display = 'none';
      card.style.display = 'block';
      const haWait = byId('haWait');
      const haForm = byId('haForm');
      if (haWait) haWait.style.display = 'none';
      if (haForm) haForm.style.display = 'block';
      setControlMainVisible(false);
      return;
    }
    if (setupDone) {
      if (d.adminReachable) {
        const adminUrl = (d.adminUrl || 'http://127.0.0.1:8095').replace(/\/$/, '');
        location.replace(`${adminUrl}/server-control`);
        return;
      }
      if (progressCard) progressCard.style.display = 'none';
      card.style.display = 'none';
      setControlMainVisible(true);
      return;
    }
    if (progressCard) progressCard.style.display = 'block';
    card.style.display = 'none';
    setControlMainVisible(false);
    await refreshFirstRunProgress();
  } catch {
    if (progressCard) progressCard.style.display = 'block';
    card.style.display = 'none';
    setControlMainVisible(false);
    await refreshFirstRunProgress();
  }
}

const haDisclaimerCheck = byId<HTMLInputElement>('haDisclaimerCheck');
const haSubmitBtn = byId<HTMLButtonElement>('haSubmit');
if (haDisclaimerCheck && haSubmitBtn) {
  haDisclaimerCheck.onchange = () => {
    haSubmitBtn.disabled = !haDisclaimerCheck.checked;
  };
}

async function refreshWebsiteConnection(): Promise<void> {
  try {
    const res = await fetch('/portal/status', { cache: 'no-store' });
    const d = (await res.json()) as { ready?: boolean };
    wcConnectedState = !!d.ready;
    if (wcConnectedState && !wcRotateMode) {
      const msgEl = byId('wcMessage');
      if (msgEl) msgEl.style.display = 'none';
    }
    renderWebsiteConnection();
  } catch {
    wcConnectedState = false;
    renderWebsiteConnection();
  }
}

byId('btnWcReplace')?.addEventListener('click', () => {
  wcRotateMode = !wcRotateMode;
  const msgEl = byId('wcMessage');
  if (msgEl) msgEl.style.display = 'none';
  renderWebsiteConnection();
});

byId('wcForm')?.addEventListener('submit', async (event) => {
  event.preventDefault();
  const msg = byId('wcMessage')!;
  const input = byId<HTMLInputElement>('wcApiKey')!;
  const btn = byId<HTMLButtonElement>('wcSubmit')!;
  btn.disabled = true;
  try {
    const res = await fetch('/portal/setup', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ apiKey: input.value.trim(), rotate: wcRotateMode ? 'true' : 'false' }),
    });
    const data = (await res.json().catch(() => ({}))) as { saved?: boolean; message?: string; error?: string };
    if (res.ok && data.saved) {
      msg.textContent = copy('wcSaved');
      msg.className = 'msg';
      msg.style.display = 'block';
      input.value = '';
      wcRotateMode = false;
      wcConnectedState = true;
      renderWebsiteConnection();
      return;
    }
    msg.textContent = data.message || data.error || copy('wcSaveFailed');
    msg.className = 'msg err';
    msg.style.display = 'block';
  } catch {
    msg.textContent = copy('networkFailed');
    msg.className = 'msg err';
    msg.style.display = 'block';
  } finally {
    btn.disabled = false;
  }
});

byId('haForm')?.addEventListener('submit', async (event) => {
  event.preventDefault();
  if (hostAccountBusy) return;
  if (haDisclaimerCheck && !haDisclaimerCheck.checked) {
    showMsg(copy('haDisclaimerRequired'), true);
    return;
  }
  const name = byId<HTMLInputElement>('haName')!.value.trim();
  const passwordEl = byId<HTMLInputElement>('haPassword')!;
  const confirmEl = byId<HTMLInputElement>('haConfirm')!;
  const password = passwordEl.value;
  const confirmation = confirmEl.value;
  if (password.length < 12) {
    showMsg(copy('haShort'), true);
    return;
  }
  if (password !== confirmation) {
    showMsg(copy('haDifferent'), true);
    return;
  }
  const gameAddress = byId<HTMLInputElement>('cfgSetupGameAddress')?.value.trim() ?? '';
  const refreshRaw = byId<HTMLInputElement>('cfgSetupGameAddressRefresh')?.value.trim() ?? '';
  const refreshSeconds = refreshRaw ? Number(refreshRaw) : 300;
  if (refreshRaw && (!Number.isInteger(refreshSeconds) || (refreshSeconds !== 0 && (refreshSeconds < 30 || refreshSeconds > 86400)))) {
    showMsg(copy('haInvalidGameAddressRefresh'), true);
    return;
  }
  hostAccountBusy = true;
  try {
    const res = await fetch('/api/control/host-account', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        name,
        email: byId<HTMLInputElement>('haEmail')?.value.trim() ?? '',
        password,
        confirmation,
        disclaimerAccepted: true,
        disclaimerVersion: '2026-12-10',
        hostName: byId<HTMLInputElement>('haHostName')?.value.trim() ?? '',
        hostContact: byId<HTMLInputElement>('haHostContact')?.value.trim() ?? '',
        heardFrom: byId<HTMLSelectElement>('haHeardFrom')?.value ?? '',
        brandName: byId<HTMLInputElement>('haBrandName')?.value.trim() ?? '',
        brandDescription: byId<HTMLInputElement>('haBrandDesc')?.value.trim() ?? '',
        brandAccent: byId<HTMLInputElement>('haBrandAccent')?.value.trim() ?? '',
        language: lang,
        ...(gameAddress ? { gameAddress, gameAddressRefreshSeconds: refreshSeconds } : {}),
      }),
    }).catch(() => null);
    const data = res
      ? ((await res.json().catch(() => ({}))) as { websiteConnection?: string; signInToken?: string; status?: string; brandSaved?: boolean; message?: string })
      : {};
    passwordEl.value = '';
    confirmEl.value = '';
    if (res && res.ok) {
      const adminUrl = (byId('hostAccountCard')?.dataset.adminUrl || 'http://127.0.0.1:8095').replace(/\/$/, '');
      const site = { created: 'haWebsiteCreated', kept: 'haWebsiteKept' }[data.websiteConnection ?? ''] || 'haWebsiteManual';
      const brandNotice = data.brandSaved === false ? ` (${copy('haBrandSaveFailed')})` : '';
      showMsg(copy(site) + brandNotice, site === 'haWebsiteManual' || data.brandSaved === false);
      const targetUrl = data.signInToken
        ? `${adminUrl}/api/host-setup/auto-signin?token=${encodeURIComponent(data.signInToken)}`
        : `${adminUrl}/login?user=${encodeURIComponent(name)}`;
      setTimeout(() => {
        location.href = targetUrl;
      }, (site === 'haWebsiteManual' || data.brandSaved === false) ? 15000 : 1200);
      return;
    }
    const keys: Record<string, string> = {
      InvalidName: 'haInvalidName',
      InvalidEmail: 'haInvalidEmail',
      WeakPassword: 'haShort',
      PasswordsDiffer: 'haDifferent',
      DisclaimerRequired: 'haDisclaimerRequired',
      NotAllowed: 'haExists',
      DatabaseNotReady: 'haNotReady',
      RateLimited: 'haRate',
      InvalidGameAddress: 'haInvalidGameAddress',
      InvalidGameAddressRefresh: 'haInvalidGameAddressRefresh',
    };
    showMsg(data.status === 'InvalidBrand' && data.message ? data.message : copy(keys[data.status ?? ''] || 'haFailed'), true);
    void refreshHostAccount();
  } finally {
    hostAccountBusy = false;
  }
});

applyLang();
void refresh();
void refreshBuild();
void refreshHostAccount();
void refreshClientUpdate();
void refreshWebsiteConnection();
void refreshHostUpdate();
void refreshTunnel();
setInterval(() => void refreshHostUpdate(), 60000);
setInterval(() => void refreshHostAccount(), 4000);
setInterval(() => void refreshWebsiteConnection(), 4000);
setInterval(() => void refreshTunnel(), 6000);
setInterval(() => void refresh(), 4000);

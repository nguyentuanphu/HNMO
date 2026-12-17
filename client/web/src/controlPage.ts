import { claimHostFromHash } from './hostClaim.js';

claimHostFromHash();

type Locale = 'en' | 'vi' | 'de' | 'zh';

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
    hasDiscordWebhook?: boolean;
    unacknowledgedCount: number;
    incidents?: CrashIncident[];
  };
  backups?: Array<{ fileName: string; createdSydney: string; sizeBytes: number }>;
  backupTotalBytes?: number;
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
    lblCrashDiscord: 'Crash Discord webhook (optional)',
    crashHistoryTitle: 'Recent Crash Watch Incidents (Sydney time)',
    colExit: 'Exit',
    colSummary: 'Summary',
  },
  vi: {
    btnAckCrash: 'Đã xem cảnh báo',
    lblAutoRestartCrash: 'Tự khởi động lại khi sập',
    lblMaxRestartsHour: 'Số lần khởi động lại/giờ',
    lblCrashDelay: 'Độ trễ khởi động lại (giây)',
    lblCrashDiscord: 'Discord webhook báo sập (tùy chọn)',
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
  de: {
    title: 'Serversteuerung',
    helpTitle: 'Bedienung',
    helpBody: 'Diese Seite verwaltet Dienste, Sicherungen und Updates auf dem Hostcomputer.',
    wizardTitle: 'Ersteinrichtung',
    wizardHint: 'Starten Sie HNMO und erstellen Sie das Host-Konto auf dieser Seite (erscheint, sobald die Datenbank bereit ist). Die Website-Verbindung (Registrierung und Anmeldung der Spieler) wird zusammen mit dem Konto angelegt. Nur wenn diese Seite meldet, dass sie fehlt: Admin-Panel öffnen, API keys, einen Administrator-Schlüssel erstellen und auf dieser Seite (/control) im Bereich Website-Verbindung einfügen.',
    gameNameLabel: 'Spielname',
    pubAddrLabel: 'Öffentliche Adresse',
    langLabel: 'Sprache',
    wizSaveStart: 'Speichern und Dienste starten',
    statusTitle: 'Dienste und Aktionen',
    svcDb: 'Datenbank',
    svcServer: 'Spielserver',
    svcClassic: 'Klassischer Windows-Client (Firewall-Port öffnen)',
    svcWeb: 'Webspiel',
    svcAdmin: 'Admin-Panel',
    adminPathLabel: 'Privater Website-Pfad zum Admin-Panel:',
    btnStart: 'Starten',
    btnStop: 'Stoppen',
    btnRestart: 'Neustarten',
    btnOpenGame: 'Spiel öffnen',
    btnOpenAdmin: 'Admin-Panel öffnen',
    systemTitle: 'Autostart und Systemdienst',
    backupTitle: 'Sicherung und Wiederherstellung (Sydney)',
    backupPrivate: "Backups hold secrets: the admin panel's keys, the admin sign-in codes, the e-mail password and the payment test keys. Keep backup files private and don't share or upload them anywhere public.",
    restoreIdTitle: 'This backup comes from another HNMO folder',
    restoreIdLegend: 'Which server identity should this folder use? Choose one each time.',
    restoreIdTake: "Move the server here: use the backup's identity",
    restoreIdTakeHelp: "This folder becomes the old server: the HNMO hub and the licence's folder limit count it as the same server, wherever this folder is. Choose this when you move the server here. If the old folder runs too, both count as one server.",
    restoreIdKeep: "Keep this folder's own identity",
    restoreIdKeepHelp: 'Only the data comes over. This folder keeps its own identity and hub records and stays a different server from the old one. Choose this when the old folder keeps running.',
    restoreIdCancel: 'Cancel',
    restoreIdConfirm: 'Restore',
    diskTitle: 'Speicherplatz und Datenbankwartung',
    btnVacuum: 'PostgreSQL VACUUM ANALYZE ausführen',
    retentionTitle: 'Aufbewahrung von Protokollen und Sicherungen',
    lblMaxLogDays: 'Protokollaufbewahrung (Tage)',
    lblMaxLogMb: 'Maximale Protokollgröße (MB)',
    lblDbDays: 'Aufbewahrung von Datenbankprotokollen (Tage)',
    lblLowDiskMb: 'Speicherwarnung unter (MB)',
    lblKeepDaily: 'Tägliche Sicherungen',
    lblKeepWeekly: 'Wöchentliche Sicherungen',
    lblKeepMonthly: 'Monatliche Sicherungen',
    lblVacuumHours: 'VACUUM-Intervall (Stunden)',
    btnSaveMaint: 'Aufbewahrung speichern',
    btnBackup: 'Jetzt sichern',
    colFile: 'Datei',
    colTime: 'Erstellt (Sydney)',
    colSize: 'Größe',
    updatesTitle: 'Updates',
    btnCheckUpdates: 'Nach Updates suchen',
    clientUpdateTitle: 'Desktop-Client-Updates',
    clientUpdateHint: 'Legen Sie zu verteilende Dateien in den folgenden Ordner und veröffentlichen Sie dann ein Manifest für Ihren eigenen Launcher.',
    lblClientVersion: 'Version',
    lblClientMinVersion: 'Mindestversion',
    lblClientBrand: 'Markenname',
    lblClientForce: 'Update erzwingen (ältere Versionen blockieren)',
    btnPublishClientUpdate: 'Client-Update veröffentlichen',
    tailscaleTitle: 'Auf iPhone / Tailscale spielen',
    tailscaleHint: 'Öffnen Sie diesen Link auf Ihrem iPhone (mit aktiviertem Tailscale) oder scannen Sie den QR-Code:',
    btnCopyTailscale: 'Link kopieren',
    tunnelTitle: 'Öffentlicher Web-Link (Cloudflare Tunnel)',
    tunnelHint: 'Web-Portal + /relay über HTTPS freigeben (erfordert cloudflared).',
    tunnelModeLabel: 'Tunnel-Modus',
    tunnelModeQuick: 'Quick Tunnel (trycloudflare.com)',
    tunnelModeNamed: 'Named Tunnel (Token)',
    tunnelTokenLabel: 'Tunnel-Token',
    tunnelUrlLabel: 'Öffentliche Domain (optional)',
    btnTunnelStart: 'Tunnel starten',
    btnTunnelStop: 'Tunnel stoppen',
    btnCopyTunnel: 'URL kopieren',
    logsTitle: 'Protokolle anzeigen, durchsuchen und herunterladen',
    btnSearchLogs: 'Suchen',
    btnDownloadLog: 'Herunterladen',
    btnAckCrash: 'Hinweis bestätigen',
    lblAutoRestartCrash: 'Automatischer Neustart bei Absturz',
    lblMaxRestartsHour: 'Maximale Neustarts pro Stunde',
    lblCrashDelay: 'Neustartverzögerung (Sekunden)',
    lblCrashDiscord: 'Discord-Webhook bei Absturz (optional)',
    crashHistoryTitle: 'Letzte Abstürze (Sydney)',
    colExit: 'Exitcode',
    colSummary: 'Zusammenfassung',
  },
  zh: {
    title: '服务器控制',
    helpTitle: '使用说明',
    helpBody: '此页面用于在主机上管理服务、备份和更新。',
    wizardTitle: '首次设置',
    wizardHint: '启动 HNMO 后，在本页创建主机账户（数据库就绪后显示）。网站连接（玩家注册和登录）会随账户一起创建。仅当本页提示未创建时：打开管理面板，进入 API keys，创建 Administrator 密钥，并粘贴到本页（/control）的网站连接卡片中。',
    gameNameLabel: '游戏名称',
    pubAddrLabel: '公开地址',
    langLabel: '语言',
    wizSaveStart: '保存并启动服务',
    statusTitle: '服务与操作',
    svcDb: '数据库',
    svcServer: '游戏服务器',
    svcClassic: '经典 Windows 客户端（需开放防火墙端口）',
    svcWeb: '网页游戏',
    svcAdmin: '管理面板',
    adminPathLabel: '管理面板的私有网站路径：',
    btnStart: '启动',
    btnStop: '停止',
    btnRestart: '重启',
    btnOpenGame: '打开游戏',
    btnOpenAdmin: '打开管理面板',
    systemTitle: '自动启动与系统服务',
    backupTitle: '备份与恢复（悉尼时间）',
    backupPrivate: "Backups hold secrets: the admin panel's keys, the admin sign-in codes, the e-mail password and the payment test keys. Keep backup files private and don't share or upload them anywhere public.",
    restoreIdTitle: 'This backup comes from another HNMO folder',
    restoreIdLegend: 'Which server identity should this folder use? Choose one each time.',
    restoreIdTake: 'Move the server here: use the backup\'s identity',
    restoreIdTakeHelp: 'This folder becomes the old server: the HNMO hub and the licence\'s folder limit count it as the same server, wherever this folder is. Choose this when you move the server here. If the old folder runs too, both count as one server.',
    restoreIdKeep: 'Keep this folder\'s own identity',
    restoreIdKeepHelp: 'Only the data comes over. This folder keeps its own identity and hub records and stays a different server from the old one. Choose this when the old folder keeps running.',
    restoreIdCancel: 'Cancel',
    restoreIdConfirm: 'Restore',
    diskTitle: '磁盘空间与数据库维护',
    btnVacuum: '运行 PostgreSQL VACUUM ANALYZE',
    retentionTitle: '日志与备份保留设置',
    lblMaxLogDays: '日志保留天数',
    lblMaxLogMb: '日志大小上限（MB）',
    lblDbDays: '数据库日志保留天数',
    lblLowDiskMb: '磁盘空间警告阈值（MB）',
    lblKeepDaily: '保留每日备份数',
    lblKeepWeekly: '保留每周备份数',
    lblKeepMonthly: '保留每月备份数',
    lblVacuumHours: 'VACUUM 间隔（小时）',
    btnSaveMaint: '保存保留设置',
    btnBackup: '立即备份',
    colFile: '文件',
    colTime: '创建时间（悉尼）',
    colSize: '大小',
    updatesTitle: '更新',
    btnCheckUpdates: '检查更新',
    clientUpdateTitle: '桌面客户端更新',
    clientUpdateHint: '将要分发的文件放入下方文件夹，然后为您的自定义启动器发布清单。',
    lblClientVersion: '版本',
    lblClientMinVersion: '最低版本',
    lblClientBrand: '品牌名称',
    lblClientForce: '强制更新（阻止旧版本）',
    btnPublishClientUpdate: '发布客户端更新',
    tailscaleTitle: '在 iPhone / Tailscale 上游玩',
    tailscaleHint: '在连接 Tailscale 的 iPhone 上打开此链接或扫描二维码：',
    btnCopyTailscale: '复制链接',
    tunnelTitle: '公共网页链接（Cloudflare Tunnel）',
    tunnelHint: '通过 HTTPS 公开网页门户和 /relay，无需端口转发（需要 cloudflared）。',
    tunnelModeLabel: '隧道模式',
    tunnelModeQuick: 'Quick Tunnel（临时 trycloudflare.com）',
    tunnelModeNamed: 'Named Tunnel（令牌）',
    tunnelTokenLabel: '隧道令牌',
    tunnelUrlLabel: '公共域名（可选）',
    btnTunnelStart: '开启隧道',
    btnTunnelStop: '停止隧道',
    btnCopyTunnel: '复制链接',
    logsTitle: '查看、搜索或下载日志',
    btnSearchLogs: '搜索',
    btnDownloadLog: '下载',
    btnAckCrash: '确认通知',
    lblAutoRestartCrash: '崩溃后自动重启',
    lblMaxRestartsHour: '每小时最多重启次数',
    lblCrashDelay: '重启延迟（秒）',
    lblCrashDiscord: '崩溃通知 Discord Webhook（可选）',
    crashHistoryTitle: '最近的崩溃（悉尼时间）',
    colExit: '退出代码',
    colSummary: '摘要',
  },
};

const consoleCopy: Record<Locale, string[]> = {
  en: ['Apply update', 'Stop launcher', 'Check ports', 'Continue? Players may be disconnected.', 'Listening', 'Free'],
  vi: ['Cài bản cập nhật', 'Dừng trình khởi chạy', 'Kiểm tra cổng', 'Tiếp tục? Người chơi có thể bị ngắt kết nối.', 'Đang lắng nghe', 'Trống'],
  de: ['Update installieren', 'Startprogramm stoppen', 'Ports prüfen', 'Fortfahren? Spieler können getrennt werden.', 'Aktiv', 'Frei'],
  zh: ['安装更新', '停止启动器', '检查端口', '继续？玩家可能会断开连接。', '监听中', '空闲'],
};

const dynamicCopy: Record<string, [string, string, string, string]> = {
  haTitle: ['Create the host account', 'Tạo tài khoản chủ máy chủ', 'Host-Konto erstellen', '创建主机账户'],
  haHint: [
    'This account signs in to the admin panel. Nothing is made for you: choose a name and a password of 12 or more characters. The e-mail stays private on this computer (only for password resets); no mail is sent to check it.',
    'Tài khoản này đăng nhập vào trang quản trị. Không có mật khẩu mặc định: hãy chọn tên và mật khẩu từ 12 ký tự. E-mail được giữ riêng trên máy này (chỉ để đặt lại mật khẩu); không có thư xác nhận nào được gửi.',
    'Mit diesem Konto melden Sie sich im Admin-Panel an. Es gibt kein Standardpasswort: Wählen Sie einen Namen und ein Passwort mit mindestens 12 Zeichen. Die E-Mail bleibt privat auf diesem Computer (nur für Passwort-Rücksetzungen); es wird keine Prüfmail gesendet.',
    '此账户用于登录管理面板。没有默认密码：请选择名称和至少 12 个字符的密码。电子邮件仅保存在本机（仅用于重置密码），不会发送验证邮件。',
  ],
  haWait: [
    'The database is starting. This takes a few minutes the first time; the form appears when it is ready.',
    'Cơ sở dữ liệu đang khởi động. Lần đầu mất vài phút; biểu mẫu sẽ hiện khi sẵn sàng.',
    'Die Datenbank startet. Beim ersten Mal dauert das einige Minuten; das Formular erscheint, sobald sie bereit ist.',
    '数据库正在启动。首次需要几分钟；就绪后将显示表单。',
  ],
  firstRunStarting: ['Starting HNMO… {percent}%', 'Đang khởi động HNMO… {percent}%', 'HNMO wird gestartet… {percent}%', '正在启动 HNMO… {percent}%'],
  haName: ['Name', 'Tên', 'Name', '名称'],
  haEmail: ['E-mail (private)', 'E-mail (riêng tư)', 'E-Mail (privat)', '电子邮件（私密）'],
  haPassword: ['Password (12 or more characters)', 'Mật khẩu (từ 12 ký tự)', 'Passwort (mindestens 12 Zeichen)', '密码（至少 12 个字符）'],
  haConfirm: ['Password again', 'Nhập lại mật khẩu', 'Passwort wiederholen', '再次输入密码'],
  haHostName: ['Host name (optional)', 'Tên chủ máy chủ (tuỳ chọn)', 'Host-Name (optional)', '主机名称（可选）'],
  haHostContact: ['Contact (optional, Discord/Telegram/e-mail)', 'Liên hệ (tuỳ chọn, Discord/Telegram/e-mail)', 'Kontakt (optional, Discord/Telegram/E-Mail)', '联系方式（可选，Discord/Telegram/邮箱）'],
  haHeardFrom: ['How did you hear about HNMO? (optional)', 'Bạn biết đến HNMO qua đâu? (tuỳ chọn)', 'Wie haben Sie von HNMO erfahren? (optional)', '您是如何知道 HNMO 的？（可选）'],
  haHeardFromNone: ['Prefer not to say', 'Không muốn trả lời', 'Keine Angabe', '不愿透露'],
  haHeardFromFb: ['Facebook', 'Facebook', 'Facebook', 'Facebook'],
  haHeardFromYt: ['YouTube', 'YouTube', 'YouTube', 'YouTube'],
  haHeardFromGoogle: ['Google', 'Google', 'Google', 'Google'],
  haHeardFromFriend: ['Friend / word of mouth', 'Bạn bè / người quen giới thiệu', 'Freunde / Empfehlung', '朋友推荐'],
  haHeardFromOther: ['Other', 'Khác', 'Andere', '其他'],
  haPrivacyNote: [
    'Privacy: your e-mail stays on this computer. If you pick an answer for “How did you hear about HNMO?”, only that tag (together with your optional host name/contact and basic server info) is sent in the one-time setup report.',
    'Quyền riêng tư: e-mail được giữ trên máy này. Nếu bạn chọn câu trả lời cho mục “Bạn biết đến HNMO qua đâu?”, chỉ thẻ nguồn đó (cùng tên/liên hệ tuỳ chọn và thông tin máy chủ cơ bản) được gửi trong báo cáo cài đặt một lần.',
    'Datenschutz: Ihre E-Mail bleibt auf diesem Computer. Wenn Sie eine Antwort auf „Wie haben Sie von HNMO erfahren?“ wählen, wird nur dieses Tag (zusammen mit optionalem Host-Namen/Kontakt und grundlegenden Serverdaten) im einmaligen Einrichtungsbericht gesendet.',
    '隐私说明：您的电子邮件仅保存在本机。如果您选择了“您是如何知道 HNMO 的？”选项，只有该标签（连同可选的主机名称/联系方式和基本服务器信息）会随一次性安装报告发送。',
  ],
  haSubmit: ['Create account and open the admin panel', 'Tạo tài khoản và mở trang quản trị', 'Konto erstellen und Admin-Panel öffnen', '创建账户并打开管理面板'],
  haDifferent: ['The two passwords differ.', 'Hai mật khẩu không giống nhau.', 'Die Passwörter stimmen nicht überein.', '两次输入的密码不一致。'],
  haShort: ['The password needs 12 or more characters.', 'Mật khẩu cần từ 12 ký tự.', 'Das Passwort braucht mindestens 12 Zeichen.', '密码至少需要 12 个字符。'],
  haInvalidName: ['The name needs 3 to 100 characters.', 'Tên cần từ 3 đến 100 ký tự.', 'Der Name braucht 3 bis 100 Zeichen.', '名称需要 3 到 100 个字符。'],
  haInvalidEmail: ["That doesn't look like an e-mail address.", 'Đây không giống địa chỉ e-mail.', 'Das sieht nicht nach einer E-Mail-Adresse aus.', '这不像是电子邮件地址。'],
  haExists: [
    'An admin account exists already. Sign in to the admin panel; a lost password is reset with start-hnmo.sh --reset-admin-password.',
    'Đã có tài khoản quản trị. Hãy đăng nhập trang quản trị; mật khẩu bị mất được đặt lại bằng start-hnmo.sh --reset-admin-password.',
    'Es gibt bereits ein Admin-Konto. Melden Sie sich im Admin-Panel an; ein verlorenes Passwort wird mit start-hnmo.sh --reset-admin-password zurückgesetzt.',
    '管理员账户已存在。请登录管理面板；丢失的密码可用 start-hnmo.sh --reset-admin-password 重置。',
  ],
  haNotReady: ["The database isn't ready yet. Wait a moment and try again.", 'Cơ sở dữ liệu chưa sẵn sàng. Hãy chờ một chút rồi thử lại.', 'Die Datenbank ist noch nicht bereit. Bitte kurz warten und erneut versuchen.', '数据库尚未就绪。请稍等再试。'],
  haRate: ['Too many tries. Wait a minute.', 'Thử quá nhiều lần. Hãy chờ một phút.', 'Zu viele Versuche. Bitte eine Minute warten.', '尝试次数过多。请等待一分钟。'],
  haDisclaimer: [
    'HNMO Developments only develops the HNMO software. You, the host, run this server. For anything about the game – accounts, characters, items, payments, events, rules, complaints or anything else – your players must contact you, not HNMO Developments. HNMO Developments does not manage accounts, take payments, or answer for how any server is run.',
    'HNMO Developments chỉ phát triển phần mềm HNMO. Bạn – chủ máy chủ (host) – vận hành máy chủ này. Mọi vấn đề liên quan đến trò chơi – tài khoản, nhân vật, vật phẩm, nạp thẻ, sự kiện, luật chơi, khiếu nại và mọi việc khác – người chơi phải liên hệ bạn, không phải HNMO Developments. HNMO Developments không quản lý tài khoản, không nhận thanh toán và không chịu trách nhiệm về hoạt động của từng máy chủ.',
    'HNMO Developments only develops the HNMO software. You, the host, run this server. For anything about the game – accounts, characters, items, payments, events, rules, complaints or anything else – your players must contact you, not HNMO Developments. HNMO Developments does not manage accounts, take payments, or answer for how any server is run.',
    'HNMO Developments only develops the HNMO software. You, the host, run this server. For anything about the game – accounts, characters, items, payments, events, rules, complaints or anything else – your players must contact you, not HNMO Developments. HNMO Developments does not manage accounts, take payments, or answer for how any server is run.',
  ],
  haDisclaimerCheck: ['I have read and accept this', 'Tôi đã đọc và đồng ý', 'I have read and accept this', 'I have read and accept this'],
  haDisclaimerRequired: ['Please read and accept the host responsibility notice first.', 'Vui lòng đọc và đánh dấu đồng ý thông báo trách nhiệm chủ máy chủ trước.', 'Please read and accept the host responsibility notice first.', 'Please read and accept the host responsibility notice first.'],
  wcTitle: ['Website connection', 'Kết nối trang web', 'Website connection', 'Website connection'],
  wcConnected: ['Connected', 'Đã kết nối', 'Connected', 'Connected'],
  wcNotConnected: ['Not connected', 'Chưa kết nối', 'Not connected', 'Not connected'],
  wcReplace: ['Replace key', 'Thay khóa', 'Replace key', 'Replace key'],
  wcIntro: ['The website connection is normally made when the host account is created. If it is missing or you want a new key:', 'Kết nối trang web thường được tạo cùng lúc với tài khoản chủ máy chủ. Nếu chưa có hoặc bạn muốn đổi khóa mới:', 'The website connection is normally made when the host account is created. If it is missing or you want a new key:', 'The website connection is normally made when the host account is created. If it is missing or you want a new key:'],
  wcStep1: ['Open the admin panel from the button above and sign in.', 'Mở trang quản trị từ nút phía trên và đăng nhập.', 'Open the admin panel from the button above and sign in.', 'Open the admin panel from the button above and sign in.'],
  wcStep2: ['Open API keys, create a key with the Operator + CashShop (Administrator) role, and copy it.', 'Mở mục API keys, tạo khóa với quyền Administrator rồi sao chép.', 'Open API keys, create a key with the Operator + CashShop (Administrator) role, and copy it.', 'Open API keys, create a key with the Operator + CashShop (Administrator) role, and copy it.'],
  wcStep3: ['Paste the key below and save. This only works on the host computer.', 'Dán khóa vào ô bên dưới và lưu. Thao tác này chỉ hoạt động trên máy chủ.', 'Paste the key below and save. This only works on the host computer.', 'Paste the key below and save. This only works on the host computer.'],
  wcKeyLabel: ['API key', 'Khóa API', 'API key', 'API key'],
  wcSave: ['Save the key', 'Lưu khóa', 'Save the key', 'Save the key'],
  wcSaved: ['Saved. Registration is ready.', 'Đã lưu. Có thể đăng ký tài khoản.', 'Saved. Registration is ready.', 'Saved. Registration is ready.'],
  wcSaveFailed: ['Could not save the API key.', 'Không lưu được khóa API.', 'Could not save the API key.', 'Could not save the API key.'],
  haFailed: ['The account could not be created. The server log says why.', 'Không tạo được tài khoản. Nhật ký máy chủ cho biết lý do.', 'Das Konto konnte nicht erstellt werden. Das Server-Protokoll nennt den Grund.', '无法创建账户。服务器日志会说明原因。'],
  databasePort: ['Database port', 'Cổng cơ sở dữ liệu', 'Datenbank-Port', '数据库端口'],
  connectPort: ['Connect server port', 'Cổng máy chủ kết nối', 'Verbindungsserver-Port', '连接服务器端口'],
  adminPort: ['Admin port', 'Cổng quản trị', 'Admin-Port', '管理端口'],
  webPort: ['Web port', 'Cổng web', 'Web-Port', '网页端口'],
  adminOff: ['off (the admin panel opens only on this computer)', 'tắt (trang quản trị chỉ mở trên máy này)', 'aus (das Adminpanel ist nur auf diesem Computer erreichbar)', '关闭（管理面板仅可在此计算机上访问）'],
  autoStart: ['Start the server when this computer starts: {setting}', 'Tự khởi động máy chủ cùng máy tính: {setting}', 'Server beim Start dieses Computers starten: {setting}', '随此计算机启动服务器：{setting}'],
  on: ['ON', 'Bật', 'Ein', '开启'],
  buildInstalled: ['Installed', 'Đã cài', 'Installed', 'Installed'],
  buildRunning: ['Running', 'Đang chạy', 'Running', 'Running'],
  buildAvailable: ['Available', 'Bản mới', 'Available', 'Available'],
  copyBuild: ['Copy build info', 'Sao chép thông tin bản dựng', 'Copy build info', 'Copy build info'],
  buildCopied: ['Build info copied.', 'Đã sao chép thông tin bản dựng.', 'Build info copied.', 'Build info copied.'],
  buildNotNamed: ['the update hub does not name its build', 'máy chủ cập nhật không ghi bản dựng', 'the update hub does not name its build', 'the update hub does not name its build'],
  buildNoneOffered: ['none offered (Check for updates)', 'chưa có (bấm Kiểm tra cập nhật)', 'none offered (Check for updates)', 'none offered (Check for updates)'],
  off: ['OFF', 'Tắt', 'Aus', '关闭'],
  removeService: ['Remove system service', 'Gỡ bỏ dịch vụ hệ thống', 'Systemdienst entfernen', '移除系统服务'],
  installService: ['Install as a service', 'Cài làm dịch vụ hệ thống', 'Als Systemdienst installieren', '安装为系统服务'],
  diskSummary: ['Drive ({root}): Free {free} / {total} | save/: {save} (logs: {logs}, backups: {backups}, DB: {db})', 'Ổ đĩa ({root}): Trống {free} / {total} | save/: {save} (nhật ký: {logs}, sao lưu: {backups}, CSDL: {db})', 'Laufwerk ({root}): Frei {free} / {total} | save/: {save} (Protokolle: {logs}, Sicherungen: {backups}, DB: {db})', '磁盘（{root}）：可用 {free} / {total} | save/：{save}（日志：{logs}，备份：{backups}，数据库：{db}）'],
  lowDisk: ['Warning: Low free disk space (< {limit} MB)!', 'Cảnh báo: Dung lượng ổ đĩa trống thấp (< {limit} MB)!', 'Warnung: Wenig freier Speicherplatz (< {limit} MB)!', '警告：磁盘可用空间不足（< {limit} MB）！'],
  lastBackup: ['Last auto backup: {time}', 'Sao lưu tự động gần nhất: {time}', 'Letzte automatische Sicherung: {time}', '上次自动备份：{time}'],
  savedWebhook: ['(saved — enter new URL to replace)', '(đã lưu, nhập URL mới để thay thế)', '(gespeichert, zum Ersetzen neue URL eingeben)', '（已保存，输入新 URL 以替换）'],
  crashAlert: ['Crash Watch Alert ({count} unacknowledged) — {time} Sydney', 'Cảnh báo sự cố ({count} chưa xác nhận) — {time} giờ Sydney', 'Absturzwarnung ({count} unbestätigt) – {time} Sydney', '崩溃警报（{count} 条未确认）— {time} 悉尼时间'],
  noCrashes: ['No unexpected server crashes recorded.', 'Chưa ghi nhận sự cố sập máy chủ nào.', 'Keine unerwarteten Serverabstürze erfasst.', '未记录到意外的服务器崩溃。'],
  crashRestart: ['Server exited unexpectedly (code {code}). Restart in {seconds} s.', 'Máy chủ thoát bất ngờ (mã {code}). Khởi động lại sau {seconds} giây.', 'Server unerwartet beendet (Code {code}). Neustart in {seconds} s.', '服务器意外退出（代码 {code}）。{seconds} 秒后重启。'],
  crashStopped: ['Server exited unexpectedly (code {code}). Automatic restart was not scheduled.', 'Máy chủ thoát bất ngờ (mã {code}). Không có lịch tự khởi động lại.', 'Server unerwartet beendet (Code {code}). Kein automatischer Neustart geplant.', '服务器意外退出（代码 {code}）。未安排自动重启。'],
  archives: ['{count} archives · {size}', '{count} bản sao lưu · {size}', '{count} Archive · {size}', '{count} 个备份 · {size}'],
  retention: ['{daily} daily / {weekly} weekly / {monthly} monthly', '{daily} theo ngày / {weekly} theo tuần / {monthly} theo tháng', '{daily} täglich / {weekly} wöchentlich / {monthly} monatlich', '每日 {daily} / 每周 {weekly} / 每月 {monthly}'],
  restore: ['Restore', 'Khôi phục', 'Wiederherstellen', '恢复'],
  restoreIdIntro: ['"{file}" was made in another HNMO folder. Current save/database data here will be overwritten.', '"{file}" được tạo ở một thư mục HNMO khác. Dữ liệu lưu/cơ sở dữ liệu hiện tại ở đây sẽ bị ghi đè.', '"{file}" was made in another HNMO folder. Current save/database data here will be overwritten.', '"{file}" was made in another HNMO folder. Current save/database data here will be overwritten.'],
  installIdChoiceRequired: ['This backup comes from another HNMO folder: choose which server identity to use.', 'Bản sao lưu này đến từ thư mục HNMO khác: hãy chọn danh tính máy chủ.', 'This backup comes from another HNMO folder: choose which server identity to use.', 'This backup comes from another HNMO folder: choose which server identity to use.'],
  installIdChoiceInvalid: ["The identity choice wasn't understood: pick one of the two options again.", 'Không hiểu lựa chọn danh tính: hãy chọn lại một trong hai mục.', "The identity choice wasn't understood: pick one of the two options again.", "The identity choice wasn't understood: pick one of the two options again."],
  restoredDatabase: ['Backup and database restored. Start the server to play.', 'Đã khôi phục bản sao lưu và cơ sở dữ liệu. Hãy khởi động máy chủ để chơi.', 'Sicherung und Datenbank wiederhergestellt. Starten Sie den Server, um zu spielen.', '备份和数据库已恢复。启动服务器后即可游玩。'],
  restoredFiles: ['Save files restored. Start the server to use the restored save.', 'Đã khôi phục tệp lưu. Hãy khởi động máy chủ để dùng bản đã khôi phục.', 'Speicherdateien wiederhergestellt. Starten Sie den Server, um sie zu verwenden.', '存档文件已恢复。请启动服务器以使用恢复的存档。'],
  allLogs: ['All logs', 'Tất cả nhật ký', 'Alle Protokolle', '所有日志'],
  searchLogs: ['Search logs...', 'Tìm trong nhật ký...', 'Protokolle durchsuchen…', '搜索日志…'],
  vacuumComplete: ['VACUUM ANALYZE complete.', 'Đã chạy xong VACUUM ANALYZE.', 'VACUUM ANALYZE abgeschlossen.', 'VACUUM ANALYZE 已完成。'],
  retentionSaved: ['Retention settings saved.', 'Đã lưu cài đặt lưu trữ.', 'Aufbewahrungseinstellungen gespeichert.', '保留设置已保存。'],
  crashesAcknowledged: ['Crash notices acknowledged.', 'Đã xác nhận cảnh báo sự cố.', 'Absturzwarnungen bestätigt.', '已确认崩溃通知。'],
  haWebsiteCreated: ['The account was created, and the website connection too: players can register and sign in at once. Opening the admin panel...', 'Đã tạo tài khoản và cả kết nối cho trang web: người chơi đăng ký, đăng nhập được ngay. Đang mở trang quản trị...', 'Das Konto wurde angelegt, ebenso die Website-Verbindung: Spieler können sich sofort registrieren und anmelden. Admin-Panel wird geöffnet…', '账户已创建，网站连接也已创建：玩家可立即注册和登录。正在打开管理面板…'],
  haWebsiteKept: ['The account was created. The website already had a key (save/api-key.txt); it was kept. Opening the admin panel...', 'Đã tạo tài khoản. Trang web đã có khóa (save/api-key.txt) nên được giữ nguyên. Đang mở trang quản trị...', 'Das Konto wurde angelegt. Die Website hatte bereits einen Schlüssel (save/api-key.txt); er wurde beibehalten. Admin-Panel wird geöffnet…', '账户已创建。网站已有密钥（save/api-key.txt），已保留。正在打开管理面板…'],
  haWebsiteManual: ['The account was created, but the website connection could not be made. In the admin panel open API keys, create an Operator + CashShop key and paste it in the Website connection card on /control.', 'Đã tạo tài khoản nhưng chưa tạo được kết nối cho trang web. Trong trang quản trị, mở API keys, tạo khóa Administrator rồi dán vào thẻ Kết nối trang web trên /control.', 'Das Konto wurde angelegt, die Website-Verbindung konnte aber nicht erstellt werden. Im Admin-Panel unter API keys einen Administrator-Schlüssel erstellen und auf /control im Bereich Website-Verbindung einfügen.', '账户已创建，但无法创建网站连接。请在管理面板的 API keys 中创建 Administrator 密钥，并粘贴到 /control 的网站连接卡片中。'],
  running: ['Running.', 'Đang chạy.', 'Läuft.', '正在运行。'],
  starting: ['Starting...', 'Đang khởi động...', 'Wird gestartet…', '正在启动…'],
  stopped: ['Stopped.', 'Đã dừng.', 'Gestoppt.', '已停止。'],
  restarting: ['Restarting...', 'Đang khởi động lại...', 'Wird neu gestartet…', '正在重启…'],
  backupCreated: ['Backup created: {file}', 'Đã tạo bản sao lưu: {file}', 'Sicherung erstellt: {file}', '已创建备份：{file}'],
  updateStarted: ['Update started.', 'Đã bắt đầu cập nhật.', 'Update gestartet.', '更新已开始。'],
  shutdownRequested: ['Launcher shutdown requested.', 'Đã yêu cầu dừng trình khởi chạy.', 'Herunterfahren des Startprogramms angefordert.', '已请求关闭启动器。'],
  updateAvailable: ['Update available!', 'Có bản cập nhật!', 'Update verfügbar!', '有可用更新！'],
  upToDate: ['Up to date', 'Đã cập nhật', 'Auf dem neuesten Stand', '已是最新版本'],
  download: ['Download', 'Tải xuống', 'Herunterladen', '下载'],
  setupSaved: ['Setup saved. Starting the server...', 'Đã lưu thiết lập. Đang khởi động máy chủ...', 'Einrichtung gespeichert. Server wird gestartet…', '设置已保存。正在启动服务器…'],
  autoStartFailed: ['Could not update auto-start. See the launcher log.', 'Không cập nhật được tự khởi động. Xem nhật ký trình khởi chạy.', 'Autostart konnte nicht geändert werden. Siehe Startprogrammprotokoll.', '无法更新自动启动。请查看启动器日志。'],
  serviceFailed: ['Could not configure the system service. See the launcher log.', 'Không cấu hình được dịch vụ hệ thống. Xem nhật ký trình khởi chạy.', 'Systemdienst konnte nicht konfiguriert werden. Siehe Startprogrammprotokoll.', '无法配置系统服务。请查看启动器日志。'],
  backupFailed: ['Could not create a backup. See the launcher log.', 'Không tạo được bản sao lưu. Xem nhật ký trình khởi chạy.', 'Sicherung konnte nicht erstellt werden. Siehe Startprogrammprotokoll.', '无法创建备份。请查看启动器日志。'],
  restoreFailed: ['Could not restore the backup. See the launcher log.', 'Không khôi phục được bản sao lưu. Xem nhật ký trình khởi chạy.', 'Sicherung konnte nicht wiederhergestellt werden. Siehe Startprogrammprotokoll.', '无法恢复备份。请查看启动器日志。'],
  releaseCheckFailed: ['Could not check for a new release. See the launcher log.', 'Không kiểm tra được bản phát hành mới. Xem nhật ký trình khởi chạy.', 'Suche nach einer neuen Version fehlgeschlagen. Siehe Startprogrammprotokoll.', '无法检查新版本。请查看启动器日志。'],
  updateFailed: ['Could not start the update. See the launcher log.', 'Không bắt đầu được bản cập nhật. Xem nhật ký trình khởi chạy.', 'Update konnte nicht gestartet werden. Siehe Startprogrammprotokoll.', '无法启动更新。请查看启动器日志。'],
  requestFailed: ['The operation failed (HTTP {status}).', 'Thao tác thất bại (HTTP {status}).', 'Vorgang fehlgeschlagen (HTTP {status}).', '操作失败（HTTP {status}）。'],
  networkFailed: ['Could not reach the control service.', 'Không kết nối được dịch vụ điều khiển.', 'Steuerdienst nicht erreichbar.', '无法连接控制服务。'],
  launcherDisabled: ['Launcher is disabled.', 'Trình khởi chạy đang tắt.', 'Das Startprogramm ist deaktiviert.', '启动器已禁用。'],
  invalidLog: ['Invalid log file name.', 'Tên tệp nhật ký không hợp lệ.', 'Ungültiger Protokolldateiname.', '日志文件名无效。'],
  logMissing: ['Log file not found.', 'Không tìm thấy tệp nhật ký.', 'Protokolldatei nicht gefunden.', '找不到日志文件。'],
  maintenanceUnavailable: ['Maintenance service is unavailable.', 'Dịch vụ bảo trì không khả dụng.', 'Der Wartungsdienst ist nicht verfügbar.', '维护服务不可用。'],
  updateDisabled: ['Update checks are off on this server.', 'Máy chủ này đã tắt kiểm tra cập nhật.', 'Updateprüfungen sind auf diesem Server deaktiviert.', '此服务器已关闭更新检查。'],
  noRelease: ['No release published yet.', 'Chưa có bản phát hành.', 'Noch keine Version veröffentlicht.', '尚未发布版本。'],
  invalidPorts: ['Ports must be unique numbers between 1 and 65535.', 'Mỗi cổng phải là số riêng từ 1 đến 65535.', 'Ports müssen eindeutige Zahlen zwischen 1 und 65535 sein.', '端口必须是 1 至 65535 间互不重复的数字。'],
  helpTitle: ['How to use this page', 'Cách dùng trang này', 'Hilfe zu dieser Seite', '如何使用此页'],
  keepLogDays: ['Days to keep rotated .log.gz files', 'Số ngày giữ tệp .log.gz đã xoay vòng', 'Aufbewahrungstage für rotierte .log.gz-Dateien', '轮转 .log.gz 文件的保留天数'],
  maxLogSize: ['Maximum total size of save/logs folder', 'Dung lượng tối đa của thư mục save/logs', 'Maximale Gesamtgröße des Ordners save/logs', 'save/logs 文件夹的最大总大小'],
  keepDbLogs: ['Days before database chat and audit logs are exported and purged', 'Số ngày giữ nhật ký chat và kiểm tra trước khi xuất và xoá', 'Tage bis zum Export und Löschen der Chat- und Auditprotokolle', '导出并清除数据库聊天和审计日志前的保留天数'],
  diskLimit: ['Warn when free disk space drops below this amount in MB', 'Cảnh báo khi dung lượng trống thấp hơn số MB này', 'Warnen, wenn der freie Speicherplatz unter diesen MB-Wert fällt', '可用磁盘空间低于此 MB 数值时发出警告'],
  autoRestartHelp: ['Automatically restart the game server if it crashes unexpectedly', 'Tự khởi động lại máy chủ game khi gặp sự cố bất ngờ', 'Spiele-Server nach einem unerwarteten Absturz automatisch neu starten', '游戏服务器意外崩溃后自动重启'],
  restartLimit: ['Maximum auto-restarts in a 60-minute window', 'Số lần tự khởi động lại tối đa trong 60 phút', 'Maximale automatische Neustarts innerhalb von 60 Minuten', '60 分钟内的最大自动重启次数'],
  restartDelay: ['Base backoff delay before auto-restarting', 'Thời gian chờ cơ bản trước khi tự khởi động lại', 'Basiswartezeit vor einem automatischen Neustart', '自动重启前的基础等待时间'],
  hostUpdateScheduled: [
    'HNMO {latest} is available (this server runs {current}). It installs by itself at the quiet time, {when} ({zone}), at the latest {deadline}. Players get 10, 5 and 1 minutes\' notice and are saved first.',
    'Đã có HNMO {latest} (máy chủ này chạy bản {current}). Bản mới tự cài vào giờ yên tĩnh, {when} ({zone}), chậm nhất {deadline}. Người chơi được báo trước 10, 5 và 1 phút và được lưu trước.',
    'HNMO {latest} is available (this server runs {current}). It installs by itself at the quiet time, {when} ({zone}), at the latest {deadline}. Players get 10, 5 and 1 minutes\' notice and are saved first.',
    'HNMO {latest} is available (this server runs {current}). It installs by itself at the quiet time, {when} ({zone}), at the latest {deadline}. Players get 10, 5 and 1 minutes\' notice and are saved first.',
  ],
  hostUpdateCountdown: [
    'HNMO {latest} installs at {when} ({zone}): the players are being told, then HNMO restarts.',
    'HNMO {latest} sẽ cài lúc {when} ({zone}): người chơi đang được báo, sau đó HNMO khởi động lại.',
    'HNMO {latest} installs at {when} ({zone}): the players are being told, then HNMO restarts.',
    'HNMO {latest} installs at {when} ({zone}): the players are being told, then HNMO restarts.',
  ],
  hostUpdateInstalling: ['Installing HNMO {latest}: HNMO restarts in a minute or two.', 'Đang cài HNMO {latest}: HNMO khởi động lại sau một hai phút.', 'Installing HNMO {latest}: HNMO restarts in a minute or two.', 'Installing HNMO {latest}: HNMO restarts in a minute or two.'],
  hostUpdateRefused: [
    "HNMO {latest} is available, but the update check refused this server ({reason}). HNMO stays on {current} and doesn't try again by itself.",
    'Đã có HNMO {latest}, nhưng máy chủ cập nhật đã từ chối máy chủ này ({reason}). HNMO giữ bản {current} và không tự thử lại.',
    "HNMO {latest} is available, but the update check refused this server ({reason}). HNMO stays on {current} and doesn't try again by itself.",
    "HNMO {latest} is available, but the update check refused this server ({reason}). HNMO stays on {current} and doesn't try again by itself.",
  ],
  hostUpdateFailed: [
    'The update to HNMO {latest} failed {attempts} times ({reason}). HNMO stays on {current}; update by hand with Apply update.',
    'Cập nhật lên HNMO {latest} đã thất bại {attempts} lần ({reason}). HNMO giữ bản {current}; hãy cập nhật bằng nút Cập nhật.',
    'The update to HNMO {latest} failed {attempts} times ({reason}). HNMO stays on {current}; update by hand with Apply update.',
    'The update to HNMO {latest} failed {attempts} times ({reason}). HNMO stays on {current}; update by hand with Apply update.',
  ],
  hostUpdateRetry: ['Try again', 'Thử lại', 'Try again', 'Try again'],
  webhookHelp: ['Optional secret Discord webhook URL alerted when a crash happens', 'URL webhook Discord bí mật để gửi cảnh báo khi có sự cố (không bắt buộc)', 'Optionale geheime Discord-Webhook-URL für Absturzwarnungen', '用于发送崩溃通知的可选 Discord Webhook 私密 URL'],
  tunnelMissing: ['cloudflared is not installed on this machine.', 'Máy tính này chưa cài đặt cloudflared.', 'cloudflared ist nicht installiert.', '本机未安装 cloudflared。'],
  tunnelRunning: ['Tunnel active', 'Tunnel đang chạy', 'Tunnel aktiv', '隧道运行中'],
  tunnelStopped: ['Tunnel stopped', 'Tunnel đã tắt', 'Tunnel gestoppt', '隧道已停止'],
  cfgSetupGameAddress: ['Game address (optional, public / DNS / IP)', 'Địa chỉ game (tùy chọn, public / tên miền / IP)', 'Spieladresse (optional, public / DNS / IP)', '游戏地址（可选，public / 域名 / IP）'],
  cfgSetupGameAddressRefresh: ['Address refresh (sec, optional)', 'Chu kỳ tra lại địa chỉ (giây, tùy chọn)', 'Adress-Aktualisierung (Sek., optional)', '地址刷新间隔（秒，可选）'],
  haInvalidGameAddress: ['Game address must be empty, "public", a DNS name, or an IPv4 address.', 'Địa chỉ game phải để trống, "public", tên miền hoặc IPv4.', 'Die Spieladresse muss leer, „public“, ein DNS-Name oder eine IPv4-Adresse sein.', '游戏地址必须为空、“public”、域名或 IPv4 地址。'],
  haInvalidGameAddressRefresh: ['Address refresh interval must be 0 or between 30 and 86400 seconds.', 'Chu kỳ tra lại địa chỉ phải là 0 hoặc từ 30 đến 86400 giây.', 'Das Aktualisierungsintervall muss 0 oder zwischen 30 und 86400 Sekunden liegen.', '地址刷新间隔必须为 0 或在 30 到 86400 秒之间。'],
};

const locales: Locale[] = ['en', 'vi', 'de', 'zh'];
function copy(key: string, values: Record<string, string | number> = {}): string {
  const entry = dynamicCopy[key];
  if (!entry) return key;
  return entry[locales.indexOf(lang)].replace(/\{(\w+)\}/g, (_, name: string) => String(values[name] ?? ''));
}

const byId = <T extends HTMLElement = HTMLElement>(id: string): T | null => document.getElementById(id) as T | null;

let langParam = new URLSearchParams(location.search).get('lang') || localStorage.getItem('hnmo_lang') || 'en';
if (langParam === 'zh-CN') langParam = 'zh';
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
  document.documentElement.lang = lang === 'zh' ? 'zh-CN' : lang;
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
    throw new Error(detail ? `${fallback}: ${detail}` : fallback);
  }
  return data as T;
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
      const whEl = byId<HTMLInputElement>('cfgCrashDiscord');
      if (whEl) {
        whEl.placeholder = s.crashWatch?.hasDiscordWebhook ? copy('savedWebhook') : 'https://discord.com/api/webhooks/...';
      }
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
        tr.innerHTML = `<td>${esc(b.fileName)}</td><td>${esc(b.createdSydney)}</td><td>${kb} KB</td><td><button type="button" data-restore="${esc(b.fileName)}">${copy('restore')}</button></td>`;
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
            const r = await api<{ dbRestored?: boolean }>('/api/control/restore', 'POST', installId ? { fileName: file, installId } : { fileName: file });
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
    crashDiscordWebhookUrl:
      byId<HTMLInputElement>('cfgCrashDiscord')?.value.trim() || (currentStatus?.crashWatch?.hasDiscordWebhook ? '__KEEP__' : ''),
  })
    .then(() => {
      const whEl = byId<HTMLInputElement>('cfgCrashDiscord');
      if (whEl) whEl.value = '';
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
    const folderLine = `<div>${lang === 'vi' ? 'Thư mục tệp' : 'Files folder'}: <code>${esc(data.filesDir || '')}</code> (${Number(data.stagedFileCount || 0)} ${lang === 'vi' ? 'tệp' : 'files'})</div>`;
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
        ...(gameAddress ? { gameAddress, gameAddressRefreshSeconds: refreshSeconds } : {}),
      }),
    }).catch(() => null);
    const data = res ? ((await res.json().catch(() => ({}))) as { websiteConnection?: string; signInToken?: string; status?: string }) : {};
    passwordEl.value = '';
    confirmEl.value = '';
    if (res && res.ok) {
      const adminUrl = (byId('hostAccountCard')?.dataset.adminUrl || 'http://127.0.0.1:8095').replace(/\/$/, '');
      const site = { created: 'haWebsiteCreated', kept: 'haWebsiteKept' }[data.websiteConnection ?? ''] || 'haWebsiteManual';
      showMsg(copy(site), site === 'haWebsiteManual');
      const targetUrl = data.signInToken
        ? `${adminUrl}/api/host-setup/auto-signin?token=${encodeURIComponent(data.signInToken)}`
        : `${adminUrl}/login?user=${encodeURIComponent(name)}`;
      setTimeout(() => {
        location.href = targetUrl;
      }, site === 'haWebsiteManual' ? 15000 : 1200);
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
    showMsg(copy(keys[data.status ?? ''] || 'haFailed'), true);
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

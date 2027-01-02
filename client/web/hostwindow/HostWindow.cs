// <copyright file="HostWindow.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.HostWindow;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using HNMO.Tray;

/// <summary>The host window: the same header, six sections, buttons, questions and texts as the Windows one.</summary>
internal sealed partial class HostWindow : Window
{
    internal const int Overview = 0;
    internal const int Players = 1;
    internal const int Seasons = 2;
    internal const int Connection = 3;
    internal const int Events = 4;
    internal const int Options = 5;

    private readonly HostSession _session;
    private readonly SeasonDiagnosticsPoller _diagnostics;
    private readonly DispatcherTimer _diagnosticsTimer;
    private readonly Dictionary<string, TextBlock> _diagnosticsTexts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> _diagnosticsButtons = new(StringComparer.OrdinalIgnoreCase);
    private SetupWebViewDialog? _setupDialog;
    private readonly WrapPanel _communityButtons = Ui.Flow();
    private readonly Dictionary<Control, (string En, string Vi)> _texts = [];
    private readonly Button[] _menu = new Button[6];
    private readonly StackPanel[] _pages;
    private readonly ScrollViewer _contentScroll;
    private readonly Border _footerBorder;

    // Header and notices
    private readonly Pill _badge = new();
    private readonly TextBlock _title = Ui.Text("HNMO", 20, bold: true);
    private readonly TextBlock _meta = Ui.Text(string.Empty, 12, Ui.Muted);
    private readonly TextBlock _statusLine = Ui.Text(string.Empty, 12.5, Ui.Amber, true);
    private readonly TextBlock _result = Ui.Inline(string.Empty, 12, Ui.Muted);
    private readonly TextBlock _startTitle;
    private readonly TextBlock _startStep = Ui.Text(string.Empty, 12.5, Ui.Amber, true);
    private readonly ProgressBar _startBar = new() { Minimum = 0, Maximum = 100, Height = 14, Foreground = Ui.Green, Background = Ui.CardInner };
    private readonly TextBlock _firstRun = Ui.Text(string.Empty, 12.5, Ui.Muted);
    private readonly TextBlock _restoreText = Ui.Text(string.Empty, 13);
    private readonly TextBlock _relayText = Ui.Text(string.Empty, 12.5, Ui.NoticeLight);
    private readonly TextBlock _countdownText = Ui.Text(string.Empty, 12.5, Ui.NoticeLight);
    private readonly TextBlock _errorText = Ui.Text(string.Empty, 12.5, Ui.Red);
    private readonly Border _startCard;
    private readonly Border _signUpCard;
    private readonly Border _restoreCard;
    private readonly Border _relayBanner;
    private readonly Border _countdownBanner;
    private readonly Border _errorBanner;
    private readonly TextBlock _footer = Ui.Text(string.Empty, 11, Ui.Muted);

    // Sections
    private readonly TextBlock _online = Ui.Text("0", 24, bold: true);
    private readonly TextBlock _running = Ui.Text("0/0", 24, bold: true);
    private readonly TextBlock _runningBelow = Ui.Text(string.Empty, 11.5, Ui.Muted);
    private readonly TextBlock _backup = Ui.Text("—", 24, bold: true);
    private readonly TextBlock _backupBelow = Ui.Text(string.Empty, 11.5, Ui.Muted);
    private readonly StackPanel _overviewRealms = new() { Spacing = 8 };
    private readonly StackPanel _seasonRealms = new() { Spacing = 8 };
    private readonly StackPanel _playerRows = new() { Spacing = 6 };
    private readonly StackPanel _backupRows = new() { Spacing = 6 };
    private readonly Pill _maintenancePill = new();
    private readonly Pill _boostPill = new();
    private readonly Pill _showTailscalePill = new();
    private readonly TextBlock _showTailscaleText = Ui.Text(string.Empty, brush: Ui.Muted);
    private readonly PhoneCode _homeCode = new();
    private readonly PhoneCode _tailscaleCode = new();
    private readonly TextBlock _maintenanceText = Ui.Inline(string.Empty, 12, Ui.Muted);
    private readonly TextBlock _boostText = Ui.Inline(string.Empty, 12, Ui.Muted);
    private readonly TextBlock _recentText = Ui.Text("—", 12, Ui.Muted);
    private readonly TextBlock _eventsText = Ui.Text("—", 12);
    private readonly TextBlock _playersCount = Ui.Text(string.Empty, 12, Ui.Muted);
    private readonly TextBox _playerSearch = new() { Width = 260, MaxLength = 40, Margin = new Thickness(0, 0, 8, 6) };
    private readonly ComboBox _restartIn = new() { Width = 150, Margin = new Thickness(0, 0, 8, 6) };
    private readonly TextBlock _lanText = Ui.Inline(string.Empty);
    private readonly TextBlock _internetText = Ui.Inline(string.Empty);
    private readonly TextBlock _tailscaleText = Ui.Inline(string.Empty);
    private readonly WrapPanel _tailscaleRow;
    private readonly TextBlock _outsideResult = Ui.Text(string.Empty, 12, Ui.Amber);
    private readonly Pill _webPill = new();
    private readonly Pill _desktopPill = new();
    private readonly TextBlock _healthText = Ui.Text("—", 12);
    private readonly TextBlock _portsText = Ui.Text(string.Empty, 12, Ui.Muted);
    private readonly TextBlock _backupTotal = Ui.Text(string.Empty, 12, Ui.Muted);
    private readonly TextBlock _hubText = Ui.Text(string.Empty, 12, Ui.Muted);
    private readonly Button _hubLink;
    private readonly Button _hubUnlink;
    private readonly Button _english = Ui.Button("English");
    private readonly Button _vietnamese = Ui.Button("Tiếng Việt");
    private readonly TextBlock _keepRunningHint;
    private readonly Dictionary<string, Button> _themeButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly TextBlock _themeHint = Ui.Text(string.Empty, 12, Ui.Muted);
    private readonly List<TextBlock> _lockHints = [];
    private readonly List<Control> _lockedRows = [];

    private HostData? _data;
    private string? _summaryError;
    private bool _hasError;
    private bool _hubLinked;
    private string? _hubEmail;
    private DateTimeOffset? _stoppingSince;
    private int _section;
    private bool _closed;
    private bool _showingStoppingResult;
    private readonly Avalonia.Media.Imaging.Bitmap _defaultLogo;
    private readonly Image _logoImage;
    private Avalonia.Media.Imaging.Bitmap? _customLogo;
    private string _logoUrl = string.Empty;
    private HostWindowTheme _theme = HostWindowTheme.Default;
    private string _themeKey = string.Empty;
    private string _windowTheme = "green";
    private bool _hasCustomBrand;
    private byte[]? _customLogoBytes;
    private readonly Dictionary<Control, ThemeRole> _themeRoles = [];

    public HostWindow(HostSession session)
    {
        Ui.ApplyVietnameseTypography();
        this._session = session;
        this._diagnostics = new SeasonDiagnosticsPoller(async (realm, ct) =>
        {
            var json = await this._session.Client.GetAsync($"{SeasonDiagnosticsPoller.Path}?realm={Uri.EscapeDataString(realm)}").ConfigureAwait(true);
            return json is { } element && !ct.IsCancellationRequested
                ? SeasonDiagnosticsPoller.ParseSnapshot(element)
                : null;
        });
        this._diagnosticsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(SeasonDiagnosticsPoller.DefaultPollIntervalMs) };
        this._diagnosticsTimer.Tick += async (_, _) => await this.PollDiagnosticsAsync().ConfigureAwait(true);
        this.Title = "HNMO";
        this.Width = 1080;
        this.Height = 760;
        this.MinWidth = 800;
        this.MinHeight = 600;
        this.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        this.Background = Ui.Dark;
        this.Foreground = Ui.Light;
        this.FontSize = 13;
        using var picture = typeof(HostWindow).Assembly.GetManifestResourceStream("HNMO.HostWindow.HNMOIcon.png")!;
        this._defaultLogo = new Avalonia.Media.Imaging.Bitmap(picture);
        this.Icon = new WindowIcon(this._defaultLogo);
        this._logoImage = new Image { Source = this._defaultLogo, Width = 34, Height = 34, Margin = new Thickness(0, 0, 10, 0) };

        // ---------- Header ----------
        var header = new StackPanel { Spacing = 6 };
        header.Children.Add(Ui.Flow(this._logoImage, this._badge, this._title));
        header.Children.Add(this._meta);
        header.Children.Add(this._statusLine);
        header.Children.Add(Ui.Flow(
            this.Action("admin-panel", "Admin panel", "Trang quản trị", this.OpenAdminPanel, ButtonKind.Primary),
            this.Action("web-game", "Web game", "Mở game web", () => this.RunLocalAsync("web-game", this.T("Opened the web game.", "Đã mở game web."), () => HostSystem.OpenAsync(this._session.GameUrl))),
            this.Action("start-hnmo", "▷ Start HNMO", "▷ Bật HNMO", this.StartHnmoAsync),
            this.Action("restart-hnmo", "↻ Restart HNMO", "↻ Khởi động lại HNMO", this.RestartHnmoAsync),
            this.Action("stop-hnmo", "■ Stop HNMO", "■ Tắt HNMO", this.StopHnmoAsync, ButtonKind.Danger),
            this.Action(UpdateKey, "⇧ Check for updates", "⇧ Kiểm tra cập nhật", this.CheckAndUpdateAsync),
            this._result));

        // ---------- Notices ----------
        this._restoreCard = Ui.CardOf(
            Ui.RedBack,
            this.Say("The last restore stopped halfway", "Lần khôi phục trước bị dừng giữa chừng", 17, null, true),
            this._restoreText,
            Ui.Flow(
                this.Action("restore-undo", "Get my data back", "Lấy lại dữ liệu", this.UndoRestoreAsync, ButtonKind.Primary),
                this.Action("restore-discard", "Delete the rescue copy", "Xóa bản cứu", this.DeleteRescueCopyAsync, ButtonKind.Danger)));
        this.Localize(this._firstRun, "First start creates the save game database and takes about 5 minutes (later starts take about a minute).", "Lần khởi động đầu tạo cơ sở dữ liệu game và mất khoảng 5 phút (các lần sau mất khoảng 1 phút).");
        this._startCard = Ui.CardOf(
            Ui.Card,
            this._startTitle = this.Say("HNMO is starting...", "HNMO đang khởi động...", 17, null, true),
            this._startBar,
            this._startStep,
            this._firstRun);
        this._signUpCard = Ui.CardOf(
            Ui.GreenBack,
            this.Say("Sign up as host first", "Đăng ký tài khoản chủ server trước", 20, null, true),
            this.Say("Sign up with Google (recommended) or use the offline host link in the admin panel. The other sections open as soon as your host account is ready.", "Đăng ký bằng Google (khuyên dùng) hoặc dùng liên kết tạo tài khoản chủ server ngoại tuyến trong trang quản trị. Các mục khác sẽ mở ngay khi tài khoản chủ server sẵn sàng.", 13),
            Ui.Flow(
                this.Action("create-account", "Sign up", "Đăng ký", () => this.OpenSignUp("create-account", false), ButtonKind.Primary),
                this.Action("create-account-offline", "Offline host sign-up", "Đăng ký tài khoản chủ server ngoại tuyến", () => this.OpenSignUp("create-account-offline", true))));
        this._restoreCard.Tag = ThemeRole.RedCard;
        this._signUpCard.Tag = ThemeRole.GreenCard;
        this._relayBanner = Notice(Ui.NoticeBack, this._relayText, this.PlainButton("Open Connection", "Mở Kết nối", () => this.Select(Connection)));
        this._relayBanner.Tag = ThemeRole.NoticeCard;
        this._countdownBanner = Notice(Ui.NoticeBack, this._countdownText, this.Action("cancel-restart", "Cancel restart", "Hủy lịch", this.CancelRestartAsync));
        this._countdownBanner.Tag = ThemeRole.NoticeCard;
        this._errorBanner = Notice(Ui.RedBack, this._errorText, this.PlainButton("Dismiss", "Đóng", () =>
        {
            this._hasError = false;
            this.ShowNotices();
        }));
        this._errorBanner.Tag = ThemeRole.RedCard;
        var notices = new StackPanel { Margin = new Thickness(6, 10, 18, 0) };
        notices.Children.AddRange([this._restoreCard, this._startCard, this._signUpCard, this._relayBanner, this._countdownBanner, this._errorBanner]);

        // ---------- Menu ----------
        (string En, string Vi)[] names = [("Overview", "Tổng quan"), ("Players", "Người chơi"), ("Seasons", "Season"), ("Connection", "Kết nối"), ("Events", "Sự kiện"), ("Settings", "Cài đặt")];
        var menu = new StackPanel { MinWidth = 146, Margin = new Thickness(10, 10, 6, 10), Spacing = 2 };
        for (var i = 0; i < names.Length; i++)
        {
            var index = i;
            this._menu[i] = this.PlainButton(names[i].En, names[i].Vi, () => this.Select(index));
            this._menu[i].HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
            this._menu[i].Margin = default;
            menu.Children.Add(this._menu[i]);
        }

        // ---------- Overview ----------
        this._runningBelow.Text = this.T("Waiting for host status...", "Đang chờ trạng thái server...");
        var overview = Ui.Page(
            Ui.Thirds(
                Ui.CardOf(Ui.Card, this.Say("Players online", "Người chơi online", 12, Ui.Muted), this._online, this.Say("Across running seasons", "Tổng các season đang chạy", 11.5, Ui.Muted)),
                Ui.CardOf(Ui.Card, this.Say("Seasons running", "Season đang chạy", 12, Ui.Muted), this._running, this._runningBelow),
                Ui.CardOf(Ui.Card, this.Say("Last backup", "Sao lưu gần nhất", 12, Ui.Muted), this._backup, this._backupBelow)),
            Ui.CardOf(
                Ui.Card,
                this.Heading("Seasons", "Season"),
                this.Hint("Start, restart or stop each season. Turn seasons on/off for the next HNMO start in Seasons.", "Bật, khởi động lại hoặc dừng từng season. Chọn season chạy cùng HNMO trong mục Season."),
                this._overviewRealms),
            Ui.CardOf(
                Ui.Card,
                this.Heading("Quick actions", "Thao tác nhanh"),
                Ui.Flow(
                    this.Action("online-players", "Online players (0)", "Người chơi online (0)", () => this.Select(Players)),
                    this.Action("message-all", "Message all", "Nhắn tất cả", this.MessageAllAsync),
                    this.Action("backup-now", "↓ Back up now", "↓ Sao lưu ngay", this.BackUpAsync, ButtonKind.Primary),
                    this.Action("backup-history", "▤ Backup history & restore", "▤ Lịch sử sao lưu & khôi phục", this.ShowBackupsAsync),
                    this.Action("schedule-restart", "◷ Schedule restart", "◷ Hẹn khởi động lại", this.ScheduleRestartAsync),
                    this.Action("view-logs", "≡ View logs", "≡ Xem nhật ký", this.ShowLogsAsync),
                    this.Action("open-save-folder", "Open save folder", "Mở thư mục lưu", this.OpenSaveFolder),
                    this.Action("settings-language", "Settings & Language (EN / VI)", "Cài đặt & Ngôn ngữ (EN / VI)", () => this.Select(Options))),
                Ui.CardOf(Ui.CardInner, Ui.Flow(this.SayInline("Maintenance mode", "Chế độ bảo trì"), this._maintenancePill, this.Action("maintenance", "Turn on", "Bật", this.ToggleMaintenanceAsync), this._maintenanceText)),
                Ui.CardOf(Ui.CardInner, Ui.Flow(this.SayInline("Weekend boost (2x EXP)", "Tăng EXP cuối tuần (x2)"), this._boostPill, this.Action("weekend-boost", "Turn on", "Bật", this.ToggleBoostAsync), this._boostText))),
            Ui.CardOf(Ui.Card, this.Heading("Recent activity", "Hoạt động gần đây"), this._recentText),
            Ui.CardOf(
                Ui.Card,
                this.Heading("Quick help", "Trợ giúp nhanh"),
                this.Say(
                    "• Start, restart or stop HNMO and each season independently.\n• Open Web game or Admin panel above. Share LAN or Tailscale addresses in Connection for phones and friends.\n• Click Setup... in Options to run setup inside this window (WKWebView on macOS, WebKitGTK on Linux, browser fallback if missing).",
                    "• Bật, khởi động lại hoặc dừng HNMO và từng season độc lập.\n• Mở Game web hoặc Trang quản trị ở trên. Xem địa chỉ LAN/Tailscale trong mục Kết nối để chơi trên điện thoại.\n• Bấm Thiết lập... trong Cài đặt để chạy thiết lập ngay trong cửa sổ (WKWebView trên macOS, WebKitGTK trên Linux, tự mở trình duyệt nếu thiếu).",
                    12,
                    Ui.Muted),
                this._communityButtons));

        // ---------- Players ----------
        this._playerSearch.TextChanged += (_, _) => this.ShowPlayers();
        var players = this.LockablePage(Ui.CardOf(
            Ui.Card,
            this.Heading("Players online", "Người chơi online"),
            this._playersCount,
            Ui.Flow(this._playerSearch, this.Action("message-all", "Message all", "Nhắn tất cả", this.MessageAllAsync, ButtonKind.Primary)),
            this._playerRows,
            this.Hint("Bans, items and accounts: in the admin panel.", "Cấm, vật phẩm và tài khoản: trong trang quản trị.")));

        // ---------- Seasons ----------
        var seasons = Ui.Page(
            Ui.CardOf(
                Ui.Card,
                this.Heading("Seasons", "Season"),
                this.Hint("\"Starts with HNMO\" uses the same rules as the admin panel (Season 6.3, Season 9 and Classic can run alone; Arena needs its base season). Turning a season on or off also starts or stops it now.", "\"Chạy cùng HNMO\" dùng cùng quy tắc với trang quản trị (Season 6.3, Season 9 và Classic chạy riêng được; Arena cần season nền). Bật/tắt season cũng khởi động hoặc dừng season ngay."),
                this._seasonRealms),
            Ui.CardOf(
                Ui.Card,
                this.Heading("Restart all with warning", "Khởi động lại tất cả có báo trước"),
                this.Hint("Players see a countdown in the game before HNMO restarts.", "Người chơi thấy đếm ngược trong game trước khi HNMO khởi động lại."),
                Ui.Flow(
                    this._restartIn,
                    this.Action("schedule-restart", "◷ Schedule restart", "◷ Hẹn khởi động lại", this.ScheduleRestartAsync, ButtonKind.Primary),
                    this.Action("cancel-restart", "Cancel scheduled restart", "Hủy lịch khởi động lại", this.CancelRestartAsync))));

        // ---------- Connection ----------
        this._tailscaleRow = Ui.Flow(this._tailscaleText, this.Action("copy-tailscale", "Copy", "Sao chép", () => this.CopyAsync(this._data?.TailscaleUrl)));
        var connection = this.LockablePage(
            Ui.CardOf(
                Ui.Card,
                this.Heading("Addresses for players", "Địa chỉ cho người chơi"),
                Ui.Flow(this._lanText, this.Action("copy-lan", "Copy", "Sao chép", () => this.CopyAsync(this._data?.LanUrl))),
                Ui.Flow(this._internetText, this.Action("copy-internet", "Copy", "Sao chép", () => this.CopyAsync(this._data?.InternetUrl))),
                this._tailscaleRow,
                Ui.Flow(this.Action("test-outside", "Check connection", "Kiểm tra kết nối", this.TestFromOutsideAsync)),
                this._outsideResult),
            Ui.CardOf(
                Ui.Card,
                this.Heading("Play on a phone", "Chơi trên điện thoại"),
                this.Hint("Scan the code with the phone's camera. Your players find the same codes in their launcher.", "Quét mã bằng camera của điện thoại. Người chơi cũng thấy các mã này trong launcher của họ."),
                Ui.Flow(this._homeCode, this._tailscaleCode),
                Ui.CardOf(Ui.CardInner, Ui.Flow(this.SayInline("Show Tailscale to players", "Hiện Tailscale cho người chơi"), this._showTailscalePill, this.Action("show-tailscale", "Turn on", "Bật", this.ToggleShowTailscaleAsync)), this._showTailscaleText)),
            Ui.CardOf(
                Ui.Card,
                this.Heading("Health", "Tình trạng"),
                Ui.Flow(this.SayInline("Web game", "Game web"), this._webPill, this.SayInline("Desktop game", "Game desktop"), this._desktopPill),
                this._healthText,
                Ui.Flow(
                    this.Action("diagnose-ports", "Diagnose ports", "Kiểm tra cổng", this.DiagnosePortsAsync),
                    this.Action("view-logs", "≡ View logs", "≡ Xem nhật ký", this.ShowLogsAsync)),
                this._portsText));

        // ---------- Events ----------
        var events = this.LockablePage(Ui.CardOf(
            Ui.Card,
            this.Heading("Events and activity", "Sự kiện và hoạt động"),
            this._eventsText,
            Ui.Flow(this.Action("event-timetable", "Change the event timetable (admin panel)", "Đổi lịch sự kiện (trang quản trị)", () => this.RunLocalAsync("event-timetable", this.T("Opened the event timetable.", "Đã mở lịch sự kiện."), () => HostSystem.OpenAsync(this._session.AdminUrl("timetable")))))));

        // ---------- Settings ----------
        var settings = this._session.Settings;
        this._hubLink = this.Action("hub-link", "Link HNMO Hub with Google", "Liên kết HNMO Hub bằng Google", () => this.RunLocalAsync("hub-link", this.T("Opened HNMO Hub link page.", "Đã mở trang liên kết HNMO Hub."), () => HostSystem.OpenAsync(this._session.AdminUrl("host-profile#host-hub-link"))), ButtonKind.Primary);
        this._hubUnlink = this.Action("hub-unlink", "Unlink HNMO Hub", "Hủy liên kết HNMO Hub", this.UnlinkHubAsync);
        this._english.Click += (_, _) => this.SetLanguage("en");
        this._vietnamese.Click += (_, _) => this.SetLanguage("vi");
        this.Register("settings-language", this._english);
        this.Register("settings-language", this._vietnamese);
        var language = Ui.CardOf(Ui.Card, this.Heading("Language", "Ngôn ngữ"), Ui.Flow(this._english, this._vietnamese));
        this._keepRunningHint = this.Say(
            "Open HNMO again to show this window again.",
            "Mở lại HNMO để hiện lại cửa sổ này.",
            11.5,
            Ui.Muted);
        this._keepRunningHint.Margin = new Thickness(26, 0, 0, 4);
        this._keepRunningHint.IsVisible = !OperatingSystem.IsMacOS();
        this.Localize(
            this._themeHint,
            "Custom brand colours are currently active and take priority over the preset.",
            "Màu thương hiệu riêng đang được bật và ưu tiên hơn bộ màu sẵn.");
        this._themeHint.IsVisible = false;
        var themeFlow = Ui.Flow();
        foreach (var preset in HostWindowTheme.Presets)
        {
            var p = preset;
            var btn = this.Action("settings-theme", p.EnglishName, p.VietnameseName, () => this.SetWindowThemeAsync(p.Key));
            this._themeButtons[p.Key] = btn;
            themeFlow.Children.Add(btn);
        }

        var themeCard = Ui.CardOf(Ui.Card, this.Heading("Window colour", "Màu cửa sổ"), this._themeHint, themeFlow);
        var options = this.LockablePage(
            Ui.CardOf(
                Ui.Card,
                this.Heading("Window and alerts", "Cửa sổ và thông báo"),
                this.Setting("Keep running when this window closes", "Tiếp tục chạy khi đóng cửa sổ này", settings.KeepRunningOnClose, v => settings.KeepRunningOnClose = v),
                this._keepRunningHint,
                this.Setting("Desktop alert: season stopped or restarted", "Thông báo trên máy: season dừng hoặc khởi động lại", settings.AlertRealmStoppedOrRestarted, v => settings.AlertRealmStoppedOrRestarted = v),
                this.Setting("Desktop alert: backup failed", "Thông báo trên máy: sao lưu thất bại", settings.AlertBackupFailed, v => settings.AlertBackupFailed = v),
                this.Setting("Desktop alert: disk low", "Thông báo trên máy: ổ đĩa sắp đầy", settings.AlertDiskLow, v => settings.AlertDiskLow = v),
                this.Setting("Desktop alert: update ready", "Thông báo trên máy: có bản cập nhật", settings.AlertUpdateReady, v => settings.AlertUpdateReady = v)),
            language,
            themeCard,
            Ui.CardOf(
                Ui.Card,
                this.Heading("Backups and files", "Sao lưu và tệp"),
                this._backupTotal,
                Ui.Flow(
                    this.Action("backup-now", "↓ Back up now", "↓ Sao lưu ngay", this.BackUpAsync, ButtonKind.Primary),
                    this.Action("backup-history", "▤ Backup history & restore", "▤ Lịch sử sao lưu & khôi phục", this.ShowBackupsAsync),
                    this.Action("open-save-folder", "Open save folder", "Mở thư mục lưu", this.OpenSaveFolder),
                    this.Action("view-logs", "≡ View logs", "≡ Xem nhật ký", this.ShowLogsAsync)),
                this._backupRows),
            Ui.CardOf(Ui.Card, this.Heading("HNMO Hub (Google)", "HNMO Hub (Google)"), this._hubText, Ui.Flow(this._hubLink, this._hubUnlink, this.Action("setup-dialog", HostSetupFlow.Text.SettingsSetupButton(false), HostSetupFlow.Text.SettingsSetupButton(true), this.OpenSetupDialog))));
        this._lockedRows.Remove(language); // the language can be changed before the host account exists
        this.ApplyThemeButtons();

        this._pages = [overview, players, seasons, connection, events, options];
        var body = new Panel { ClipToBounds = true };
        body.Children.AddRange(this._pages);
        this._contentScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            ClipToBounds = true,
            Content = new StackPanel { Children = { notices, body } },
        };
        this._footerBorder = new Border
        {
            Padding = new Thickness(12, 5),
            Background = Ui.Dark,
            BorderBrush = Ui.Line,
            BorderThickness = new Thickness(0, 1, 0, 0),
            ZIndex = 10,
            Tag = ThemeRole.Window,
            Child = this._footer,
        };

        var page = new DockPanel();
        void Add(Control control, Dock side)
        {
            DockPanel.SetDock(control, side);
            page.Children.Add(control);
        }

        Add(new Border { Padding = new Thickness(18, 10, 18, 4), Background = Ui.Dark, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1), ZIndex = 10, Tag = ThemeRole.Window, Child = header }, Dock.Top);
        Add(this._footerBorder, Dock.Bottom);
        Add(menu, Dock.Left);
        page.Children.Add(this._contentScroll);
        this.Content = page;

        var clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        clock.Tick += (_, _) => this.OnClock();
        clock.Start();
        this.Closed += (_, _) =>
        {
            this._closed = true;
            clock.Stop();
            this._diagnosticsTimer.Stop();
        };
        this.Closing += this.OnClosing;
        this.Select(Overview);
        this.RefreshCommunityLinks();
        this.ApplyLanguage();
        this.CaptureInitialThemeRoles(this.Content as Control);
        this.RequestedThemeVariant = Ui.IsLightRgb(this._theme.BgWindow) ? Avalonia.Styling.ThemeVariant.Light : Avalonia.Styling.ThemeVariant.Dark;
    }

    internal Action? LanguageChanged { get; set; }

    internal string Language => this._session.Settings.Language;

    internal int? TotalOnline => this._data?.Online;

    internal int Section => this._section;

    /// <summary>Gets a value indicating whether HNMO reported that no host account exists yet. A missing value never locks the window.</summary>
    internal bool NoHostAccount => this._data?.HostAccountReady == false;

    internal bool HasInterruptedRestore => !string.IsNullOrEmpty(this._data?.InterruptedRestoreId);

    internal bool IsStarting => this._data?.Startup is { } startup
        ? startup.Stage == "starting"
        : this._session.Status == TrayStatus.Starting && this._summaryError is null;

    /// <summary>Gets a value indicating whether HNMO reported that its start failed and no season came up since.</summary>
    internal bool StartupFailed => this._data is { Startup.Stage: "failed" } data && !data.Realms.Any(r => r.IsUp);

    internal bool HasStartupReport => this._data?.Startup is not null;

    /// <summary>Gets the names of the seasons which didn't start or have a closed port.</summary>
    internal IReadOnlyList<string> SeasonsNotOpen => this._data?.Realms.Where(r => r.NotOpen).Select(r => r.Name).ToList() ?? [];

    internal TextBlock KeepRunningHintControl => this._keepRunningHint;

    internal void SetTrayAvailable(bool available) => this._keepRunningHint.IsVisible = !available;

    private bool HnmoUp => !this._session.StoppedByHost && this._session.Status == TrayStatus.Ready && !this.StartupFailed;

    private bool HostAnswers => !this._session.StoppedByHost && this._data is not null && this._summaryError is null && this._session.Status is not (TrayStatus.Stopping or TrayStatus.Stopped);

    /// <summary>Shows one of the six sections.</summary>
    /// <param name="index">0 Overview to 5 Settings.</param>
    internal void Select(int index)
    {
        this._section = index;
        for (var i = 0; i < this._pages.Length; i++)
        {
            this._pages[i].IsVisible = i == index;
        }

        this._contentScroll.Offset = default;
        this.StyleMenuButtons();
    }

    private void StyleMenuButtons()
    {
        var nextWindow = Ui.ToBrush(this._theme.BgWindow);
        var nextSelected = this._theme.IsBranded ? Ui.ToBrush(this._theme.BgInner) : Ui.GreenBack;
        var nextActiveText = Ui.ToBrush(this._theme.AccentOnPanel);
        var nextMuted = Ui.ToBrush(this._theme.TextMuted);
        for (var i = 0; i < this._menu.Length; i++)
        {
            var selected = i == this._section;
            Ui.Paint(this._menu[i], selected ? nextSelected : nextWindow, selected ? nextActiveText : nextMuted, Brushes.Transparent, this._theme);
            this._menu[i].FontWeight = selected ? FontWeight.Bold : FontWeight.Normal;
        }
    }

    internal void SetLanguage(string language)
    {
        this._session.Settings.Language = language;
        this.SaveSettings();
        this.ApplyLanguage();
    }

    internal string T(string en, string vi) => TrayState.L(en, vi, this.Language);

    private static Border Notice(IBrush back, TextBlock text, Button button)
    {
        var row = new DockPanel();
        button.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);
        row.Children.Add(text);
        return new Border { Background = back, BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 6, 10, 6), Margin = new Thickness(0, 0, 0, 8), Child = row };
    }

    private StackPanel LockablePage(params Control[] rows)
    {
        var hint = this.Say("Create the host account first", "Tạo tài khoản chủ server trước", 14, Ui.Amber, true);
        hint.Margin = new Thickness(0, 0, 0, 10);
        this._lockHints.Add(hint);
        this._lockedRows.AddRange(rows);
        return Ui.Page([hint, .. rows]);
    }

    private void Localize(Control control, string en, string vi)
    {
        this._texts[control] = (en, vi);
        this.ApplyText(control, en, vi);
    }

    private void ApplyText(Control control, string en, string vi)
    {
        if (control is TextBlock block)
        {
            block.Text = this.T(en, vi);
        }
        else if (control is ContentControl content)
        {
            content.Content = this.T(en, vi);
        }
    }

    private TextBlock Say(string en, string vi, double size = 12.5, IBrush? brush = null, bool bold = false)
    {
        var block = Ui.Text(string.Empty, size, brush, bold);
        this.Localize(block, en, vi);
        return block;
    }

    private TextBlock SayInline(string en, string vi)
    {
        var block = Ui.Inline(string.Empty, 13, null, true);
        this.Localize(block, en, vi);
        return block;
    }

    private TextBlock Heading(string en, string vi) => this.Say(en, vi, 15, null, true);

    private TextBlock Hint(string en, string vi) => this.Say(en, vi, 12, Ui.Muted);

    private Button PlainButton(string en, string vi, Action click)
    {
        var button = Ui.Button(string.Empty);
        this.Localize(button, en, vi);
        button.Click += (_, _) => click();
        return button;
    }

    private CheckBox Setting(string en, string vi, bool on, Action<bool> apply)
    {
        var box = Ui.Check(string.Empty, on);
        this.Localize(box, en, vi);
        box.IsCheckedChanged += (_, _) =>
        {
            var now = box.IsChecked == true;
            apply(now);
            if (this.SaveSettings())
            {
                var text = this.T($"Saved: {en} = {(now ? "on" : "off")}", $"Đã lưu: {vi} = {(now ? "bật" : "tắt")}");
                this.ShowResult(text, Ui.Green);
                this.AddRecent(text);
                TrayLog.Write(this._session.Root, $"[settings] {en} = {now}");
            }
        };
        return box;
    }

    private bool SaveSettings()
    {
        try
        {
            TraySettings.Save(this._session.Root, this._session.Settings);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.ShowError(this.T("Could not save settings: ", "Không lưu được cài đặt: ") + ex.Message);
            return false;
        }
    }

    private void ApplyLanguage()
    {
        foreach (var (control, (en, vi)) in this._texts)
        {
            this.ApplyText(control, en, vi);
        }

        foreach (var (season, btn) in this._diagnosticsButtons)
        {
            bool expanded = this._diagnostics.IsExpanded(season);
            btn.Content = expanded
                ? this.T("▾ Hide figures", "▾ Ẩn số liệu")
                : this.T("▸ Figures", "▸ Số liệu");
        }

        var selected = Math.Max(0, this._restartIn.SelectedIndex);
        this._restartIn.ItemsSource = new[] { this.T("in 5 minutes", "sau 5 phút"), this.T("in 10 minutes", "sau 10 phút"), this.T("in 30 minutes", "sau 30 phút") };
        this._restartIn.SelectedIndex = selected;
        this._playerSearch.PlaceholderText = this.T("Search player…", "Tìm người chơi…");
        this._footer.Text = TrayState.DeveloperCreditText(this.Language) + this.T(" · HNMO Developments only develops the software; this server is run by its host.", " · HNMO Developments chỉ phát triển phần mềm; server này do chủ server vận hành.");
        Ui.Style(this._english, this.Language == "vi" ? ButtonKind.Normal : ButtonKind.Primary, this._theme);
        Ui.Style(this._vietnamese, this.Language == "vi" ? ButtonKind.Primary : ButtonKind.Normal, this._theme);
        this.ShowHubLink(this._hubLinked, this._hubEmail);
        this.ShowAll();
        this.LanguageChanged?.Invoke();
    }

    private void OnClock()
    {
        this._meta.Text = this.MetaText();
        if (this._data?.RestartAt is not null)
        {
            this.ShowCountdown();
        }

        if (this._session.Status == TrayStatus.Stopping && this._stoppingSince is { } since)
        {
            this.ShowResult(TrayState.StoppingProgressText((int)(DateTimeOffset.UtcNow - since).TotalSeconds, this.Language), Ui.AmberFor(this._theme));
        }
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (this._session.Leaving || e.CloseReason is WindowCloseReason.OSShutdown or WindowCloseReason.ApplicationShutdown)
        {
            return;
        }

        e.Cancel = true;
        if (this._session.StoppedByHost)
        {
            this._session.Leave();
        }
        else if (this._session.Settings.KeepRunningOnClose)
        {
            // HNMO goes on, and this program stays for the desktop alerts (and the menu bar icon on macOS).
            this.Hide();
        }
        else
        {
            await this.QuitFromMenuAsync().ConfigureAwait(true);
        }
    }

    internal async Task QuitFromMenuAsync()
    {
        if (this._session.StoppedByHost)
        {
            this._session.Leave();
            return;
        }

        if (this._session.Status != TrayStatus.Stopping
            && await this.ConfirmAsync(TrayState.HnmoActionConfirmText("stop", this.TotalOnline, this.Language), "HNMO", warning: true).ConfigureAwait(true))
        {
            if (await this._session.StopAsync().ConfigureAwait(true))
            {
                this._session.Leave();
            }
            else
            {
                this.ShowError(this._session.LastError ?? TrayState.ShutdownNotStoppedText(this.Language));
            }
        }
    }
}

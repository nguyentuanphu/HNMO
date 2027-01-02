// <copyright file="HostWindowForm.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tray;

using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Forms;

internal sealed record HostBackupEntry(string FileName, long SizeBytes, string CreatedSydney, bool HasDatabaseDump);

internal sealed record HostRealmRow(string Season, string Name, string State, int OnlineCount, int? ElapsedSeconds, string? DownReason = null, string? ClosedPortsEn = null, string? ClosedPortsVi = null, bool NotOpen = false, bool OnlineKnown = true, bool Visible = true);

/// <summary>One realm's "Starts with HNMO" switch, as the bridge evaluated it with the admin panel's rules.</summary>
internal sealed record HostRealmSwitchRow(string Season, bool Enabled, bool CanToggle, string? ReasonEn, string? ReasonVi, IReadOnlyList<string> Restarts);

/// <summary>
/// Host window, mock-up v3 (owner 21 Dec 2026): a top bar (status, server name, Admin panel, Web game, Start / Restart /
/// Stop HNMO) and a left menu with six sections — Overview, Players, Seasons, Connection, Events, Settings. Nothing sits
/// in a hidden "⋯" menu ("Không giấu gì hết"): every action is a visible button in its section, sections scroll
/// vertically when the window is small, and layout comes from table/flow panels, not fixed coordinates.
/// </summary>
internal sealed class HostWindowForm : Form
{
    internal const int SectionOverview = 0;
    internal const int SectionPlayers = 1;
    internal const int SectionSeasons = 2;
    internal const int SectionConnection = 3;
    internal const int SectionEvents = 4;
    internal const int SectionSettings = 5;

    private static readonly Color BgDark = Color.FromArgb(17, 22, 19);         // #111613
    private static readonly Color BgCard = Color.FromArgb(25, 31, 27);         // #191f1b
    private static readonly Color BgCardInner = Color.FromArgb(29, 37, 31);    // #1d251f
    private static readonly Color BgButton = Color.FromArgb(55, 72, 60);       // #37483c
    private static readonly Color ButtonBorder = Color.FromArgb(133, 163, 141); // #85a38d, at least 3:1 on every background
    private static readonly Color DangerBorder = Color.FromArgb(181, 112, 92);  // #b5705c, at least 3:1 on every background
    private static readonly Color DisabledBorder = Color.FromArgb(70, 89, 75);  // #46594b
    private static readonly Color BorderLine = Color.FromArgb(48, 59, 50);     // #303b32
    private static readonly Color TextLight = Color.FromArgb(237, 241, 233);   // #edf1e9
    private static readonly Color TextMuted = Color.FromArgb(163, 177, 166);   // #a3b1a6
    private static readonly Color GreenAccent = Color.FromArgb(158, 214, 174); // #9ed6ae
    private static readonly Color GreenBadgeBg = Color.FromArgb(36, 55, 43);   // #24372b
    private static readonly Color AmberAccent = Color.FromArgb(241, 198, 126); // #f1c67e
    private static readonly Color AmberBadgeBg = Color.FromArgb(58, 47, 33);   // #3a2f21
    private static readonly Color NoticeBg = Color.FromArgb(41, 37, 30);       // #29251e
    private static readonly Color NoticeBorder = Color.FromArgb(89, 74, 51);   // #594a33
    private static readonly Color NoticeText = Color.FromArgb(243, 217, 169);  // #f3d9a9
    private static readonly Color RedAccent = Color.FromArgb(245, 166, 143);   // #f5a68f
    private static readonly Color RedBadgeBg = Color.FromArgb(60, 41, 35);     // #3c2923
    private static readonly Color NeutralBadgeBg = Color.FromArgb(41, 49, 43); // #29312b
    private static readonly Color PrimaryBtnFore = Color.FromArgb(24, 32, 25); // #182019
    private static readonly Dictionary<(string Family, float Size, FontStyle Style), Font> FontCache = [];

    private readonly TrayAppContext _tray;
    private readonly System.Windows.Forms.Timer _clockTimer;
    private readonly List<string> _recentLog = [];
    private readonly List<(string? Time, string RawMessage)> _serverEvents = [];
    private readonly List<HostBackupEntry> _backups = [];
    private readonly List<HostRealmRow> _realms = [];
    private readonly List<HostRealmSwitchRow> _switches = [];
    private readonly List<(string Name, string Season, string Map)> _players = [];
    private readonly Dictionary<string, List<Button>> _actionButtons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CheckBox> _realmSwitchBoxes = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _busyActions = new(StringComparer.Ordinal);
    private readonly Dictionary<Control, (string En, string Vi)> _localized = [];
    private readonly Dictionary<string, bool> _enabledRules = new(StringComparer.Ordinal);
    private readonly List<(Panel Page, VStack Stack)> _stacks = [];
    private bool _refitting;

    // Header
    private readonly TableLayoutPanel _headerPanel;
    private readonly Label _statusBadgeLabel;
    private readonly Label _serverTitleLabel;
    private readonly Label _metaLabel;
    private readonly Label _statusLineLabel;
    private readonly FlowLayoutPanel _headerActionsPanel;
    private readonly Label _actionStatusLabel;

    // Banners
    private readonly FlowLayoutPanel _bannersContainer;
    private readonly Panel _relayBannerPanel;
    private readonly Label _relayBannerLabel;
    private readonly Panel _countdownBannerPanel;
    private readonly Label _countdownBannerLabel;
    private readonly Panel _actionErrorBannerPanel;
    private readonly Label _actionErrorBannerLabel;
    private readonly Button _dismissActionErrorBtn;

    // Navigation + sections
    private readonly ColumnStyle _navColumnStyle;
    private readonly FlowLayoutPanel _navPanel;
    private readonly Button[] _navButtons = new Button[6];
    private readonly Panel[] _sections = new Panel[6];
    private readonly Panel _bodyScrollPanel;
    private readonly HostSetupPanel _setupPanel;
    private bool _setupOpenedFromSettings;
    private bool _setupCompleted;
    private bool _fullWindowSetupActive;
    private bool _sawNoHostAccount;
    private Icon? _customWindowIcon;
    private int _selectedSection;

    // Overview
    private readonly EqualColumns _kpiTable;
    private readonly Label _kpiOnlineTitle;
    private readonly Label _kpiOnline;
    private readonly Label _kpiOnlineSub;
    private readonly Label _kpiRealmsTitle;
    private readonly Label _kpiRealms;
    private readonly Label _kpiRealmsSub;
    private readonly Label _kpiBackupTitle;
    private readonly Label _kpiBackup;
    private readonly Label _kpiBackupSub;
    private readonly VStack _realmsRowsPanel;
    private readonly Label _overviewEventsLabel;
    private readonly Label _quickGuideBodyLabel;
    private readonly Button _quickGuideBtn;
    private readonly Button _discordBtn;
    private readonly Button _zaloBtn;
    private string? _discordUrl;
    private string? _zaloUrl;

    // Players
    private readonly TextBox _playersSearchBox;
    private readonly Label _playersSearchPlaceholder;
    private readonly VStack _playersRowsPanel;
    private readonly Label _playersCountLabel;

    // Seasons
    private readonly VStack _seasonRowsPanel;
    private readonly ComboBox _restartMinutesCombo;
    private readonly Label _maintenanceStateLabel;
    private readonly Label _boostStateLabel;
    private readonly Label _maintenancePill;
    private readonly Label _boostPill;
    private readonly List<(string Season, Label Pill, Label Sub)> _realmStateLabels = [];
    private readonly Dictionary<string, string> _shownRows = new(StringComparer.Ordinal);
    private readonly SeasonDiagnosticsPoller _diagnosticsPoller;
    private readonly Dictionary<string, Label> _realmDiagnosticsLabels = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Windows.Forms.Timer _diagnosticsTimer;

    // Connection
    private readonly Label _lanAddressLabel;
    private readonly Label _internetAddressLabel;
    private readonly Label _tailscaleAddressLabel;
    private readonly (Label Title, PictureBox Picture, Label Address) _homeCode;
    private readonly (Label Title, PictureBox Picture, Label Address) _tailscaleCode;
    private readonly Label _showTailscalePill;
    private readonly Label _showTailscaleLabel;
    private readonly Label _testOutsideResultLabel;
    private readonly Label _webConnBadge;
    private readonly Label _desktopConnBadge;
    private readonly Label _healthDetailsLabel;
    private readonly Label _portsOutputLabel;

    // Events
    private readonly Label _eventsLabel;

    // Settings
    private readonly CheckBox _keepRunningCheck;
    private readonly CheckBox _alertRealmCheck;
    private readonly CheckBox _alertBackupCheck;
    private readonly CheckBox _alertDiskCheck;
    private readonly CheckBox _alertUpdateCheck;
    private readonly Button _langEnBtn;
    private readonly Button _langViBtn;
    private readonly Label _backupTotalLabel;
    private readonly VStack _backupsRowsPanel;
    private readonly Panel _hubCard;
    private readonly Label _hubLinkStatusLabel;
    private readonly Button _hubLinkBtn;
    private readonly Button _hubUnlinkBtn;

    // Footer
    private readonly TableLayoutPanel _creditFooterPanel;
    private readonly Label _creditFooterLabel;

    // Cached summary state
    private TrayStatus _currentStatus = TrayStatus.Starting;
    private JsonElement? _lastSummary;
    private string? _summaryError;
    private string _gameName = "HNMO";
    private PictureBox? _logoBox;
    private string _logoUrl = string.Empty;
    private Image? _customLogoImage;
    private HostWindowTheme _theme = HostWindowTheme.Default;
    private string _themeKey = string.Empty;
    private string _windowTheme = "green";
    private bool _hasCustomBrand;
    private readonly Dictionary<string, Button> _themeButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Label _themeHintLabel;
    private byte[]? _customLogoBytes;
    private readonly Dictionary<Control, ThemeRole> _themeRoles = [];
    private string _lastVersion = "—";
    private int? _lastUptime;
    private string? _lastServerTime;
    private string? _lastTimeZone;
    private bool? _desktopReady;
    private bool _webGameReady;
    private string? _webGameReason;
    private bool _databaseUp;
    private bool? _maintenanceMode;
    private bool? _weekendBoost;
    private double? _ramUsedMb;
    private double? _freeDiskGb;
    private int? _totalOnline;
    private string _lanUrl = "—";
    private string? _internetUrl;
    private string? _tailscaleUrl;
    private PhoneAddresses _phone = PhoneAddresses.None;
    private bool _countdownActive;
    private DateTimeOffset? _countdownTargetUtc;
    private DateTimeOffset? _stoppingSinceUtc;
    private bool _hasActionError;
    private bool _hubLinked;
    private bool? _hostAccountReady;
    private string? _startupStage;
    private int _startupPercent;
    private string? _startupPhase;
    private string? _startupText;
    private bool _startupFirstRun;
    private int _startupElapsedSeconds;
    private string? _startupError;
    private readonly CardPanel _startupProgressCard;
    private readonly Label _startupProgressTitle;
    private readonly ProgressBar _startupProgressBar;
    private readonly Label _startupProgressStepLabel;
    private readonly Label _startupFirstRunNoticeLabel;
    private readonly CardPanel _interruptedRestoreCard;
    private readonly Label _interruptedRestoreText;
    private string? _interruptedRestoreId;
    private string? _interruptedRestoreTime;
    private readonly CardPanel _noAccountCard;
    private readonly Label _noAccountTitle;
    private readonly Label _noAccountWhy;
    private readonly List<Label> _lockHints = [];
    private string? _hubMaskedEmail;

    public HostWindowForm(TrayAppContext tray)
    {
        this._tray = tray;
        this._diagnosticsPoller = new SeasonDiagnosticsPoller(async (realm, _) =>
            await this._tray.GetJsonAsync($"{SeasonDiagnosticsPoller.Path}?realm={Uri.EscapeDataString(realm)}").ConfigureAwait(false) is { } doc
                ? SeasonDiagnosticsPoller.ParseSnapshot(doc)
                : null);
        this._diagnosticsTimer = new System.Windows.Forms.Timer { Interval = SeasonDiagnosticsPoller.DefaultPollIntervalMs };
        this._diagnosticsTimer.Tick += async (_, _) => await this.PollDiagnosticsOnceAsync().ConfigureAwait(true);
        this.VisibleChanged += (_, _) =>
        {
            if (!this.Visible)
            {
                this._diagnosticsTimer.Stop();
            }
            else if (this._diagnosticsPoller.HasExpandedRealms)
            {
                this._diagnosticsTimer.Start();
            }
        };
        this.FormClosed += (_, _) => this._diagnosticsTimer.Dispose();
        this.SuspendLayout();
        this.Text = "HNMO";
        this.Icon = HnmoLogo.WindowIcon;
        this.AutoScaleDimensions = new SizeF(96F, 96F);
        this.AutoScaleMode = AutoScaleMode.Dpi;
        this.MinimumSize = new Size(800, 600);
        this.Size = new Size(1080, 760);
        this.StartPosition = FormStartPosition.CenterScreen;
        this.BackColor = BgDark;
        this.ForeColor = TextLight;
        this.Font = UiFont(9.5f);

        this.FormClosing += async (_, e) =>
        {
            if (e.CloseReason is CloseReason.WindowsShutDown or CloseReason.ApplicationExitCall)
            {
                return;
            }

            e.Cancel = true;
            if (this._tray.Settings.KeepRunningOnClose || this._tray.IsStoppedByHost)
            {
                this.Hide();
            }
            else if (e.CloseReason == CloseReason.UserClosing)
            {
                await this._tray.ConfirmStopAsync().ConfigureAwait(true);
            }
            else
            {
                this.Hide();
            }
        };

        // ---------- Header (H1, H3, H5): rows sized from real text, buttons wrap instead of hiding ----------
        this._headerPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            BackColor = BgDark,
            Padding = new Padding(18, 8, 18, 4),
        };
        this._headerPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        this._headerPanel.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderLine, 1f);
            e.Graphics.DrawLine(pen, 0, this._headerPanel.Height - 1, this._headerPanel.Width, this._headerPanel.Height - 1);
        };

        var titleRow = NewFlow();
        this._statusBadgeLabel = CreatePillLabel(AmberBadgeBg, AmberAccent);
        this._statusBadgeLabel.Margin = new Padding(0, 5, 12, 0);
        this._serverTitleLabel = new Label
        {
            AutoSize = true,
            Font = UiFont(15f, FontStyle.Bold),
            ForeColor = TextLight,
            BackColor = Color.Transparent,
            Text = this.T("Server Operations", "Điều hành server"),
            UseMnemonic = false,
            Margin = new Padding(0),
        };
        var logo = new PictureBox
        {
            Image = HnmoLogo.Picture,
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(34, 34),
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 10, 0),
            AccessibleName = "HNMO",
        };
        this._logoBox = logo;
        titleRow.Controls.AddRange([logo, this._statusBadgeLabel, this._serverTitleLabel]);
        AddRow(this._headerPanel, titleRow);

        this._metaLabel = NewText(this.FormatMetaText(), 9f, TextMuted);
        AddRow(this._headerPanel, this._metaLabel);

        this._statusLineLabel = NewText(string.Empty, 9.5f, AmberAccent, bold: true);
        this._statusLineLabel.Visible = false;
        AddRow(this._headerPanel, this._statusLineLabel);

        this._headerActionsPanel = NewFlow();
        this._headerActionsPanel.Margin = new Padding(0, 6, 0, 0);
        var adminBtn = this.ActionButton("admin-panel", "Admin panel", "Trang quản trị", ButtonKind.Primary);
        adminBtn.Click += (_, _) =>
        {
            if (this.NoHostAccount)
            {
                this.OpenCreateHostAccount("admin-panel");
            }
            else
            {
                this.RunLocal("admin-panel", this.T("Opened the admin panel.", "Đã mở trang quản trị."), this._tray.OpenAdminPanel);
            }
        };
        var gameBtn = this.ActionButton("web-game", "Web game", "Mở game web", ButtonKind.Normal);
        gameBtn.Click += (_, _) => this.RunLocal("web-game", this.T("Opened the web game.", "Đã mở game web."), this._tray.OpenGame);
        var startBtn = this.ActionButton("start-hnmo", "▷ Start HNMO", "▷ Bật HNMO", ButtonKind.Normal);
        startBtn.Margin = new Padding(12, 0, 6, 6);
        startBtn.Click += async (_, _) => await this.StartHnmoAsync().ConfigureAwait(true);
        var restartBtn = this.ActionButton("restart-hnmo", "↻ Restart HNMO", "↻ Khởi động lại HNMO", ButtonKind.Normal);
        restartBtn.Click += async (_, _) => await this.RestartHnmoAsync().ConfigureAwait(true);
        var stopBtn = this.ActionButton("stop-hnmo", "■ Stop HNMO", "■ Tắt HNMO", ButtonKind.Danger);
        stopBtn.Click += async (_, _) => await this.StopHnmoAsync().ConfigureAwait(true);
        var updateBtn = this.ActionButton(UpdateKey, "⇧ Check for updates", "⇧ Kiểm tra cập nhật", ButtonKind.Normal);
        updateBtn.Margin = new Padding(12, 0, 6, 6);
        updateBtn.Click += async (_, _) => await this.CheckAndUpdateHnmoAsync().ConfigureAwait(true);
        this._actionStatusLabel = new Label
        {
            AutoSize = true,
            ForeColor = TextMuted,
            BackColor = Color.Transparent,
            Font = UiFont(9f),
            UseMnemonic = false,
            Margin = new Padding(8, 8, 0, 0),
            Text = string.Empty,
        };
        this._headerActionsPanel.Controls.AddRange([adminBtn, gameBtn, startBtn, restartBtn, stopBtn, updateBtn, this._actionStatusLabel]);
        AddRow(this._headerPanel, this._headerActionsPanel);

        // ---------- Banners ----------
        this._bannersContainer = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(18, 8, 18, 0),
            Visible = false,
        };
        (this._relayBannerPanel, this._relayBannerLabel, var diagnoseBtn) = this.CreateBanner(NoticeBg, NoticeText, "Open Connection", "Mở Kết nối");
        diagnoseBtn.Click += (_, _) => this.SelectSection(SectionConnection);
        (this._countdownBannerPanel, this._countdownBannerLabel, var cancelRestartBannerBtn) = this.CreateBanner(NoticeBg, NoticeText, "Cancel restart", "Hủy lịch");
        this.RegisterAction("cancel-restart", cancelRestartBannerBtn);
        cancelRestartBannerBtn.Click += async (_, _) => await this.CancelScheduledRestartAsync().ConfigureAwait(true);
        (this._actionErrorBannerPanel, this._actionErrorBannerLabel, this._dismissActionErrorBtn) = this.CreateBanner(RedBadgeBg, RedAccent, "Dismiss", "Đóng");
        this._dismissActionErrorBtn.Click += (_, _) =>
        {
            this._hasActionError = false;
            this.UpdateHeaderBadgeAndBanners();
        };
        // i349: Startup progress bar + "first start takes a few minutes" notice inside the host launcher window (never a browser /starting page).
        this._startupProgressCard = new CardPanel(BgCard, BgDark) { Margin = new Padding(0, 4, 0, 10), Padding = new Padding(20, 14, 20, 14), Visible = true };
        this._startupProgressTitle = NewText(string.Empty, 13f, TextLight, bold: true);
        this.Loc(this._startupProgressTitle, "HNMO is starting...", "HNMO đang khởi động...");
        this._startupProgressBar = new ProgressBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 0,
            Style = ProgressBarStyle.Marquee,
            Height = 16,
            Margin = new Padding(0, 6, 0, 6),
        };
        this._startupProgressStepLabel = NewText(string.Empty, 9.5f, AmberAccent, bold: true);
        this._startupFirstRunNoticeLabel = NewText(string.Empty, 9.5f, TextMuted);
        this.Loc(
            this._startupFirstRunNoticeLabel,
            "First start creates the save game database and takes a few minutes (later starts take about a minute).",
            "Lần khởi động đầu tạo cơ sở dữ liệu game và mất vài phút (các lần sau mất khoảng 1 phút).");
        this._startupProgressCard.AddRow(this._startupProgressTitle);
        this._startupProgressCard.AddRow(this._startupProgressBar);
        this._startupProgressCard.AddRow(this._startupProgressStepLabel);
        this._startupProgressCard.AddRow(this._startupFirstRunNoticeLabel);

        // Owner 21 Dec / i349: no host account yet -> force host sign-up in launcher (Google-first + offline link), opening AdminPanel only on click.
        this._noAccountCard = new CardPanel(GreenBadgeBg, BgDark) { Margin = new Padding(0, 4, 0, 10), Padding = new Padding(20, 14, 20, 14), Visible = false };
        this._noAccountTitle = NewText(string.Empty, 15f, TextLight, bold: true);
        this._noAccountWhy = NewText(string.Empty, 10f, TextLight);
        this.Loc(this._noAccountTitle, "Sign up as host first", "Đăng ký tài khoản chủ server trước");
        this.Loc(
            this._noAccountWhy,
            "Sign up with Google (recommended) or use the offline host link in the admin panel. The other sections open as soon as your host account is ready.",
            "Đăng ký bằng Google (khuyên dùng) hoặc dùng liên kết tạo tài khoản chủ server ngoại tuyến trong trang quản trị. Các mục khác sẽ mở ngay khi tài khoản chủ server sẵn sàng.");
        var createRow = NewFlow();
        var createBtn = this.ActionButton("create-account", "Sign up", "Đăng ký", ButtonKind.Primary);
        createBtn.Font = UiFont(11f, FontStyle.Bold);
        createBtn.EnabledChanged += (_, _) => createBtn.Font = UiFont(11f, FontStyle.Bold);
        createBtn.Click += (_, _) => this.OpenCreateHostAccount("create-account", offline: false);
        var offlineCreateBtn = this.ActionButton("create-account-offline", "Offline host sign-up", "Đăng ký tài khoản chủ server ngoại tuyến", ButtonKind.Normal);
        offlineCreateBtn.Click += (_, _) => this.OpenCreateHostAccount("create-account-offline", offline: true);
        createRow.Controls.AddRange([createBtn, offlineCreateBtn]);
        this._noAccountCard.AddRow(this._noAccountTitle);
        this._noAccountCard.AddRow(this._noAccountWhy);
        this._noAccountCard.AddRow(createRow);

        // i369: a restore which stopped halfway keeps every realm down, the admin panel with it. So the way back is here.
        this._interruptedRestoreCard = new CardPanel(RedBadgeBg, BgDark) { Margin = new Padding(0, 4, 0, 10), Padding = new Padding(20, 14, 20, 14), Visible = false };
        var interruptedTitle = NewText(string.Empty, 13f, TextLight, bold: true);
        this.Loc(interruptedTitle, "The last restore stopped halfway", "Lần khôi phục trước bị dừng giữa chừng");
        this._interruptedRestoreText = NewText(string.Empty, 10f, TextLight);
        var rescueRow = NewFlow();
        var undoRestoreBtn = this.ActionButton("restore-undo", "Get my data back", "Lấy lại dữ liệu", ButtonKind.Primary);
        undoRestoreBtn.Click += async (_, _) => await this.UndoInterruptedRestoreAsync().ConfigureAwait(true);
        var deleteRescueBtn = this.ActionButton("restore-discard", "Delete the rescue copy", "Xóa bản cứu", ButtonKind.Danger);
        deleteRescueBtn.Click += async (_, _) => await this.DeleteRescueCopyAsync().ConfigureAwait(true);
        rescueRow.Controls.AddRange([undoRestoreBtn, deleteRescueBtn]);
        this._interruptedRestoreCard.AddRow(interruptedTitle);
        this._interruptedRestoreCard.AddRow(this._interruptedRestoreText);
        this._interruptedRestoreCard.AddRow(rescueRow);
        this._bannersContainer.Controls.AddRange([this._interruptedRestoreCard, this._startupProgressCard, this._noAccountCard, this._relayBannerPanel, this._countdownBannerPanel, this._actionErrorBannerPanel]);
        this._bannersContainer.SizeChanged += (_, _) =>
        {
            var w = this.BannerWidth();
            foreach (Control banner in this._bannersContainer.Controls)
            {
                banner.Size = new Size(w, banner.GetPreferredSize(new Size(w, 0)).Height);
            }
        };

        // ---------- Body: left menu + section pages ----------
        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = BgDark,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        this._navColumnStyle = new ColumnStyle(SizeType.AutoSize);
        body.ColumnStyles.Add(this._navColumnStyle);
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        this._navPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(10, 10, 6, 10),
            Margin = new Padding(0),
            BackColor = BgDark,
        };
        var navTexts = new (string En, string Vi)[]
        {
            ("Overview", "Tổng quan"),
            ("Players", "Người chơi"),
            ("Seasons", "Season"),
            ("Connection", "Kết nối"),
            ("Events", "Sự kiện"),
            ("Settings", "Cài đặt"),
        };
        for (var i = 0; i < navTexts.Length; i++)
        {
            var index = i;
            var nav = CreateButton(string.Empty, BgDark, TextMuted, BgDark);
            nav.AutoSize = false;
            nav.Size = new Size(142, 40);
            nav.TextAlign = ContentAlignment.MiddleLeft;
            nav.Margin = new Padding(0, 0, 0, 2);
            nav.FlatAppearance.BorderSize = 0;
            nav.Click += (_, _) => this.SelectSection(index);
            this.Loc(nav, navTexts[i].En, navTexts[i].Vi);
            this._navButtons[i] = nav;
            this._navPanel.Controls.Add(nav);
        }

        this.SizeNavButtons();
        this._bodyScrollPanel = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0), BackColor = BgDark };
        for (var i = 0; i < this._sections.Length; i++)
        {
            this._sections[i] = new ScrollPage
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(6, 14, 18, 18),
                BackColor = BgDark,
                Visible = i == 0,
            };
            this._bodyScrollPanel.Controls.Add(this._sections[i]);
        }

        this._headerPanel.TabIndex = 0;
        for (var i = 0; i < this._headerActionsPanel.Controls.Count; i++)
        {
            this._headerActionsPanel.Controls[i].TabIndex = i;
        }

        body.TabIndex = 1;
        this._navPanel.TabIndex = 0;
        for (var i = 0; i < this._navButtons.Length; i++)
        {
            this._navButtons[i].TabIndex = i;
        }

        this._bodyScrollPanel.TabIndex = 1;
        for (var i = 0; i < this._sections.Length; i++)
        {
            this._sections[i].TabIndex = i;
        }

        body.Controls.Add(this._navPanel, 0, 0);
        body.Controls.Add(this._bodyScrollPanel, 1, 0);

        // ---------- Overview ----------
        var overview = this.NewStack(this._sections[SectionOverview]);
        this._kpiTable = new EqualColumns { BackColor = BgDark };
        (var kpi1, this._kpiOnlineTitle, this._kpiOnline, this._kpiOnlineSub) = this.BuildKpiCard("Players online", "Người chơi online", "0", "Across running seasons", "Tổng các season đang chạy");
        (var kpi2, this._kpiRealmsTitle, this._kpiRealms, this._kpiRealmsSub) = this.BuildKpiCard("Seasons running", "Season đang chạy", "0/0", "Waiting for host status...", "Đang chờ trạng thái server...");
        (var kpi3, this._kpiBackupTitle, this._kpiBackup, this._kpiBackupSub) = this.BuildKpiCard("Last backup", "Sao lưu gần nhất", "—", "No backup yet", "Chưa có bản sao lưu");
        this._kpiTable.Controls.AddRange([kpi1, kpi2, kpi3]);
        AddRow(overview, this._kpiTable, bottomGap: 12);

        var realmsCard = new CardPanel();
        realmsCard.AddRow(this.CardTitle("Seasons", "Season"));
        realmsCard.AddRow(this.Hint("Start, restart or stop each season. Turn seasons on/off for the next HNMO start in Seasons.", "Bật, khởi động lại hoặc dừng từng season. Chọn season chạy cùng HNMO trong mục Season."));
        this._realmsRowsPanel = new VStack();
        realmsCard.AddRow(this._realmsRowsPanel);
        AddRow(overview, realmsCard);

        var quickCard = new CardPanel();
        quickCard.AddRow(this.CardTitle("Quick actions", "Thao tác nhanh"));
        var quick = NewFlow();
        var playersBtn = this.ActionButton("online-players", "Online players (0)", "Người chơi online (0)", ButtonKind.Normal);
        playersBtn.Click += (_, _) => this.SelectSection(SectionPlayers);
        var msgAllQuick = this.ActionButton("message-all", "Message all", "Nhắn tất cả", ButtonKind.Normal);
        msgAllQuick.Click += async (_, _) => await this.MessageAllAsync().ConfigureAwait(true);
        var backupQuick = this.ActionButton("backup-now", "↓ Back up now", "↓ Sao lưu ngay", ButtonKind.Primary);
        backupQuick.Click += async (_, _) => await this.TriggerBackupNowAsync().ConfigureAwait(true);
        var historyQuick = this.ActionButton("backup-history", "▤ Backup history & restore", "▤ Lịch sử sao lưu & khôi phục", ButtonKind.Normal);
        historyQuick.Click += async (_, _) => await this.ShowBackupHistoryDialogAsync().ConfigureAwait(true);
        var scheduleQuick = this.ActionButton("schedule-restart", "◷ Schedule restart", "◷ Hẹn khởi động lại", ButtonKind.Normal);
        scheduleQuick.Click += async (_, _) => await this.ScheduleRestartAsync().ConfigureAwait(true);
        var logsQuick = this.ActionButton("view-logs", "≡ View logs", "≡ Xem nhật ký", ButtonKind.Normal);
        logsQuick.Click += async (_, _) => await this.ShowLogsDialogAsync().ConfigureAwait(true);
        var folderQuick = this.ActionButton("open-save-folder", "Open save folder", "Mở thư mục lưu", ButtonKind.Normal);
        folderQuick.Click += (_, _) => this.OpenSaveFolder();
        var settingsQuick = this.ActionButton("settings-language", "Settings & Language (EN / VI)", "Cài đặt & Ngôn ngữ (EN / VI)", ButtonKind.Normal);
        settingsQuick.Click += (_, _) => this.SelectSection(SectionSettings);
        quick.Controls.AddRange([playersBtn, msgAllQuick, backupQuick, historyQuick, scheduleQuick, logsQuick, folderQuick, settingsQuick]);
        quickCard.AddRow(quick);
        this._maintenanceStateLabel = NewText(string.Empty, 9f, TextMuted);
        this._boostStateLabel = NewText(string.Empty, 9f, TextMuted);
        this._maintenancePill = CreatePillLabel(NeutralBadgeBg, TextMuted);
        this._boostPill = CreatePillLabel(NeutralBadgeBg, TextMuted);
        var maintenanceButton = this.ActionButton("maintenance", "Turn on", "Bật", ButtonKind.Normal);
        maintenanceButton.Click += async (_, _) => await this.ToggleMaintenanceWithConfirmAsync().ConfigureAwait(true);
        var boostButton = this.ActionButton("weekend-boost", "Turn on", "Bật", ButtonKind.Normal);
        boostButton.Click += async (_, _) => await this.ToggleWeekendBoostAsync().ConfigureAwait(true);
        quickCard.AddRow(this.SwitchRow("Maintenance mode", "Chế độ bảo trì", this._maintenancePill, maintenanceButton, this._maintenanceStateLabel), bottomGap: 6);
        quickCard.AddRow(this.SwitchRow("Weekend boost (2x EXP)", "Tăng EXP cuối tuần (x2)", this._boostPill, boostButton, this._boostStateLabel));
        AddRow(overview, quickCard);

        var recentCard = new CardPanel();
        recentCard.AddRow(this.CardTitle("Recent activity", "Hoạt động gần đây"));
        this._overviewEventsLabel = NewText("—", 9f, TextMuted);
        recentCard.AddRow(this._overviewEventsLabel);
        AddRow(overview, recentCard);

        var quickHelpCard = new CardPanel();
        quickHelpCard.AddRow(this.CardTitle("Quick help", "Trợ giúp nhanh"));
        this._quickGuideBodyLabel = this.Hint(
            "• Start, restart or stop HNMO and each season independently.\n• Open Web game or Admin panel above. Share LAN or Tailscale addresses in Connection for phones and friends.\n• Click Settings... to open Setup anytime.",
            "• Bật, khởi động lại hoặc dừng HNMO và từng season độc lập.\n• Mở Game web hoặc Trang quản trị ở trên. Xem địa chỉ LAN/Tailscale trong mục Kết nối để chơi trên điện thoại.\n• Bấm Thiết lập trong Cài đặt để mở lại phần thiết lập bất kỳ lúc nào.");
        this._quickGuideBodyLabel.Visible = false;
        var helpButtonsRow = NewFlow();
        this._quickGuideBtn = this.ActionButton("quick-guide", "Quick guide", "Hướng dẫn nhanh", ButtonKind.Normal);
        this._quickGuideBtn.Click += (_, _) =>
        {
            this._quickGuideBodyLabel.Visible = !this._quickGuideBodyLabel.Visible;
            this.RefitSections();
        };
        this._discordBtn = this.ActionButton("community-link-discord", "Discord", "Discord", ButtonKind.Normal);
        this._discordBtn.Visible = false;
        this._discordBtn.Click += (_, _) => this.OpenCommunityUrl(this._discordUrl, "Discord");
        this._zaloBtn = this.ActionButton("community-link-zalo", "Zalo", "Zalo", ButtonKind.Normal);
        this._zaloBtn.Visible = false;
        this._zaloBtn.Click += (_, _) => this.OpenCommunityUrl(this._zaloUrl, "Zalo");
        helpButtonsRow.Controls.AddRange([this._quickGuideBtn, this._discordBtn, this._zaloBtn]);
        quickHelpCard.AddRow(helpButtonsRow);
        quickHelpCard.AddRow(this._quickGuideBodyLabel);
        AddRow(overview, quickHelpCard);

        // ---------- Players ----------
        var players = this.NewStack(this._sections[SectionPlayers]);
        var playersCard = new CardPanel();
        playersCard.AddRow(this.CardTitle("Players online", "Người chơi online"));
        this._playersCountLabel = NewText(string.Empty, 9f, TextMuted);
        playersCard.AddRow(this._playersCountLabel);
        var playersTools = NewFlow();
        this._playersSearchBox = new TextBox
        {
            Dock = DockStyle.Fill,
            BackColor = BgCardInner,
            ForeColor = TextLight,
            BorderStyle = BorderStyle.None,
            PlaceholderText = this.T("Search player…", "Tìm người chơi…"),
        };
        this._playersSearchPlaceholder = new Label
        {
            Dock = DockStyle.Fill,
            BackColor = BgCardInner,
            ForeColor = TextMuted,
            TextAlign = ContentAlignment.MiddleLeft,
            Text = this.T("Search player…", "Tìm người chơi…"),
            Cursor = Cursors.IBeam,
            UseMnemonic = false,
        };
        var cueHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = BgCardInner,
            TabStop = false,
            Cursor = Cursors.IBeam,
        };
        cueHost.Controls.Add(this._playersSearchPlaceholder);
        void syncSearchPlaceholder()
        {
            var showCue = string.IsNullOrEmpty(this._playersSearchBox.Text) && !this._playersSearchBox.Focused;
            cueHost.Visible = showCue;
            if (showCue)
            {
                this._playersSearchBox.Dock = DockStyle.None;
                this._playersSearchBox.Size = Size.Empty;
            }
            else
            {
                this._playersSearchBox.Dock = DockStyle.Fill;
            }
        }
        void focusSearch()
        {
            cueHost.Visible = false;
            this._playersSearchBox.Dock = DockStyle.Fill;
            this._playersSearchBox.Focus();
        }
        cueHost.Click += (_, _) => focusSearch();
        this._playersSearchPlaceholder.Click += (_, _) => focusSearch();
        this._playersSearchBox.TextChanged += (_, _) => { syncSearchPlaceholder(); this.RenderPlayers(); };
        this._playersSearchBox.GotFocus += (_, _) => syncSearchPlaceholder();
        this._playersSearchBox.LostFocus += (_, _) => syncSearchPlaceholder();
        syncSearchPlaceholder();
        var searchWrap = new Panel
        {
            Width = 260,
            Height = 30,
            BackColor = BgCardInner,
            Padding = new Padding(8, 5, 8, 5),
            Margin = new Padding(0, 4, 8, 6),
        };
        searchWrap.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderLine, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, searchWrap.Width - 1, searchWrap.Height - 1);
        };
        searchWrap.Controls.Add(this._playersSearchBox);
        searchWrap.Controls.Add(cueHost);
        cueHost.BringToFront();
        var msgAllBtn = this.ActionButton("message-all", "Message all", "Nhắn tất cả", ButtonKind.Primary);
        msgAllBtn.Click += async (_, _) => await this.MessageAllAsync().ConfigureAwait(true);
        playersTools.Controls.AddRange([searchWrap, msgAllBtn]);
        playersCard.AddRow(playersTools);
        this._playersRowsPanel = new VStack();
        playersCard.AddRow(this._playersRowsPanel);
        playersCard.AddRow(this.Hint("Bans, items and accounts: in the admin panel.", "Cấm, vật phẩm và tài khoản: trong trang quản trị."));
        AddRow(players, playersCard);

        // ---------- Seasons ----------
        var seasons = this.NewStack(this._sections[SectionSeasons]);
        var seasonsCard = new CardPanel();
        seasonsCard.AddRow(this.CardTitle("Seasons", "Season"));
        seasonsCard.AddRow(this.Hint(
            "\"Starts with HNMO\" uses the same rules as the admin panel (Season 6.3, Season 9 and Classic can run alone; Arena needs its base season). Turning a season on or off also starts or stops it now.",
            "\"Chạy cùng HNMO\" dùng cùng quy tắc với trang quản trị (Season 6.3, Season 9 và Classic chạy riêng được; Arena cần season nền). Bật/tắt season cũng khởi động hoặc dừng season ngay."));
        this._seasonRowsPanel = new VStack();
        seasonsCard.AddRow(this._seasonRowsPanel);
        AddRow(seasons, seasonsCard);

        var restartCard = new CardPanel();
        restartCard.AddRow(this.CardTitle("Restart all with warning", "Khởi động lại tất cả có báo trước"));
        restartCard.AddRow(this.Hint("Players see a countdown in the game before HNMO restarts.", "Người chơi thấy đếm ngược trong game trước khi HNMO khởi động lại."));
        var restartRow = NewFlow();
        (var restartComboHost, this._restartMinutesCombo) = this.CreateTouchComboBox(140, new Padding(0, 4, 8, 6));
        var scheduleBtn = this.ActionButton("schedule-restart", "◷ Schedule restart", "◷ Hẹn khởi động lại", ButtonKind.Primary);
        scheduleBtn.Click += async (_, _) => await this.ScheduleRestartAsync().ConfigureAwait(true);
        var cancelRestartBtn = this.ActionButton("cancel-restart", "Cancel scheduled restart", "Hủy lịch khởi động lại", ButtonKind.Normal);
        cancelRestartBtn.Click += async (_, _) => await this.CancelScheduledRestartAsync().ConfigureAwait(true);
        restartRow.Controls.AddRange([restartComboHost, scheduleBtn, cancelRestartBtn]);
        restartCard.AddRow(restartRow);
        AddRow(seasons, restartCard);

        // ---------- Connection ----------
        var connection = this.NewStack(this._sections[SectionConnection]);
        var addrCard = new CardPanel();
        addrCard.AddRow(this.CardTitle("Addresses for players", "Địa chỉ cho người chơi"));
        (this._lanAddressLabel, var copyLan) = this.AddressRow(addrCard, "copy-lan");
        copyLan.Click += (_, _) => this.CopyAddress(this._lanUrl);
        (this._internetAddressLabel, var copyNet) = this.AddressRow(addrCard, "copy-internet");
        copyNet.Click += (_, _) => this.CopyAddress(this._internetUrl);
        (this._tailscaleAddressLabel, var copyTs) = this.AddressRow(addrCard, "copy-tailscale");
        copyTs.Click += (_, _) => this.CopyAddress(this._tailscaleUrl);
        var testRow = NewFlow();
        var testBtn = this.ActionButton("test-outside", "Check connection", "Kiểm tra kết nối", ButtonKind.Normal);
        testBtn.Click += async (_, _) => await this.TestFromOutsideAsync().ConfigureAwait(true);
        testRow.Controls.Add(testBtn);
        addrCard.AddRow(testRow);
        this._testOutsideResultLabel = NewText(string.Empty, 9f, AmberAccent);
        addrCard.AddRow(this._testOutsideResultLabel);
        AddRow(connection, addrCard);

        var phoneCard = new CardPanel();
        phoneCard.AddRow(this.CardTitle("Play on a phone", "Chơi trên điện thoại"));
        phoneCard.AddRow(this.Hint(
            "Scan the code with the phone's camera. Your players find the same codes in their launcher.",
            "Quét mã bằng camera của điện thoại. Người chơi cũng thấy các mã này trong launcher của họ."));
        var codes = NewFlow();
        this._homeCode = AddPhoneCode(codes);
        this._tailscaleCode = AddPhoneCode(codes);
        phoneCard.AddRow(codes);
        this._showTailscalePill = CreatePillLabel(NeutralBadgeBg, TextMuted);
        this._showTailscaleLabel = NewText(string.Empty, 9f, TextMuted);
        var showTailscaleButton = this.ActionButton("show-tailscale", "Turn on", "Bật", ButtonKind.Normal);
        showTailscaleButton.Click += async (_, _) => await this.ToggleShowTailscaleAsync().ConfigureAwait(true);
        phoneCard.AddRow(this.SwitchRow("Show Tailscale to players", "Hiện Tailscale cho người chơi", this._showTailscalePill, showTailscaleButton, this._showTailscaleLabel));
        AddRow(connection, phoneCard);

        var healthCard = new CardPanel();
        healthCard.AddRow(this.CardTitle("Health", "Tình trạng"));
        var pills = NewFlow();
        var webName = NewInlineText("Web game", "Game web");
        this._webConnBadge = CreatePillLabel(AmberBadgeBg, AmberAccent);
        this._webConnBadge.Margin = new Padding(6, 4, 18, 4);
        var deskName = NewInlineText("Desktop game", "Game desktop");
        this._desktopConnBadge = CreatePillLabel(AmberBadgeBg, AmberAccent);
        this._desktopConnBadge.Margin = new Padding(6, 4, 0, 4);
        this.Loc(webName, "Web game", "Game web");
        this.Loc(deskName, "Desktop game", "Game desktop");
        pills.Controls.AddRange([webName, this._webConnBadge, deskName, this._desktopConnBadge]);
        healthCard.AddRow(pills);
        this._healthDetailsLabel = NewText("—", 9f, TextLight);
        healthCard.AddRow(this._healthDetailsLabel);
        var healthBtns = NewFlow();
        var portsBtn = this.ActionButton("diagnose-ports", "Diagnose ports", "Kiểm tra cổng", ButtonKind.Normal);
        portsBtn.Click += async (_, _) => await this.DiagnosePortsAsync().ConfigureAwait(true);
        var logsConn = this.ActionButton("view-logs", "≡ View logs", "≡ Xem nhật ký", ButtonKind.Normal);
        logsConn.Click += async (_, _) => await this.ShowLogsDialogAsync().ConfigureAwait(true);
        healthBtns.Controls.AddRange([portsBtn, logsConn]);
        healthCard.AddRow(healthBtns);
        this._portsOutputLabel = NewText(string.Empty, 9f, TextMuted);
        this._portsOutputLabel.Font = UiFont(9f, FontStyle.Regular, "Consolas");
        healthCard.AddRow(this._portsOutputLabel);
        AddRow(connection, healthCard);

        // ---------- Events ----------
        var events = this.NewStack(this._sections[SectionEvents]);
        var eventsCard = new CardPanel();
        eventsCard.AddRow(this.CardTitle("Events and activity", "Sự kiện và hoạt động"));
        this._eventsLabel = NewText("—", 9f, TextLight);
        eventsCard.AddRow(this._eventsLabel);
        var eventsBtns = NewFlow();
        var timetableBtn = this.ActionButton("event-timetable", "Change the event timetable (admin panel)", "Đổi lịch sự kiện (trang quản trị)", ButtonKind.Normal);
        timetableBtn.Click += (_, _) => this.RunLocal("event-timetable", this.T("Opened the event timetable.", "Đã mở lịch sự kiện."), this._tray.OpenAdminTimetablePage);
        eventsBtns.Controls.Add(timetableBtn);
        eventsCard.AddRow(eventsBtns);
        AddRow(events, eventsCard);

        // ---------- Settings ----------
        var settings = this.NewStack(this._sections[SectionSettings]);
        var winCard = new CardPanel();
        winCard.AddRow(this.CardTitle("Window and alerts", "Cửa sổ và thông báo"));
        this._keepRunningCheck = this.SettingCheck(winCard, "Keep running when this window closes", "Tiếp tục chạy khi đóng cửa sổ này", this._tray.Settings.KeepRunningOnClose, v => this._tray.Settings.KeepRunningOnClose = v);
        this._alertRealmCheck = this.SettingCheck(winCard, "Windows alert: season stopped or restarted", "Thông báo Windows: season dừng hoặc khởi động lại", this._tray.Settings.AlertRealmStoppedOrRestarted, v => this._tray.Settings.AlertRealmStoppedOrRestarted = v);
        this._alertBackupCheck = this.SettingCheck(winCard, "Windows alert: backup failed", "Thông báo Windows: sao lưu thất bại", this._tray.Settings.AlertBackupFailed, v => this._tray.Settings.AlertBackupFailed = v);
        this._alertDiskCheck = this.SettingCheck(winCard, "Windows alert: disk low", "Thông báo Windows: ổ đĩa sắp đầy", this._tray.Settings.AlertDiskLow, v => this._tray.Settings.AlertDiskLow = v);
        this._alertUpdateCheck = this.SettingCheck(winCard, "Windows alert: update ready", "Thông báo Windows: có bản cập nhật", this._tray.Settings.AlertUpdateReady, v => this._tray.Settings.AlertUpdateReady = v);
        var openSetupBtn = CreateButton(HostSetupFlow.Text.SettingsSetupButton(this._tray.Settings.Language == "vi"), BgButton, TextLight, ButtonBorder);
        this.Loc(openSetupBtn, HostSetupFlow.Text.SettingsSetupButton(false), HostSetupFlow.Text.SettingsSetupButton(true));
        openSetupBtn.Click += (_, _) =>
        {
            this._setupOpenedFromSettings = true;
            this.RefreshSetupPanelVisibility();
        };
        winCard.AddRow(openSetupBtn);
        AddRow(settings, winCard);

        var langCard = new CardPanel();
        langCard.AddRow(this.CardTitle("Language", "Ngôn ngữ"));
        var langRow = NewFlow();
        this._langEnBtn = CreateButton("English", BgButton, TextLight, ButtonBorder);
        this._langEnBtn.Click += (_, _) => this.SetLanguage("en");
        this._langViBtn = CreateButton("Tiếng Việt", BgButton, TextLight, ButtonBorder);
        this._langViBtn.Click += (_, _) => this.SetLanguage("vi");
        this.RegisterAction("settings-language", this._langEnBtn);
        this.RegisterAction("settings-language", this._langViBtn);
        langRow.Controls.AddRange([this._langEnBtn, this._langViBtn]);
        langCard.AddRow(langRow);
        AddRow(settings, langCard);

        var themeCard = new CardPanel();
        themeCard.AddRow(this.CardTitle("Window colour", "Màu cửa sổ"));
        this._themeHintLabel = this.Hint(
            "Custom brand colours are currently active and take priority over the preset.",
            "Màu thương hiệu riêng đang được bật và ưu tiên hơn bộ màu sẵn.");
        this._themeHintLabel.Visible = false;
        themeCard.AddRow(this._themeHintLabel);
        var themeRow = NewFlow();
        foreach (var preset in HostWindowTheme.Presets)
        {
            var p = preset;
            var btn = this.CreateButton(this.T(p.EnglishName, p.VietnameseName), BgButton, TextLight, ButtonBorder);
            this.Loc(btn, p.EnglishName, p.VietnameseName);
            btn.Click += async (_, _) => await this.SetWindowThemeAsync(p.Key).ConfigureAwait(true);
            this.RegisterAction("settings-theme", btn);
            this._themeButtons[p.Key] = btn;
            themeRow.Controls.Add(btn);
        }

        themeCard.AddRow(themeRow);
        AddRow(settings, themeCard);

        var backupCard = new CardPanel();
        backupCard.AddRow(this.CardTitle("Backups and files", "Sao lưu và tệp"));
        this._backupTotalLabel = NewText(this.T("No backups yet.", "Chưa có bản sao lưu."), 9f, TextMuted);
        backupCard.AddRow(this._backupTotalLabel);
        var backupBtns = NewFlow();
        var backupNowBtn = this.ActionButton("backup-now", "↓ Back up now", "↓ Sao lưu ngay", ButtonKind.Primary);
        backupNowBtn.Click += async (_, _) => await this.TriggerBackupNowAsync().ConfigureAwait(true);
        var historyBtn = this.ActionButton("backup-history", "▤ Backup history & restore", "▤ Lịch sử sao lưu & khôi phục", ButtonKind.Normal);
        historyBtn.Click += async (_, _) => await this.ShowBackupHistoryDialogAsync().ConfigureAwait(true);
        var folderBtn = this.ActionButton("open-save-folder", "Open save folder", "Mở thư mục lưu", ButtonKind.Normal);
        folderBtn.Click += (_, _) => this.OpenSaveFolder();
        var logsBtn = this.ActionButton("view-logs", "≡ View logs", "≡ Xem nhật ký", ButtonKind.Normal);
        logsBtn.Click += async (_, _) => await this.ShowLogsDialogAsync().ConfigureAwait(true);
        backupBtns.Controls.AddRange([backupNowBtn, historyBtn, folderBtn, logsBtn]);
        backupCard.AddRow(backupBtns);
        this._backupsRowsPanel = new VStack();
        backupCard.AddRow(this._backupsRowsPanel);
        AddRow(settings, backupCard);

        var hubCard = new CardPanel();
        this._hubCard = hubCard;
        var hubTitle = this.CardTitle("HNMO Hub (Google)", "HNMO Hub (Google)");
        hubCard.AddRow(hubTitle);
        this._hubLinkStatusLabel = NewText(this.T("HNMO Hub (Google): Not linked", "HNMO Hub (Google): Chưa liên kết"), 9f, TextMuted);
        hubCard.AddRow(this._hubLinkStatusLabel);
        var hubRow = NewFlow();
        this._hubLinkBtn = this.ActionButton("hub-link", "Link HNMO Hub with Google", "Liên kết HNMO Hub bằng Google", ButtonKind.Primary);
        this._hubLinkBtn.Click += (_, _) => this.RunLocal("hub-link", this.T("Opened HNMO Hub link page.", "Đã mở trang liên kết HNMO Hub."), this._tray.OpenAdminHubLinkPage);
        this._hubUnlinkBtn = this.ActionButton("hub-unlink", "Unlink HNMO Hub", "Hủy liên kết HNMO Hub", ButtonKind.Normal);
        this._hubUnlinkBtn.Visible = false;
        this._hubUnlinkBtn.Click += async (_, _) => await this.UnlinkHubAsync().ConfigureAwait(true);
        hubRow.Controls.AddRange([this._hubLinkBtn, this._hubUnlinkBtn]);
        hubCard.AddRow(hubRow);
        AddRow(settings, hubCard);

        // ---------- Footer (permanent developer credit + disclaimer) ----------
        this._creditFooterPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            BackColor = BgDark,
            Padding = new Padding(12, 4, 12, 4),
        };
        this._creditFooterPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        // One label, so credit and disclaimer wrap together as one left-aligned paragraph (no gap, no second column).
        this._creditFooterLabel = new Label
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.TopLeft,
            ForeColor = TextMuted,
            BackColor = Color.Transparent,
            Font = UiFont(8.25f),
            UseMnemonic = false,
            Margin = new Padding(0),
            Text = this.FooterText(),
        };
        this._creditFooterPanel.Controls.Add(this._creditFooterLabel, 0, 0);

        this._setupPanel = new HostSetupPanel();
        this._setupPanel.SetupCompletedOrClosed += (_, _) =>
        {
            this._setupOpenedFromSettings = false;
            this._setupCompleted = HostSetupFlow.IsChecklistCompletedOrSkipped(
                Path.Combine(this._tray.RootDir, "save"),
                !this.NoHostAccount);
            this.RefreshSetupPanelVisibility();
        };
        this._setupPanel.HostAccountDetected += (_, _) =>
        {
            HostSetupFlow.MarkChecklistPending(Path.Combine(this._tray.RootDir, "save"));
            this._setupCompleted = false;
            this.RefreshSetupPanelVisibility(forceShowForNewAccount: true);
        };
        this._setupPanel.WebViewAvailabilityChanged += (_, _) => this.RefreshSetupPanelVisibility();
        this._setupPanel.StopServerRequested += async (_, _) => await this.StopHnmoAsync().ConfigureAwait(true);

        this.Controls.Add(body);
        this.Controls.Add(this._creditFooterPanel);
        this.Controls.Add(this._bannersContainer);
        this.Controls.Add(this._headerPanel);
        this.Controls.Add(this._setupPanel);

        this._clockTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        this._clockTimer.Tick += (_, _) => this.OnClockTick();
        this._clockTimer.Start();

        this.FillRestartMinutes();
        this.SelectSection(SectionOverview);
        this.RenderAllLists();
        this.ApplyLanguageButtons();
        this.ApplyThemeButtons();
        this.UpdateHeaderBadgeAndBanners();
        this.CaptureInitialThemeRoles(this);
        this.ResumeLayout(true);
    }

    private enum ButtonKind
    {
        Normal,
        Primary,
        Danger,
    }

    public bool IsCreditFooterVisible => this._creditFooterPanel.Visible && this._creditFooterLabel.Visible && this._creditFooterPanel.Height > 0;

    public string CreditFooterText => this._creditFooterLabel.Text;

    internal string CurrentLanguage => this._tray.Settings.Language;

    internal bool IsRelayBannerVisible => this._relayBannerPanel.Visible;

    internal bool IsCountdownBannerVisible => this._countdownBannerPanel.Visible;

    internal string CountdownBannerText => this._countdownBannerLabel.Text;

    internal IReadOnlyList<HostBackupEntry> BackupItems => this._backups;

    internal IReadOnlyList<HostRealmRow> RealmItems => this._realms;

    internal IReadOnlyList<HostRealmSwitchRow> RealmSwitchItems => this._switches;

    internal IReadOnlyList<string> RecentLogEntries => this._recentLog;

    internal int SelectedSection => this._selectedSection;

    /// <summary>Gets every visible action button by action key (tests: nothing may hide in a menu).</summary>
    internal IReadOnlyDictionary<string, List<Button>> ActionButtons => this._actionButtons;

    /// <summary>Gets the per-realm "Starts with HNMO" switches by realm key.</summary>
    internal IReadOnlyDictionary<string, CheckBox> RealmSwitchBoxes => this._realmSwitchBoxes;

    /// <summary>Gets the header status line (summary errors, stopped state).</summary>
    internal string StatusLineText => this._statusLineLabel.Visible ? this._statusLineLabel.Text : string.Empty;

    /// <summary>Gets the header action result / progress text.</summary>
    internal string ActionStatusText => this._actionStatusLabel.Text;

    internal void SurfaceActionError(string message)
    {
        if (this.IsDisposed || string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        if (this.InvokeRequired)
        {
            this.BeginInvoke(() => this.SurfaceActionError(message));
            return;
        }

        this.PushRecent(message);
        this._actionErrorBannerLabel.Text = message;
        this._hasActionError = true;
        this.UpdateHeaderBadgeAndBanners();
    }

    public void SetLanguage(string language)
    {
        this._tray.Settings.Language = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase) ? "vi" : "en";
        this._tray.UpdateMenuLanguage();
        this._tray.SaveSettings();
        this.ApplyLocalization();
    }

    /// <summary>Shows one of the six sections (0 Overview … 5 Settings).</summary>
    /// <param name="index">Section index.</param>
    internal void SelectSection(int index)
    {
        index = Math.Clamp(index, 0, this._sections.Length - 1);
        this._selectedSection = index;
        for (var i = 0; i < this._sections.Length; i++)
        {
            var selected = i == index;
            this._sections[i].Visible = selected;
            this._navButtons[i].BackColor = selected ? (this._theme.IsBranded ? ToColor(this._theme.BgInner) : GreenBadgeBg) : ToColor(this._theme.BgWindow);
            this._navButtons[i].ForeColor = selected ? ToColor(this._theme.AccentOnPanel) : ToColor(this._theme.TextMuted);
            this._navButtons[i].Font = UiFont(10f, selected ? FontStyle.Bold : FontStyle.Regular);
            this._navButtons[i].AccessibleDescription = selected ? "selected" : null;
        }

        this.RefitSections();
    }

    private void SizeNavButtons()
    {
        var scale = Math.Max(1f, this.DeviceDpi / 96f);
        var minW = (int)Math.Round(142f * scale);
        var minH = (int)Math.Round(32f * scale);
        var maxTextW = 0;
        var maxTextH = 0;
        using var boldFont = new Font(this.Font.FontFamily, this.Font.Size * (10f / 9.5f), FontStyle.Bold, this.Font.Unit);
        foreach (var btn in this._navButtons)
        {
            var measured = TextRenderer.MeasureText(btn.Text, boldFont);
            maxTextW = Math.Max(maxTextW, measured.Width);
            maxTextH = Math.Max(maxTextH, measured.Height);
        }

        var navW = Math.Max(minW, maxTextW + (int)Math.Round(28f * scale));
        var navH = Math.Max(minH, maxTextH + (int)Math.Round(14f * scale));
        foreach (var btn in this._navButtons)
        {
            btn.Size = new Size(navW, navH);
        }

        this._navPanel.MinimumSize = new Size(navW + this._navPanel.Padding.Horizontal, 0);
    }

    /// <summary>Clamps MinimumSize and Size so the host window stays cleanly within the screen working area.</summary>
    internal void ApplyResponsiveBounds(Rectangle workingArea, bool clampPosition = false)
    {
        if (workingArea.Width <= 0 || workingArea.Height <= 0)
        {
            return;
        }

        var scale = Math.Max(1f, this.DeviceDpi / 96f);
        var baseMinW = (int)Math.Round(800f * scale);
        var baseMinH = (int)Math.Round(600f * scale);
        this.MinimumSize = new Size(Math.Min(baseMinW, workingArea.Width), Math.Min(baseMinH, workingArea.Height));

        var targetW = Math.Min(this.Width, workingArea.Width);
        var targetH = Math.Min(this.Height, workingArea.Height);
        if (targetW != this.Width || targetH != this.Height)
        {
            this.Size = new Size(targetW, targetH);
        }

        if (clampPosition && this.Left > -10000 && this.Top > -10000)
        {
            var x = Math.Clamp(this.Left, workingArea.Left, Math.Max(workingArea.Left, workingArea.Right - this.Width));
            var y = Math.Clamp(this.Top, workingArea.Top, Math.Max(workingArea.Top, workingArea.Bottom - this.Height));
            if (x != this.Left || y != this.Top)
            {
                this.Location = new Point(x, y);
            }
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        this.ApplyResponsiveBounds(Screen.FromControl(this).WorkingArea, clampPosition: this.StartPosition != FormStartPosition.Manual);
        this.SizeNavButtons();
        this.RefitSections();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        this.ApplyResponsiveBounds(Screen.FromControl(this).WorkingArea, clampPosition: false);
        this.SizeNavButtons();
        this.RefitSections();
    }

    public void ApplyHubLinkStatus(bool isLinked, string? maskedEmail)
    {
        if (this.IsDisposed)
        {
            return;
        }

        if (this.InvokeRequired)
        {
            this.BeginInvoke(() => this.ApplyHubLinkStatus(isLinked, maskedEmail));
            return;
        }

        this._hubLinked = isLinked;
        this._hubMaskedEmail = maskedEmail;
        if (isLinked)
        {
            var identity = string.IsNullOrWhiteSpace(maskedEmail) ? this.T("Linked", "Đã liên kết") : maskedEmail;
            this._hubLinkStatusLabel.Text = this.T($"HNMO Hub (Google): Linked ({identity})", $"HNMO Hub (Google): Đã liên kết ({identity})");
        }
        else
        {
            this._hubLinkStatusLabel.Text = this.T("HNMO Hub (Google): Not linked", "HNMO Hub (Google): Chưa liên kết");
        }

        this._hubLinkBtn.Visible = !isLinked;
        this._hubUnlinkBtn.Visible = isLinked;
    }

    public void UpdateStatus(TrayStatus status)
    {
        if (this._currentStatus != status || this._recentLog.Count == 0)
        {
            if (status == TrayStatus.Stopping && this._currentStatus != TrayStatus.Stopping)
            {
                this._stoppingSinceUtc = DateTimeOffset.UtcNow;
            }

            this._currentStatus = status;
            this.PushRecent(TrayState.StatusText(status, this.SeasonsNotOpen.Count, this._tray.Settings.Language));
        }

        if (status != TrayStatus.Stopping)
        {
            this._stoppingSinceUtc = null;
        }

        if (status is TrayStatus.Stopping)
        {
            this.ShowActionStatus(TrayState.StoppingProgressText(0, this.CurrentLanguage), AmberAccent);
        }
        else if (this._actionStatusLabel.ForeColor == AmberAccent)
        {
            this.ShowActionStatus(string.Empty, TextMuted);
        }

        this.UpdateStatusLine();
        this.UpdateHeaderBadgeAndBanners();
        this.UpdateButtonStates();
    }

    /// <summary>Shows why the status could not be read (H2): visible, with the reason, instead of an endless "Waiting…".</summary>
    /// <param name="reason">Why the summary read failed.</param>
    public void ApplySummaryError(string reason)
    {
        if (this.IsDisposed)
        {
            return;
        }

        if (this.InvokeRequired)
        {
            this.BeginInvoke(() => this.ApplySummaryError(reason));
            return;
        }

        this._summaryError = reason;
        if (this._lastSummary is null)
        {
            this._kpiRealmsSub.Text = TrayState.SummaryErrorText(reason, this.CurrentLanguage);
            this.RenderRealmRows();
        }

        this.UpdateStatusLine();
    }

    public void ApplySummary(JsonElement summary)
    {
        this._lastSummary = summary.Clone();
        this._summaryError = null;
        this._gameName = summary.TryGetProperty("gameName", out var gn) && gn.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(gn.GetString())
            ? gn.GetString()!.Trim()
            : "HNMO";
        this._lastVersion = summary.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "—" : "—";
        this._serverTitleLabel.Text = this._gameName;
        this.Text = this._gameName;
        this._windowTheme = summary.TryGetProperty("windowTheme", out var wt) && wt.ValueKind == JsonValueKind.String
            ? HostWindowTheme.NormalizePresetKey(wt.GetString())
            : "green";
        this._hasCustomBrand = summary.TryGetProperty("hasCustomBrand", out var hcb) && hcb.ValueKind == JsonValueKind.True;
        this._themeHintLabel.Visible = this._hasCustomBrand;
        this.ApplyBrand(
            summary.TryGetProperty("logoUrl", out var lu) && lu.ValueKind == JsonValueKind.String ? lu.GetString() : null,
            summary.TryGetProperty("accentColor", out var ac) && ac.ValueKind == JsonValueKind.String ? ac.GetString() : null,
            summary.TryGetProperty("backgroundColor", out var bc) && bc.ValueKind == JsonValueKind.String ? bc.GetString() : null,
            summary.TryGetProperty("panelColor", out var pc) && pc.ValueKind == JsonValueKind.String ? pc.GetString() : null,
            summary.TryGetProperty("textColor", out var tc) && tc.ValueKind == JsonValueKind.String ? tc.GetString() : null);

        var totalOnline = 0;
        int? uptime = null;
        string? serverTime = null;
        string? timeZone = null;
        this._players.Clear();
        var maint = summary.TryGetProperty("maintenanceMode", out var mmTop) && mmTop.ValueKind == JsonValueKind.True;
        var boost = summary.TryGetProperty("weekendBoost", out var wbTop) && wbTop.ValueKind == JsonValueKind.True;
        var hasTopMaint = summary.TryGetProperty("maintenanceMode", out mmTop) && mmTop.ValueKind is JsonValueKind.True or JsonValueKind.False;
        var hasTopBoost = summary.TryGetProperty("weekendBoost", out wbTop) && wbTop.ValueKind is JsonValueKind.True or JsonValueKind.False;
        var hasSnapshots = false;
        var snapshotOnlineByRealm = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        if (summary.TryGetProperty("snapshots", out var snaps) && snaps.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in snaps.EnumerateArray())
            {
                hasSnapshots = true;
                var snapRealm = s.TryGetProperty("realm", out var rEl) && rEl.ValueKind == JsonValueKind.String ? rEl.GetString() ?? "s6" : "s6";
                if (s.TryGetProperty("onlineCount", out var oc) && oc.ValueKind == JsonValueKind.Number && oc.TryGetInt32(out var cnt))
                {
                    totalOnline += cnt;
                    snapshotOnlineByRealm[snapRealm] = cnt;
                }

                if (uptime is null && s.TryGetProperty("uptimeSeconds", out var up) && up.ValueKind == JsonValueKind.Number && up.TryGetInt32(out var upSec))
                {
                    uptime = upSec;
                }

                serverTime ??= s.TryGetProperty("serverTime", out var st) && st.ValueKind == JsonValueKind.String ? st.GetString() : null;
                timeZone ??= s.TryGetProperty("timeZone", out var tz) && tz.ValueKind == JsonValueKind.String ? tz.GetString() : null;
                maint |= s.TryGetProperty("maintenanceMode", out var mm) && mm.ValueKind == JsonValueKind.True;
                boost |= s.TryGetProperty("weekendBoost", out var wb) && wb.ValueKind == JsonValueKind.True;

                if (s.TryGetProperty("players", out var pls) && pls.ValueKind == JsonValueKind.Array)
                {
                    foreach (var p in pls.EnumerateArray())
                    {
                        var pName = p.TryGetProperty("name", out var pn) && pn.ValueKind == JsonValueKind.String ? pn.GetString() ?? "—" : "—";
                        var pSeason = p.TryGetProperty("season", out var ps) && ps.ValueKind == JsonValueKind.String ? ps.GetString() ?? snapRealm : snapRealm;
                        var pMap = p.TryGetProperty("map", out var pm) && pm.ValueKind == JsonValueKind.String ? pm.GetString() ?? "—" : "—";
                        this._players.Add((pName, pSeason, pMap));
                    }
                }
            }
        }

        this._lastUptime = uptime;
        this._lastServerTime = serverTime;
        this._lastTimeZone = timeZone;
        if (hasSnapshots || maint || (this._maintenanceMode is null && hasTopMaint))
        {
            this._maintenanceMode = maint;
        }

        if (hasSnapshots || boost || (this._weekendBoost is null && hasTopBoost))
        {
            this._weekendBoost = boost;
        }

        this._interruptedRestoreId = summary.TryGetProperty("interruptedRestoreId", out var irEl) && irEl.ValueKind == JsonValueKind.String ? irEl.GetString() : null;
        this._interruptedRestoreTime = summary.TryGetProperty("interruptedRestoreTime", out var irtEl) && irtEl.ValueKind == JsonValueKind.String ? irtEl.GetString() : null;
        this._databaseUp = summary.TryGetProperty("database", out var dbEl) && dbEl.ValueKind == JsonValueKind.True;
        this._webGameReady = summary.TryGetProperty("webGame", out var wEl) && wEl.ValueKind == JsonValueKind.True;
        this._hostAccountReady = summary.TryGetProperty("hostAccountReady", out var harEl) && harEl.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? harEl.GetBoolean()
            : null;
        if (summary.TryGetProperty("startup", out var startupEl) && startupEl.ValueKind == JsonValueKind.Object)
        {
            this._startupStage = startupEl.TryGetProperty("stage", out var stEl) && stEl.ValueKind == JsonValueKind.String ? stEl.GetString() : null;
            this._startupPercent = startupEl.TryGetProperty("percent", out var pcEl) && pcEl.ValueKind == JsonValueKind.Number ? pcEl.GetInt32() : 0;
            this._startupPhase = startupEl.TryGetProperty("phase", out var phEl) && phEl.ValueKind == JsonValueKind.String ? phEl.GetString() : null;
            this._startupText = startupEl.TryGetProperty("text", out var txEl) && txEl.ValueKind == JsonValueKind.String ? txEl.GetString() : null;
            this._startupFirstRun = startupEl.TryGetProperty("firstRun", out var frEl) && frEl.ValueKind == JsonValueKind.True;
            this._startupElapsedSeconds = startupEl.TryGetProperty("elapsedSeconds", out var elEl) && elEl.ValueKind == JsonValueKind.Number ? elEl.GetInt32() : 0;
            this._startupError = startupEl.TryGetProperty("error", out var erEl) && erEl.ValueKind == JsonValueKind.String ? erEl.GetString() : null;
        }
        else
        {
            this._startupStage = null;
            this._startupError = null;
        }
        this._webGameReason = summary.TryGetProperty("webGameReason", out var wgrEl) && wgrEl.ValueKind == JsonValueKind.String ? wgrEl.GetString() : null;
        this._desktopReady = summary.TryGetProperty("desktopReady", out var drEl) && (drEl.ValueKind == JsonValueKind.True || drEl.ValueKind == JsonValueKind.False)
            ? drEl.GetBoolean()
            : null;
        this._ramUsedMb = summary.TryGetProperty("ramUsedMb", out var rEl2) && rEl2.ValueKind == JsonValueKind.Number ? rEl2.GetDouble() : null;

        // disk is an object ({ freeDriveBytes, ... }): reading the object itself as a number threw before and silently
        // dropped the rest of the summary (part of H2).
        this._freeDiskGb = summary.TryGetProperty("disk", out var dEl) && dEl.ValueKind == JsonValueKind.Object
            && dEl.TryGetProperty("freeDriveBytes", out var fEl) && fEl.ValueKind == JsonValueKind.Number && fEl.TryGetInt64(out var freeBytes)
            ? freeBytes / (1024.0 * 1024.0 * 1024.0)
            : null;

        if (summary.TryGetProperty("addresses", out var addr) && addr.ValueKind == JsonValueKind.Object)
        {
            this._lanUrl = addr.TryGetProperty("lanUrl", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString() ?? "—" : "—";
            this._tailscaleUrl = addr.TryGetProperty("tailscaleUrl", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            this._internetUrl = addr.TryGetProperty("internetUrl", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null;
        }

        this._phone = PhoneAddresses.Read(summary);

        // Realms
        this._realms.Clear();
        if (summary.TryGetProperty("realmStatuses", out var realms) && realms.ValueKind == JsonValueKind.Array)
        {
            foreach (var r in realms.EnumerateArray())
            {
                var season = r.TryGetProperty("season", out var sEl) && sEl.ValueKind == JsonValueKind.String ? sEl.GetString() ?? string.Empty : string.Empty;
                var name = r.TryGetProperty("name", out var nEl) && nEl.ValueKind == JsonValueKind.String ? nEl.GetString() ?? season : season;
                var state = r.TryGetProperty("state", out var stEl) && stEl.ValueKind == JsonValueKind.String ? stEl.GetString() ?? "off" : "off";
                var elapsed = r.TryGetProperty("elapsedSeconds", out var elEl) && elEl.ValueKind == JsonValueKind.Number ? (int?)elEl.GetInt32() : null;
                var online = r.TryGetProperty("onlineCount", out var ocEl) && ocEl.ValueKind == JsonValueKind.Number
                    ? ocEl.GetInt32()
                    : snapshotOnlineByRealm.TryGetValue(season, out var snapCnt) ? snapCnt : 0;
                var downReason = r.TryGetProperty("downReason", out var downReasonEl) && downReasonEl.ValueKind == JsonValueKind.String ? downReasonEl.GetString() : null;
                var closedEn = r.TryGetProperty("closedPortsEn", out var closedEnEl) && closedEnEl.ValueKind == JsonValueKind.String ? closedEnEl.GetString() : null;
                var closedVi = r.TryGetProperty("closedPortsVi", out var closedViEl) && closedViEl.ValueKind == JsonValueKind.String ? closedViEl.GetString() : null;
                this._realms.Add(new HostRealmRow(season, name, state, online, elapsed, downReason, closedEn, closedVi, r.TryGetProperty("notOpen", out var notOpenEl) && notOpenEl.ValueKind == JsonValueKind.True,
                    !(r.TryGetProperty("onlineKnown", out var onlineKnownEl) && onlineKnownEl.ValueKind == JsonValueKind.False),
                    !(r.TryGetProperty("visible", out var visibleEl) && visibleEl.ValueKind == JsonValueKind.False)));
            }
        }

        this._switches.Clear();
        if (summary.TryGetProperty("realmSwitches", out var switches) && switches.ValueKind == JsonValueKind.Array)
        {
            foreach (var sw in switches.EnumerateArray())
            {
                var season = sw.TryGetProperty("season", out var sEl) && sEl.ValueKind == JsonValueKind.String ? sEl.GetString() ?? string.Empty : string.Empty;
                if (season.Length == 0)
                {
                    continue;
                }

                this._switches.Add(new HostRealmSwitchRow(
                    season,
                    sw.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.True,
                    sw.TryGetProperty("canToggle", out var ct) && ct.ValueKind == JsonValueKind.True,
                    sw.TryGetProperty("reasonEn", out var re) && re.ValueKind == JsonValueKind.String ? re.GetString() : null,
                    sw.TryGetProperty("reasonVi", out var rv) && rv.ValueKind == JsonValueKind.String ? rv.GetString() : null,
                    sw.TryGetProperty("restarts", out var rs) && rs.ValueKind == JsonValueKind.Array
                        ? rs.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.String).Select(r => r.GetString()!).ToArray()
                        : []));
            }
        }

        var realmOnline = this._realms.Sum(r => r.OnlineCount);
        this._totalOnline = Math.Max(totalOnline, realmOnline);
        this._kpiOnline.Text = this._totalOnline.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var activeRealms = this._realms.Count(r => string.Equals(r.State, "ready", StringComparison.OrdinalIgnoreCase));
        this._kpiRealms.Text = this._realms.Count > 0 ? $"{activeRealms}/{this._realms.Count}" : "0/0";
        this._kpiRealmsSub.Text = this._realms.Count > 0
            ? string.Join(" · ", this._realms.Select(r => r.Name))
            : this.T("No seasons are set up yet.", "Chưa có season nào được cài đặt.");

        // Desktop readiness fallback from running realm state if explicit desktopReady omitted (supports Classic 0.97d and S6+)
        this._desktopReady ??= this._realms.Any(r => r.State == "ready");

        // Backups (including HasDatabaseDump)
        this._backups.Clear();
        if (summary.TryGetProperty("backups", out var backupsEl) && backupsEl.ValueKind == JsonValueKind.Array)
        {
            this.ReadBackups(backupsEl);
        }

        var latestBackup = this._backups.FirstOrDefault();
        if (latestBackup is null && summary.TryGetProperty("lastBackup", out var lbEl) && lbEl.ValueKind == JsonValueKind.Object)
        {
            latestBackup = ReadBackup(lbEl);
        }

        this._kpiBackup.Text = latestBackup is not null ? TrayState.FormatBackupClockTime(latestBackup.CreatedSydney) : "—";
        this._kpiBackupSub.Text = latestBackup is not null
            ? TrayState.FormatBackupDumpBadge(latestBackup.HasDatabaseDump, this.CurrentLanguage)
            : this.T("No backup yet", "Chưa có bản sao lưu");

        // Recent events from HNMO
        this._serverEvents.Clear();
        if (summary.TryGetProperty("recentEvents", out var recEl) && recEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var ev in recEl.EnumerateArray())
            {
                var ts = ev.TryGetProperty("time", out var tEl) && tEl.ValueKind == JsonValueKind.String ? tEl.GetString() : null;
                var msg = ev.TryGetProperty("message", out var mEl) && mEl.ValueKind == JsonValueKind.String ? mEl.GetString() : null;
                if (!string.IsNullOrWhiteSpace(msg) && TrayState.FormatRecentActivityLine(msg, this.CurrentLanguage) is not null)
                {
                    this._serverEvents.Add((ts, msg!));
                }
            }
        }

        // Scheduled restart countdown
        if (summary.TryGetProperty("scheduledRestart", out var sr) && sr.ValueKind == JsonValueKind.Object
            && sr.TryGetProperty("active", out var act) && act.ValueKind == JsonValueKind.True)
        {
            this._countdownActive = true;
            if (sr.TryGetProperty("targetUtc", out var tgtEl) && tgtEl.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(tgtEl.GetString(), out var parsedTarget))
            {
                this._countdownTargetUtc = parsedTarget;
            }
            else if (sr.TryGetProperty("remainingSeconds", out var remEl) && remEl.ValueKind == JsonValueKind.Number && remEl.TryGetInt32(out var rem))
            {
                this._countdownTargetUtc = DateTimeOffset.UtcNow.AddSeconds(Math.Max(0, rem));
            }
        }
        else
        {
            this._countdownActive = false;
            this._countdownTargetUtc = null;
        }

        this._metaLabel.Text = this.FormatMetaText();
        this.ApplyStateTexts();
        this.RenderAllLists();
        this.UpdateStatusLine();
        this.UpdateHeaderBadgeAndBanners();
        this.UpdateButtonStates();
    }

    public void PushRecent(string message)
    {
        var formatted = TrayState.FormatRecentActivityLine(message, this.CurrentLanguage) ?? message;
        this._recentLog.Insert(0, $"{DateTime.Now:HH:mm}   {TrayState.TruncateNotice(formatted, 120)}");
        if (this._recentLog.Count > 8)
        {
            this._recentLog.RemoveRange(8, this._recentLog.Count - 8);
        }

        this.RenderRecent();
    }

    private static bool IsRealmUp(string state) => state is "ready" or "starting" or "restarting";

    private static HostBackupEntry? ReadBackup(JsonElement b)
    {
        var file = b.TryGetProperty("fileName", out var fn) && fn.ValueKind == JsonValueKind.String ? fn.GetString() ?? string.Empty : string.Empty;
        if (string.IsNullOrWhiteSpace(file))
        {
            return null;
        }

        var size = b.TryGetProperty("sizeBytes", out var sb) && sb.ValueKind == JsonValueKind.Number && sb.TryGetInt64(out var sz) ? sz : 0L;
        var created = b.TryGetProperty("createdSydney", out var cs) && cs.ValueKind == JsonValueKind.String ? cs.GetString() ?? string.Empty : string.Empty;
        var hasDump = b.TryGetProperty("hasDatabaseDump", out var hd) && hd.ValueKind == JsonValueKind.True;
        return new HostBackupEntry(file, size, created, hasDump);
    }

    private void ReadBackups(JsonElement array)
    {
        this._backups.Clear();
        foreach (var b in array.EnumerateArray())
        {
            if (ReadBackup(b) is { } entry)
            {
                this._backups.Add(entry);
            }
        }
    }

    private string T(string en, string vi) => TrayState.L(en, vi, this._tray.Settings.Language);

    private string FooterText() => TrayState.DeveloperCreditText(this._tray.Settings.Language) + this.DisclaimerText();

    private string DisclaimerText() => TrayState.L(
        " · HNMO Developments only develops the software; this server is run by its host.",
        " · HNMO Developments chỉ phát triển phần mềm; server này do chủ server vận hành.",
        this._tray.Settings.Language);

    private bool HnmoUp => !this._tray.IsStoppedByHost && this._currentStatus == TrayStatus.Ready && !this.StartupFailed;

    private bool HostAnswers => !this._tray.IsStoppedByHost && this._lastSummary is not null && this._summaryError is null && this._currentStatus is not (TrayStatus.Stopping or TrayStatus.Stopped);

    private void ApplyLocalization()
    {
        foreach (var (control, (en, vi)) in this._localized)
        {
            control.Text = this.T(en, vi);
        }

        this._serverTitleLabel.Text = this._lastSummary is not null ? this._gameName : this.T("Server Operations", "Điều hành server");
        this._creditFooterLabel.Text = this.FooterText();
        this._playersSearchBox.PlaceholderText = this.T("Search player…", "Tìm người chơi…");
        this._playersSearchPlaceholder.Text = this.T("Search player…", "Tìm người chơi…");
        this.SizeNavButtons();
        this.ApplyHubLinkStatus(this._hubLinked, this._hubMaskedEmail);
        this.FillRestartMinutes();
        this.ApplyLanguageButtons();
        this.ApplyThemeButtons();

        if (this._lastSummary is { } summary)
        {
            this.ApplySummary(summary);
        }
        else
        {
            this._kpiRealmsSub.Text = this._summaryError is { } err
                ? TrayState.SummaryErrorText(err, this.CurrentLanguage)
                : this.T("Waiting for host status...", "Đang chờ trạng thái server...");
            this._kpiBackupSub.Text = this.T("No backup yet", "Chưa có bản sao lưu");
            this.ApplyStateTexts();
            this.RenderAllLists();
            this.UpdateStatusLine();
            this.UpdateHeaderBadgeAndBanners();
            this.UpdateButtonStates();
        }
    }

    private void ApplyLanguageButtons()
    {
        var vi = this.CurrentLanguage == "vi";
        StyleButton(this._langEnBtn, vi ? ButtonKind.Normal : ButtonKind.Primary, this._theme);
        StyleButton(this._langViBtn, vi ? ButtonKind.Primary : ButtonKind.Normal, this._theme);
    }

    private void ApplyThemeButtons()
    {
        foreach (var (key, btn) in this._themeButtons)
        {
            StyleButton(btn, string.Equals(key, this._windowTheme, StringComparison.OrdinalIgnoreCase) ? ButtonKind.Primary : ButtonKind.Normal, this._theme);
        }
    }

    private void FillRestartMinutes()
    {
        var selected = Math.Max(0, this._restartMinutesCombo.SelectedIndex);
        this._restartMinutesCombo.Items.Clear();
        this._restartMinutesCombo.Items.AddRange([this.T("in 5 minutes", "sau 5 phút"), this.T("in 10 minutes", "sau 10 phút"), this.T("in 30 minutes", "sau 30 phút")]);
        this._restartMinutesCombo.SelectedIndex = Math.Min(selected, 2);
    }

    /// <summary>
    /// Gets a value indicating whether HNMO reported that no host account exists yet. Only an explicit <c>false</c> from
    /// the summary locks the window; a missing or unknown value never locks it.
    /// </summary>
    internal bool NoHostAccount => this._hostAccountReady == false;

    /// <summary>Gets a value indicating whether a restore stopped halfway and its rescue copy is there (i369).</summary>
    internal bool HasInterruptedRestore => !string.IsNullOrEmpty(this._interruptedRestoreId);

    /// <summary>Gets the names of the seasons which didn't start or have a closed port.</summary>
    internal IReadOnlyList<string> SeasonsNotOpen => this._realms.Where(r => r.NotOpen).Select(r => r.Name).ToList();

    /// <summary>Gets a value indicating whether HNMO reported that its start failed and no season came up since.</summary>
    internal bool StartupFailed => this._startupStage == "failed" && !this._realms.Any(r => r.State is "ready" or "starting" or "restarting");

    internal bool IsStartupInProgress =>
        this._startupStage == "starting"
        || (this._startupStage is null && this._currentStatus == TrayStatus.Starting && this._summaryError is null);

    /// <summary>
    /// The only actions open while there is no host account (#753 review): the header (sign up, Web game,
    /// Start / Restart / Stop HNMO), cancelling a scheduled restart, and reading the logs. Every other button, switch and
    /// the restart-minutes picker is locked.
    /// </summary>
    internal static readonly IReadOnlySet<string> AllowedWithoutHostAccount = new HashSet<string>(StringComparer.Ordinal)
    {
        "create-account", "create-account-offline", "admin-panel", "web-game", "start-hnmo", "restart-hnmo", "stop-hnmo", "cancel-restart", "view-logs",
        "restore-undo", "restore-discard", // i369: the realms are down, so nobody can sign up before this is solved
        "settings-language", // owner 21 Dec: EN / VI can be switched before the host account exists
    };

    /// <summary>The key of the update button.</summary>
    internal const string UpdateKey = "update-hnmo";

    /// <summary>Gets or sets the answer to the update question in tests, instead of the dialog.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<string, bool>? ConfirmForTest { get; set; }

    /// <summary>Gets the texts of the "create the host account first" hints shown in locked sections.</summary>
    internal IReadOnlyList<string> LockHintTexts => this._lockHints.Select(l => l.Text).ToList();

    private static readonly int[] AccountLockedSections = [SectionPlayers, SectionConnection, SectionEvents, SectionSettings];

    private void OpenCreateHostAccount(string key, bool offline = false) =>
        this.RunLocal(key, this.T("Opened the host sign-up page.", "Đã mở trang đăng ký tài khoản chủ server."), () => this._tray.OpenCreateHostAccountPage(offline));

    /// <summary>
    /// No host account yet (owner 21 Dec / i349): Admin panel becomes "Sign up" / "Đăng ký", and Players, Connection, Events and
    /// Settings are locked with a hint. Switches back as soon as the summary says the account exists.
    /// </summary>
    private void ApplyReadyTexts(bool locked)
    {
        var effectiveStatus = this.StartupFailed ? TrayStatus.Error : this._currentStatus;
        var suffixEn = this.HnmoUp ? string.Empty : TrayState.NotReadySuffix(effectiveStatus, "en");
        var suffixVi = this.HnmoUp ? string.Empty : TrayState.NotReadySuffix(effectiveStatus, "vi");
        this.SetActionText(
            "admin-panel",
            (locked ? "Sign up" : "Admin panel") + suffixEn,
            (locked ? "Đăng ký" : "Trang quản trị") + suffixVi);
        this.SetActionText(
            "web-game",
            "Web game" + suffixEn,
            "Mở game web" + suffixVi);
    }

    private void ApplyHostAccountState()
    {
        var locked = this.NoHostAccount;
        this.ApplyReadyTexts(locked);
        var hintsPresent = this._lockHints.Count > 0;
        foreach (var (page, stack) in this._stacks)
        {
            var index = Array.IndexOf(this._sections, page);
            if (Array.IndexOf(AccountLockedSections, index) < 0)
            {
                continue;
            }

            foreach (Control row in stack.Controls)
            {
                if (!this._lockHints.Contains(row))
                {
                    // Owner 21 Dec: the EN / VI language row stays usable without a host account.
                    row.Enabled = !locked || row.Contains(this._langEnBtn) || row == this._langEnBtn.Parent;
                }
            }

            if (locked && !hintsPresent)
            {
                var hint = NewText(string.Empty, 10.5f, AmberAccent, bold: true);
                hint.Margin = new Padding(0, 0, 0, 10);
                this.Loc(hint, "Create the host account first", "Tạo tài khoản chủ server trước");
                stack.AddRow(hint);
                stack.Controls.SetChildIndex(hint, 0);
                this._lockHints.Add(hint);
            }
        }

        if (!locked && hintsPresent)
        {
            foreach (var hint in this._lockHints)
            {
                this._localized.Remove(hint);
                hint.Parent?.Controls.Remove(hint);
                hint.Dispose();
            }

            this._lockHints.Clear();
        }

        this._noAccountCard.Visible = locked;
        var saveDir = Path.Combine(this._tray.RootDir, "save");
        if (this.NoHostAccount)
        {
            this._sawNoHostAccount = true;
        }
        else if (this._sawNoHostAccount)
        {
            // Account just appeared during this launcher run: record pending checklist so it stays open across polls/restarts.
            HostSetupFlow.MarkChecklistPending(saveDir);
            this._sawNoHostAccount = false;
        }

        this._setupCompleted = HostSetupFlow.IsChecklistCompletedOrSkipped(saveDir, !this.NoHostAccount);
        this.RefreshSetupPanelVisibility();
    }

    private void RefreshSetupPanelVisibility(bool forceShowForNewAccount = false)
    {
        var wantsSetup = forceShowForNewAccount
            || HostSetupFlow.ShouldShowSetupByItself(!this.NoHostAccount, this._setupCompleted)
            || this._setupOpenedFromSettings;
        // Never show the embedded setup pane before HNMO is Ready: before Ready show only the progress card.
        var showSetup = wantsSetup && this.HnmoUp;
        // Only when HNMO is ready, no interrupted restore waits, and the host account doesn't exist yet:
        // otherwise "Get my data back" and Stop/Restart must stay visible.
        var fullWindowSetup = showSetup
            && this.NoHostAccount
            && this._setupPanel.IsWebViewAvailable
            && !this.HasInterruptedRestore;
        var hideNoAccountCard = showSetup && this._setupPanel.IsWebViewAvailable;
        this._fullWindowSetupActive = fullWindowSetup;
        this._setupPanel.Visible = showSetup;
        this._headerPanel.Visible = !fullWindowSetup;
        this._bannersContainer.Visible = !fullWindowSetup;
        this._creditFooterPanel.Visible = !fullWindowSetup;
        this._noAccountCard.Visible = this.NoHostAccount && !hideNoAccountCard;
        this.UpdateStatusLine();
        if (!showSetup)
        {
            return;
        }

        this._setupPanel.BringToFront();
        var adminPort = TrayState.ReadPorts(this._tray.RootDir).AdminPort;
        var adminBaseUrl = TrayState.AdminUrl(adminPort).TrimEnd('/');
        var saveDir = Path.Combine(this._tray.RootDir, "save");
        var hostToken = TrayState.ReadHostToken(this._tray.RootDir);
        this._setupPanel.UpdateState(
            adminBaseUrl,
            saveDir,
            hostToken,
            hasAdminAccount: !this.NoHostAccount || forceShowForNewAccount,
            setupCompleted: this._setupCompleted,
            isVietnamese: string.Equals(this._tray.Settings.Language, "vi", StringComparison.OrdinalIgnoreCase),
            openedFromSettings: this._setupOpenedFromSettings);
    }

    private void ApplyStateTexts()
    {
        this.ApplyHostAccountState();
        this.ShowSwitch("maintenance", this._maintenancePill, this._maintenanceMode, AmberBadgeBg, AmberAccent);
        this.ShowSwitch("weekend-boost", this._boostPill, this._weekendBoost, GreenBadgeBg, GreenAccent);
        var online = this._totalOnline ?? 0;
        this.SetActionText("online-players", $"Online players ({online})", $"Người chơi online ({online})");
        this._maintenanceStateLabel.Text = this._maintenanceMode switch
        {
            true => this.T("Maintenance mode is ON: only admins can log in.", "Đang bảo trì: chỉ quản trị viên đăng nhập được."),
            false => this.T("Maintenance mode is off: players can log in.", "Không bảo trì: người chơi đăng nhập bình thường."),
            null => this.T("Maintenance mode: status unavailable.", "Chế độ bảo trì: chưa đọc được trạng thái."),
        };
        this._boostStateLabel.Text = this._weekendBoost switch
        {
            true => this.T("Weekend boost is ON (double EXP).", "Đang tăng EXP cuối tuần (x2)."),
            false => this.T("Weekend boost is off.", "Không tăng EXP cuối tuần."),
            null => this.T("Weekend boost: status unavailable.", "Tăng EXP cuối tuần: chưa đọc được trạng thái."),
        };

        this.SetActionEnabledRule("maintenance", this._maintenanceMode.HasValue);
        this.SetActionEnabledRule("weekend-boost", this._weekendBoost.HasValue);

        this._lanAddressLabel.Text = this.T($"Home network: {this._lanUrl}", $"Mạng gia đình: {this._lanUrl}");
        this._internetAddressLabel.Text = this.T(
            $"Internet: {(string.IsNullOrWhiteSpace(this._internetUrl) ? "not set up" : this._internetUrl)}",
            $"Internet: {(string.IsNullOrWhiteSpace(this._internetUrl) ? "chưa cài đặt" : this._internetUrl)}");
        this._tailscaleAddressLabel.Text = this.T(
            $"Tailscale: {(string.IsNullOrWhiteSpace(this._tailscaleUrl) ? "not found on this computer" : this._tailscaleUrl)}",
            $"Tailscale: {(string.IsNullOrWhiteSpace(this._tailscaleUrl) ? "không có trên máy này" : this._tailscaleUrl)}");
        if (this._tailscaleAddressLabel.Parent is { } tailscaleRow)
        {
            tailscaleRow.Visible = !string.IsNullOrWhiteSpace(this._tailscaleUrl);
        }
        this.SetActionEnabledRule("copy-internet", !string.IsNullOrWhiteSpace(this._internetUrl));
        this.SetActionEnabledRule("copy-tailscale", !string.IsNullOrWhiteSpace(this._tailscaleUrl));
        this.ShowPhone();

        var desktopReady = this._desktopReady ?? false;
        this._healthDetailsLabel.Text =
            $"{this.T("Database", "Cơ sở dữ liệu")}: {(this._databaseUp ? this.T("healthy", "bình thường") : this.T("not answering", "không phản hồi"))}\n" +
            $"{this.T("Free disk", "Ổ đĩa còn trống")}: {(this._freeDiskGb.HasValue ? $"{this._freeDiskGb.Value:F1} GB" : "—")}  ·  RAM: {(this._ramUsedMb.HasValue ? $"{this._ramUsedMb.Value:F0} MB" : "—")}" +
            (string.IsNullOrWhiteSpace(this._webGameReason) || this._webGameReady ? string.Empty : $"\n{this.T("Web game reason", "Lý do game web")}: {this._webGameReason}") +
            (desktopReady || this._lastSummary is null ? string.Empty : $"\n{this.T("No season accepts desktop players yet.", "Chưa có season nhận người chơi desktop.")}");
    }

    // What is on now stands in the pill, what a click does stands on the button: never both in one label.
    private static (Label Title, PictureBox Picture, Label Address) AddPhoneCode(FlowLayoutPanel codes)
    {
        var cell = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 0, 18, 8),
        };
        var title = NewText(string.Empty, 10f, TextLight, bold: true);
        var picture = new PictureBox { Size = new Size(168, 168), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White, Margin = new Padding(0, 4, 0, 4) };
        var address = NewText(string.Empty, 9f, TextMuted);
        title.MaximumSize = address.MaximumSize = new Size(220, 0);
        cell.Controls.AddRange([title, picture, address]);
        codes.Controls.Add(cell);
        return (title, picture, address);
    }

    private static void ShowPhoneCode((Label Title, PictureBox Picture, Label Address) code, string title, string? url, byte[]? png, string missing)
    {
        code.Title.Text = title;
        // Addresses for players above already displays Home network / Tailscale URLs; only show text here when QR is absent or unavailable.
        var showAddressText = png is null || string.IsNullOrWhiteSpace(url);
        code.Address.Text = showAddressText ? (url ?? missing) : string.Empty;
        code.Address.Visible = showAddressText;
        code.Picture.Visible = png is not null;
        if (png is null || (code.Picture.Tag is byte[] shown && shown.AsSpan().SequenceEqual(png)))
        {
            return;
        }

        using var stream = new MemoryStream(png);
        using var loaded = Image.FromStream(stream);
        var old = code.Picture.Image;
        code.Picture.Image = new Bitmap(loaded);
        code.Picture.Tag = png;
        old?.Dispose();
    }

    private void ShowPhone()
    {
        var homeMissing = this._phone.PhonePlayAllowed == false
            ? this.T("Phone play is off for this server.", "Chơi trên điện thoại đang tắt cho server này.")
            : this.T("This computer is in no home network.", "Máy này không ở trong mạng gia đình nào.");
        var tailscaleMissing = this._phone.PhonePlayAllowed == false
            ? this.T("Phone play is off for this server.", "Chơi trên điện thoại đang tắt cho server này.")
            : this._phone.TailscaleAllowed == false
                ? this.T("Tailscale is off for this server.", "Tailscale đang tắt cho server này.")
                : this.T("Tailscale isn't running on this computer.", "Tailscale không chạy trên máy này.");
        ShowPhoneCode(this._homeCode, this.T("Same Wi-Fi", "Cùng Wi-Fi"), this._phone.HomeUrl, this._phone.HomeQr, homeMissing);
        ShowPhoneCode(this._tailscaleCode, "Tailscale", this._phone.TailscaleUrl, this._phone.TailscaleQr, tailscaleMissing);
        this.ShowSwitch("show-tailscale", this._showTailscalePill, this._phone.ShownToPlayers, GreenBadgeBg, GreenAccent);
        this._showTailscaleLabel.Text = this._phone switch
        {
            { ShownToPlayers: true } => this.T("The players' launcher shows the Tailscale code. It works for phones which joined your Tailscale network.", "Launcher của người chơi hiện mã Tailscale. Mã dùng được cho điện thoại đã vào mạng Tailscale của bạn."),
            { TailscaleUrl: null } => this.T("Start Tailscale on this computer first.", "Hãy mở Tailscale trên máy này trước."),
            _ => this.T("Players don't get the Tailscale address.", "Người chơi không nhận được địa chỉ Tailscale."),
        };

        // Without Tailscale there is nothing to show; what is on can always be turned off.
        this.SetActionEnabledRule("show-tailscale", this._phone is { ShownToPlayers: { } shownNow } && (shownNow || this._phone.TailscaleUrl is not null));
    }

    private void ShowSwitch(string key, Label pill, bool? isOn, Color onBack, Color onFore)
    {
        var text = isOn switch
        {
            true => this.T("On", "Đang bật"),
            false => this.T("Off", "Đang tắt"),
            null => this.T("Unknown", "Chưa rõ"),
        };
        SetPill(pill, text, isOn is true ? onBack : NeutralBadgeBg, isOn is true ? onFore : TextMuted);
        this.SetActionText(key, isOn is true ? "Turn off" : "Turn on", isOn is true ? "Tắt" : "Bật");
        if (this._actionButtons.TryGetValue(key, out var switchBtns))
        {
            foreach (var b in switchBtns)
            {
                if (!b.IsDisposed)
                {
                    b.AccessibleDescription = text;
                }
            }
        }
    }

    private CardPanel SwitchRow(string en, string vi, Label pill, Button button, Label explanation)
    {
        var row = new CardPanel(ToColor(this._theme.BgInner), ToColor(this._theme.BgCard), ToColor(this._theme.BorderLine)) { Padding = new Padding(12, 6, 12, 6) };
        var title = NewText(this.T(en, vi), 10f, TextLight, bold: true);
        this._localized[title] = (en, vi);
        title.Padding = new Padding(0, 0, 10, 0);
        title.Margin = new Padding(0, 7, 10, 3);
        pill.Margin = new Padding(0, 6, 10, 2);
        explanation.Margin = new Padding(6, 9, 0, 3);
        var flow = NewFlow();
        flow.Controls.AddRange([title, pill, button, explanation]);
        row.AddRow(flow);
        return row;
    }

    private void OnClockTick()
    {
        this._metaLabel.Text = this.FormatMetaText();
        if (this._countdownActive)
        {
            this.UpdateCountdownBannerText();
        }

        if (this._currentStatus == TrayStatus.Stopping && this._stoppingSinceUtc is { } since)
        {
            this.ShowActionStatus(TrayState.StoppingProgressText((int)(DateTimeOffset.UtcNow - since).TotalSeconds, this.CurrentLanguage), AmberAccent);
        }
    }

    private string FormatMetaText() =>
        $"{this._gameName} Host  ·  v{TrayState.FormatOrDash(this._lastVersion)}  ·  {this.T("Uptime", "Hoạt động")}: {TrayState.FormatDuration(this._lastUptime)}  ·  {TrayState.FormatOrDash(this._lastServerTime)} {TrayState.TimeZoneText(this._lastTimeZone)}  ·  ◷ {DateTime.Now:HH:mm:ss}";

    private void UpdateStatusLine()
    {
        string? text = null;
        if (this._tray.IsStoppedByHost && this._currentStatus is TrayStatus.Stopped or TrayStatus.Error)
        {
            text = this.T("HNMO is stopped. Press Start HNMO to start it again.", "HNMO đã tắt. Bấm Bật HNMO để chạy lại.");
        }
        else if (this._currentStatus == TrayStatus.Error || this.StartupFailed)
        {
            var reason = TrayState.ReadStartError(this._tray.RootDir, DateTimeOffset.UtcNow.AddDays(-1), new System.Globalization.CultureInfo(this.CurrentLanguage));
            text = !string.IsNullOrWhiteSpace(reason)
                ? reason
                : this.T("HNMO could not start. Press Start HNMO to try again, or open the log.", "HNMO không khởi động được. Bấm Bật HNMO để thử lại hoặc mở nhật ký.");
        }
        else if (this._summaryError is { } err && this.HnmoUp)
        {
            text = TrayState.SummaryErrorText(err, this.CurrentLanguage);
        }

        this._statusLineLabel.Text = text ?? string.Empty;
        this._statusLineLabel.Visible = text is not null;

        var isVi = string.Equals(this.CurrentLanguage, "vi", StringComparison.OrdinalIgnoreCase);
        var isError = this._currentStatus == TrayStatus.Error || this.StartupFailed;
        var setupStatus = text;
        if (string.IsNullOrWhiteSpace(setupStatus))
        {
            setupStatus = this._currentStatus switch
            {
                TrayStatus.Starting => this.T("Starting HNMO…", "Đang khởi động HNMO…"),
                TrayStatus.Stopping => this.T("Stopping HNMO…", "Đang tắt HNMO…"),
                TrayStatus.Stopped => this.T("HNMO is stopped.", "HNMO đã tắt."),
                _ => null,
            };
        }

        // Show the setup bar's Stop button ONLY while the header's upper Stop button is hidden (full-window setup).
        var showSetupStop = this._fullWindowSetupActive && this.IsActionAllowed("stop-hnmo");
        this._setupPanel.UpdateServerStatus(setupStatus, isError, isVi, showSetupStop);
    }

    private void UpdateHeaderBadgeAndBanners()
    {
        var anySeasonRunning = this._realms.Any(r => IsRealmUp(r.State));
        var badgeStatus = this.StartupFailed ? TrayStatus.Error : this._currentStatus;
        var (badgeText, tone) = TrayState.ResolveHostBadge(
            badgeStatus,
            this._desktopReady,
            this._webGameReady,
            this._maintenanceMode ?? false,
            this.CurrentLanguage,
            anySeasonRunning);

        var (badgeBack, badgeFore) = ColorsForTone(tone);
        this._statusBadgeLabel.BackColor = badgeBack;
        this._statusBadgeLabel.ForeColor = badgeFore;
        this._statusBadgeLabel.Text = "●  " + badgeText;
        SizePill(this._statusBadgeLabel);

        var desktopReady = this._desktopReady ?? false;
        if (this._webGameReady)
        {
            SetPill(this._webConnBadge, this.T("Ready", "Sẵn sàng"), GreenBadgeBg, GreenAccent);
        }
        else if (desktopReady)
        {
            SetPill(this._webConnBadge, this.T("Relay error", "Kết nối game web lỗi"), AmberBadgeBg, AmberAccent);
        }
        else
        {
            SetPill(this._webConnBadge, this.T("Not ready", "Chưa sẵn sàng"), AmberBadgeBg, AmberAccent);
        }

        if (desktopReady)
        {
            SetPill(this._desktopConnBadge, this.T("Ready", "Sẵn sàng"), GreenBadgeBg, GreenAccent);
        }
        else
        {
            SetPill(this._desktopConnBadge, this.T("Not ready", "Chưa sẵn sàng"), AmberBadgeBg, AmberAccent);
        }

        var relayWarning = desktopReady && !this._webGameReady && this.HnmoUp;
        this._relayBannerPanel.Visible = relayWarning;
        if (relayWarning)
        {
            this._relayBannerLabel.Text = this.T(
                "Web relay not ready. Desktop players can still connect.",
                "Kết nối game web chưa sẵn sàng. Người chơi desktop vẫn có thể kết nối.");
        }

        this._actionErrorBannerPanel.Visible = this._hasActionError;
        this._countdownBannerPanel.Visible = this._countdownActive;
        if (this._countdownActive)
        {
            this.UpdateCountdownBannerText();
        }

        var showStartup = this.IsStartupInProgress || this._startupStage == "failed";
        this._startupProgressCard.Visible = showStartup;
        if (showStartup)
        {
            if (this._startupStage == "failed")
            {
                this.Loc(this._startupProgressTitle, "HNMO did not start", "HNMO chưa khởi động được");
            }
            else
            {
                this.Loc(this._startupProgressTitle, "HNMO is starting...", "HNMO đang khởi động...");
            }

            if (this._startupStage == "failed")
            {
                this._startupProgressBar.Style = ProgressBarStyle.Continuous;
                this._startupProgressBar.Value = Math.Clamp(this._startupPercent, 0, 100);
                this._startupProgressStepLabel.ForeColor = RedAccent;
                this._startupProgressStepLabel.Text = string.IsNullOrWhiteSpace(this._startupError)
                    ? this.T("Start failed. Check save/logs.", "Khởi động thất bại. Xem save/logs.")
                    : this._startupError;
            }
            else if (this._startupStage == "starting")
            {
                if (this._startupPercent > 0)
                {
                    this._startupProgressBar.Style = ProgressBarStyle.Continuous;
                    this._startupProgressBar.Value = Math.Clamp(this._startupPercent, 0, 100);
                }
                else
                {
                    this._startupProgressBar.Style = ProgressBarStyle.Marquee;
                }

                this._startupProgressStepLabel.ForeColor = AmberAccent;
                this._startupProgressStepLabel.Text = TrayState.StartupStepLabel(
                    this._startupPercent,
                    this._startupPhase,
                    this._startupText,
                    this._startupElapsedSeconds,
                    this.CurrentLanguage);
            }
            else
            {
                this._startupProgressBar.Style = ProgressBarStyle.Marquee;
                this._startupProgressStepLabel.ForeColor = AmberAccent;
                this._startupProgressStepLabel.Text = this.T("Preparing HNMO...", "Đang chuẩn bị HNMO...");
            }

            this._startupFirstRunNoticeLabel.Visible = this._startupFirstRun || this._hostAccountReady != true;
        }

        this._interruptedRestoreCard.Visible = this.HasInterruptedRestore;
        this._interruptedRestoreText.Text = this.T(
            $"The seasons can't start now. Your data from before the restore ({TrayState.FormatOrDash(this._interruptedRestoreTime)}) is safe.",
            $"Hiện chưa bật được season nào. Dữ liệu trước khi khôi phục ({TrayState.FormatOrDash(this._interruptedRestoreTime)}) vẫn còn.");
        var hideNoAccountCard = this._setupPanel.Visible && this._setupPanel.IsWebViewAvailable;
        this._noAccountCard.Visible = this.NoHostAccount && !hideNoAccountCard;
        this._bannersContainer.Visible = !this._fullWindowSetupActive
            && (this.HasInterruptedRestore || showStartup || relayWarning || this._countdownActive || this._hasActionError || this._noAccountCard.Visible);
        var bw = this.BannerWidth();
        foreach (Control banner in this._bannersContainer.Controls)
        {
            banner.Size = new Size(bw, banner.GetPreferredSize(new Size(bw, 0)).Height);
            banner.PerformLayout();
        }
    }

    /// <summary>
    /// Banner width. The container is docked to the top of the window, so its width is the window's; reading the window
    /// keeps the first "Create the host account first" card right even before the hidden container was laid out.
    /// </summary>
    private int BannerWidth()
    {
        var outer = this._bannersContainer.Parent is { } host && host.ClientSize.Width > 0
            ? host.ClientSize.Width
            : this._bannersContainer.ClientSize.Width;
        return Math.Max(200, outer - this._bannersContainer.Padding.Horizontal);
    }

    private void UpdateCountdownBannerText()
    {
        var remaining = this._countdownTargetUtc is { } target
            ? Math.Max(0, (int)Math.Ceiling((target - DateTimeOffset.UtcNow).TotalSeconds))
            : 0;
        var clock = TrayState.FormatCountdownClock(remaining);
        this._countdownBannerLabel.Text = this.T(
            $"Server restart scheduled in {clock}",
            $"Khởi động lại server sau {clock}");
    }

    // ------------------------------------------------------------------ lists

    private void RenderAllLists()
    {
        this.RenderRealmRows();
        this.RenderPlayers();
        this.RenderBackupRows();
        this.RenderRecent();
        this.RefreshCommunityLinks();
        this.ApplyStateTexts();
        this.RefitSections();
    }

    private void RefreshCommunityLinks()
    {
        var links = HostSetupFlow.ReadCommunityLinks(this.ResolveSaveDirectory());
        this._discordUrl = links.DiscordUrl;
        this._zaloUrl = links.ZaloUrl;
        this._discordBtn.Visible = !string.IsNullOrWhiteSpace(this._discordUrl);
        this._zaloBtn.Visible = !string.IsNullOrWhiteSpace(this._zaloUrl);
    }

    private string ResolveSaveDirectory() => Path.Combine(this._tray.RootDir, "save");

    private void OpenCommunityUrl(string? url, string label)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        this.RunLocal(
            "community-link-" + label.ToLowerInvariant(),
            this.T($"Opened {label}.", $"Đã mở {label}."),
            () => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }));
    }

    private void RenderRecent()
    {
        var formattedServer = new List<string>();
        foreach (var (ts, raw) in this._serverEvents)
        {
            if (TrayState.FormatRecentActivityLine(raw, this.CurrentLanguage) is { } localized)
            {
                formattedServer.Add(string.IsNullOrWhiteSpace(ts) ? localized : $"{ts}   {localized}");
            }
        }

        var lines = formattedServer.Count > 0 ? formattedServer : this._recentLog;
        this._overviewEventsLabel.Text = lines.Count == 0 ? "—" : string.Join(Environment.NewLine, lines.Take(4));
        var all = new List<string>();
        all.AddRange(formattedServer);
        foreach (var local in this._recentLog)
        {
            all.Add(this.T("(this window) ", "(cửa sổ này) ") + local);
        }

        this._eventsLabel.Text = all.Count == 0
            ? this.T("No events yet. Actions and server events appear here.", "Chưa có sự kiện nào. Các thao tác và sự kiện của server sẽ hiện ở đây.")
            : string.Join(Environment.NewLine, all);
        this.RefitSections();
    }

    // The status is read every 1.5 s. Rows are only built anew when they differ; building them each time made the window flicker.
    private bool RowsChanged(string list, string content)
    {
        if (this._shownRows.TryGetValue(list, out var shown) && shown == content)
        {
            return false;
        }

        this._shownRows[list] = content;
        return true;
    }

    private void RenderRealmRows()
    {
        var rows = this._realms.Select(r => $"{r.Season}|{r.Name}|{r.DownReason}|{r.ClosedPortsEn}|{r.Visible}").Concat(this._switches.Select(s => s.ToString()));
        if (this.RowsChanged("realms", $"{this.CurrentLanguage}|{this._summaryError}|{this._lastSummary is null}\n{string.Join('\n', rows)}"))
        {
            using var pause = new PaintPause(this._sections[this._selectedSection]);
            this.ClearDynamicActions("realm-");
            this._realmSwitchBoxes.Clear();
            this._realmStateLabels.Clear();
            this.FillRealmRows(this._realmsRowsPanel, includeSwitch: false);
            this.FillRealmRows(this._seasonRowsPanel, includeSwitch: true);
        }

        foreach (var (season, pill, sub) in this._realmStateLabels)
        {
            this.ShowRealmState(this._realms.FirstOrDefault(r => string.Equals(r.Season, season, StringComparison.OrdinalIgnoreCase)), pill, sub);
        }

        foreach (var (season, box) in this._realmSwitchBoxes)
        {
            box.Checked = this._switches.FirstOrDefault(s => string.Equals(s.Season, season, StringComparison.OrdinalIgnoreCase)) is { Enabled: true };
        }

        this.UpdateButtonStates();
    }

    private void ShowRealmState(HostRealmRow? realm, Label pill, Label sub)
    {
        var state = this.HnmoUp ? realm?.State ?? "off" : "off";
        var (back, fore) = GetRealmStateColors(state);
        SetPill(pill, TrayState.RealmStateLabel(state, realm?.ElapsedSeconds, this.CurrentLanguage), back, fore);
        var online = realm?.OnlineCount ?? 0;
        sub.Text = state == "ready"
            ? this.T($"{online} players online", $"{online} người chơi online")
            : IsRealmUp(state)
                ? this.T("First start takes a few minutes", "Lần đầu khởi động mất vài phút")
                : this.T("Not accepting connections", "Chưa mở kết nối");
    }

    private void FillRealmRows(VStack target, bool includeSwitch)
    {
        target.SuspendLayout();
        target.ClearRows();
        var rows = new List<(string Season, string Name, HostRealmRow? Realm)>();
        foreach (var realm in this._realms)
        {
            rows.Add((realm.Season, realm.Name, realm));
        }

        if (includeSwitch)
        {
            foreach (var sw in this._switches)
            {
                if (!rows.Any(r => string.Equals(r.Season, sw.Season, StringComparison.OrdinalIgnoreCase)))
                {
                    rows.Add((sw.Season, RealmDisplayName(sw.Season), null));
                }
            }
        }

        if (rows.Count == 0)
        {
            var waiting = this._summaryError is { } err
                ? TrayState.SummaryErrorText(err, this.CurrentLanguage)
                : this._lastSummary is null
                    ? this.T("Waiting for host status...", "Đang chờ trạng thái server...")
                    : this.T("No seasons are set up yet.", "Chưa có season nào được cài đặt.");
            AddRow(target, NewText(waiting, 9f, this._summaryError is null ? TextMuted : AmberAccent));
            target.ResumeLayout(true);
            return;
        }

        foreach (var (season, name, realm) in rows)
        {
            AddRow(target, this.BuildRealmRow(season, name, realm, includeSwitch), bottomGap: 8);
        }

        target.ResumeLayout(true);
        this.RefitSections();
    }

    private string RealmDisplayName(string season) => season.ToLowerInvariant() switch
    {
        "s6" => "Season 6.3",
        "s9" => "Season 9",
        "arena" => this.T("Arena", "Đấu trường (Arena)"),
        "classic" => this.T("Classic 0.97d", "Classic 0.97d"),
        _ => season,
    };

    private Control BuildRealmRow(string season, string name, HostRealmRow? realm, bool includeSwitch)
    {
        var row = new CardPanel(ToColor(this._theme.BgInner), ToColor(this._theme.BgCard), ToColor(this._theme.BorderLine)) { Padding = new Padding(12, 8, 12, 8) };
        this._themeRoles[row] = ThemeRole.Inner;
        var head = NewFlow();
        var title = new Label
        {
            AutoSize = true,
            Font = UiFont(10f, FontStyle.Bold),
            ForeColor = ToColor(this._theme.TextPrimary),
            BackColor = Color.Transparent,
            Text = name,
            UseMnemonic = false,
            Margin = new Padding(0, 3, 10, 3),
        };
        this._themeRoles[title] = ThemeRole.TextPrimary;
        var statePill = CreatePillLabel(NeutralBadgeBg, TextMuted);
        statePill.Margin = new Padding(0, 2, 10, 2);
        var sub = new Label
        {
            AutoSize = true,
            Font = UiFont(9f),
            ForeColor = ToColor(this._theme.TextMuted),
            BackColor = Color.Transparent,
            UseMnemonic = false,
            Margin = new Padding(0, 5, 0, 3),
        };
        this._themeRoles[sub] = ThemeRole.TextMuted;
        this.ShowRealmState(realm, statePill, sub);
        this._realmStateLabels.Add((season, statePill, sub));
        head.Controls.AddRange([title, statePill, sub]);
        row.AddRow(head);

        var buttons = NewFlow();
        var display = name;
        var startBtn = this.ActionButton($"realm-start:{season}", "▷ Start", "▷ Bật", ButtonKind.Normal, localize: false);
        startBtn.Click += async (_, _) => await this.RealmActionAsync(season, display, "start").ConfigureAwait(true);
        var restartBtn = this.ActionButton($"realm-restart:{season}", "↻ Restart", "↻ Khởi động lại", ButtonKind.Normal, localize: false);
        restartBtn.Click += async (_, _) => await this.RealmActionAsync(season, display, "restart").ConfigureAwait(true);
        var stopBtn = this.ActionButton($"realm-stop:{season}", "■ Stop", "■ Dừng", ButtonKind.Danger, localize: false);
        stopBtn.Click += async (_, _) => await this.RealmActionAsync(season, display, "stop").ConfigureAwait(true);
        var diagBtn = this.ActionButton(
            $"realm-diag:{season}",
            this._diagnosticsPoller.IsExpanded(season) ? "▾ Diagnostics" : "▸ Diagnostics",
            this._diagnosticsPoller.IsExpanded(season) ? "▾ Chẩn đoán" : "▸ Chẩn đoán",
            ButtonKind.Normal,
            localize: false);
        buttons.Controls.AddRange([startBtn, restartBtn, stopBtn, diagBtn]);

        HostRealmSwitchRow? sw = this._switches.FirstOrDefault(s => string.Equals(s.Season, season, StringComparison.OrdinalIgnoreCase));
        if (includeSwitch && sw is not null)
        {
            var box = new CheckBox
            {
                AutoSize = true,
                MinimumSize = new Size(0, this.TouchMinHeight()),
                ForeColor = TextLight,
                BackColor = Color.Transparent,
                Checked = sw.Enabled,
                Text = this.T("Starts with HNMO", "Chạy cùng HNMO"),
                Margin = new Padding(14, 7, 0, 4),
                UseMnemonic = false,
            };
            box.Paint += PaintDisabledCheckText;
            AttachDarkFocusRing(box);
            box.Click += async (_, _) => await this.ToggleRealmEnabledAsync(sw, box).ConfigureAwait(true);
            this._realmSwitchBoxes[season] = box;
            buttons.Controls.Add(box);
        }

        row.AddRow(buttons);

        if (realm is { Visible: false })
        {
            var hiddenRow = NewFlow();
            hiddenRow.Controls.Add(NewText(this.T("Hidden from players", "Đang ẩn với người chơi"), 8.75f, AmberAccent));
            var showBtn = this.ActionButton($"realm-show:{season}", "Show again", "Hiện lại", ButtonKind.Normal, localize: false);
            showBtn.Click += async (_, _) => await this.ShowRealmAgainAsync(season, display).ConfigureAwait(true);
            hiddenRow.Controls.Add(showBtn);
            row.AddRow(hiddenRow);
        }

        var formattedDownReason = TrayState.DownReasonText(realm?.DownReason, this._tray.Settings.Language);
        if (!string.IsNullOrWhiteSpace(formattedDownReason) && realm?.ClosedPortsEn is null) // the ports are named below
        {
            row.AddRow(NewText(formattedDownReason, 8.75f, AmberAccent));
        }

        if (realm is { ClosedPortsEn: { } closedEn } && this.HnmoUp)
        {
            row.AddRow(NewText(this.T(closedEn, realm.ClosedPortsVi ?? closedEn), 8.75f, AmberAccent));
        }

        if (includeSwitch && sw is { CanToggle: false })
        {
            var reason = this.CurrentLanguage == "vi" ? sw.ReasonVi ?? sw.ReasonEn : sw.ReasonEn ?? sw.ReasonVi;
            if (!string.IsNullOrWhiteSpace(reason))
            {
                var prefix = sw.Enabled ? this.T("Can't turn off: ", "Không tắt được: ") : this.T("Can't turn on: ", "Không bật được: ");
                row.AddRow(NewText(prefix + reason, 8.75f, AmberAccent));
            }
        }

        var diagLabel = NewText(
            this._diagnosticsPoller.GetDisplayText(season) ?? this.T("Loading diagnostics...", "Đang tải chẩn đoán..."),
            8.5f,
            ToColor(this._theme.TextMuted));
        diagLabel.MaximumSize = new Size(740, 0);
        diagLabel.Visible = this._diagnosticsPoller.IsExpanded(season);
        this._realmDiagnosticsLabels[season] = diagLabel;
        row.AddRow(diagLabel);
        diagBtn.Click += async (_, _) =>
        {
            bool nextExpanded = !this._diagnosticsPoller.IsExpanded(season);
            this._diagnosticsPoller.SetExpanded(season, nextExpanded);
            diagBtn.Text = nextExpanded
                ? this.T("▾ Diagnostics", "▾ Chẩn đoán")
                : this.T("▸ Diagnostics", "▸ Chẩn đoán");
            diagLabel.Text = this.T("Loading diagnostics...", "Đang tải chẩn đoán...");
            diagLabel.Visible = nextExpanded;
            if (this._diagnosticsPoller.HasExpandedRealms)
            {
                this._diagnosticsTimer.Start();
                await this.PollDiagnosticsOnceAsync().ConfigureAwait(true);
            }
            else
            {
                this._diagnosticsTimer.Stop();
            }
        };

        return row;
    }

    private async Task PollDiagnosticsOnceAsync()
    {
        if (!this._diagnosticsPoller.HasExpandedRealms)
        {
            this._diagnosticsTimer.Stop();
            return;
        }

        var updates = await this._diagnosticsPoller.PollExpandedOnceAsync(this.CurrentLanguage).ConfigureAwait(true);
        foreach (var (season, text) in updates)
        {
            if (this._realmDiagnosticsLabels.TryGetValue(season, out var lbl) && !lbl.IsDisposed)
            {
                lbl.Text = text;
            }
        }
    }

    private void RenderPlayers()
    {
        var filter = this._playersSearchBox.Text.Trim();
        if (!this.RowsChanged("players", $"{this.CurrentLanguage}|{filter}\n{string.Join('\n', this._players)}"))
        {
            this.UpdateButtonStates();
            return;
        }

        using var pause = new PaintPause(this._sections[this._selectedSection]);
        this.ClearDynamicActions("player-");
        var panel = this._playersRowsPanel;
        panel.SuspendLayout();
        panel.ClearRows();
        var shown = 0;
        foreach (var (name, season, map) in this._players)
        {
            if (filter.Length > 0 && !name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            shown++;
            var row = new CardPanel(ToColor(this._theme.BgInner), ToColor(this._theme.BgCard), ToColor(this._theme.BorderLine)) { Padding = new Padding(10, 6, 10, 6) };
            var grid = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Color.Transparent,
                Margin = new Padding(0),
                Padding = new Padding(0),
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var info = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = TextLight,
                BackColor = Color.Transparent,
                Text = $"{name}  ·  {season.ToUpperInvariant()}  ·  {map}",
                UseMnemonic = false,
                Margin = new Padding(0, 4, 12, 4),
            };
            var playerName = name;
            var playerSeason = season;
            var btnFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Color.Transparent,
                Anchor = AnchorStyles.Right,
                Margin = new Padding(0),
                Padding = new Padding(0),
            };
            var msgBtn = this.ActionButton($"player-message:{season}:{name}", "Message", "Nhắn", ButtonKind.Normal, localize: false);
            msgBtn.Margin = new Padding(0, 0, 6, 0);
            msgBtn.Click += async (_, _) => await this.MessagePlayerAsync(playerSeason, playerName).ConfigureAwait(true);
            var kickBtn = this.ActionButton($"player-kick:{season}:{name}", "✕ Kick", "✕ Đá khỏi game", ButtonKind.Danger, localize: false);
            kickBtn.Margin = new Padding(0);
            kickBtn.Click += async (_, _) => await this.KickPlayerAsync(playerSeason, playerName).ConfigureAwait(true);
            btnFlow.Controls.AddRange([msgBtn, kickBtn]);
            grid.Controls.Add(info, 0, 0);
            grid.Controls.Add(btnFlow, 1, 0);
            row.AddRow(grid);
            AddRow(panel, row, bottomGap: 6);
        }

        if (shown == 0)
        {
            AddRow(panel, NewText(
                this._players.Count == 0 ? this.T("No players online.", "Không có người chơi trực tuyến.") : this.T("No player matches the search.", "Không có người chơi khớp tìm kiếm."),
                9f,
                TextMuted));
        }

        this._playersCountLabel.Text = this.T($"{this._players.Count} online now", $"{this._players.Count} người đang online");
        this._playersSearchBox.PlaceholderText = this.T("Search player…", "Tìm người chơi…");
        this._playersSearchPlaceholder.Text = this.T("Search player…", "Tìm người chơi…");
        panel.ResumeLayout(true);
        this.RefitSections();
        this.UpdateButtonStates();
    }

    private void RenderBackupRows()
    {
        if (!this.RowsChanged("backups", $"{this.CurrentLanguage}\n{string.Join('\n', this._backups)}"))
        {
            this.UpdateButtonStates();
            return;
        }

        using var pause = new PaintPause(this._sections[this._selectedSection]);
        this.ClearDynamicActions("restore:");
        var panel = this._backupsRowsPanel;
        panel.SuspendLayout();
        panel.ClearRows();
        var totalBytes = this._backups.Sum(b => b.SizeBytes);
        this._backupTotalLabel.Text = this._backups.Count == 0
            ? this.T("No backups yet. Back up now creates an archive with save files and the PostgreSQL dump.", "Chưa có bản sao lưu. Sao lưu ngay tạo bản lưu dữ liệu và CSDL PostgreSQL.")
            : this.T(
                $"{this._backups.Count} backup(s)  ·  Total {TrayState.FormatBackupSize(totalBytes)}",
                $"{this._backups.Count} bản sao lưu  ·  Tổng {TrayState.FormatBackupSize(totalBytes)}");

        foreach (var backup in this._backups.Take(3))
        {
            AddRow(panel, this.BuildBackupRowControl(backup), bottomGap: 6);
        }

        panel.ResumeLayout(true);
        this.UpdateButtonStates();
    }

    private Control BuildBackupRowControl(HostBackupEntry backup)
    {
        var row = new CardPanel(ToColor(this._theme.BgInner), ToColor(this._theme.BgCard), ToColor(this._theme.BorderLine)) { Padding = new Padding(10, 6, 10, 6) };
        row.AddRow(new Label
        {
            AutoSize = true,
            Font = UiFont(9f, FontStyle.Bold),
            ForeColor = TextLight,
            BackColor = Color.Transparent,
            Text = backup.FileName,
            UseMnemonic = false,
        });
        var flow = NewFlow();
        var meta = new Label
        {
            AutoSize = true,
            Font = UiFont(8.5f),
            ForeColor = TextMuted,
            BackColor = Color.Transparent,
            Text = $"{TrayState.FormatOrDash(backup.CreatedSydney)}  ·  {TrayState.FormatBackupSize(backup.SizeBytes)}",
            UseMnemonic = false,
            Margin = new Padding(0, 7, 10, 0),
        };
        var dumpPill = CreatePillLabel(backup.HasDatabaseDump ? GreenBadgeBg : AmberBadgeBg, backup.HasDatabaseDump ? GreenAccent : AmberAccent);
        dumpPill.Text = "●  " + TrayState.FormatBackupDumpBadge(backup.HasDatabaseDump, this.CurrentLanguage);
        SizePill(dumpPill);
        dumpPill.Margin = new Padding(0, 4, 10, 0);
        var restoreBtn = this.ActionButton($"restore:{backup.FileName}", "Restore", "Khôi phục", ButtonKind.Normal, localize: false);
        restoreBtn.Click += async (_, _) => await this.ConfirmAndRestoreBackupAsync(backup).ConfigureAwait(true);
        flow.Controls.AddRange([meta, dumpPill, restoreBtn]);
        row.AddRow(flow);
        return row;
    }

    // ------------------------------------------------------------------ actions

    /// <summary>
    /// Runs one window action: its buttons are disabled while it runs, then the result shows in the header, in Recent
    /// activity and in <c>save/logs/tray.log</c>; failures also show in the red banner.
    /// </summary>
    private async Task RunActionAsync(string key, string runningText, Func<Task<(bool Ok, string? Message)>> work, string okText)
    {
        if (!this._busyActions.Add(key))
        {
            return;
        }

        this.UpdateButtonStates();
        this.ShowActionStatus(runningText, TextMuted);
        TrayLog.Write(this._tray.RootDir, $"[{key}] {runningText}");
        try
        {
            var (ok, message) = await work().ConfigureAwait(true);
            if (ok)
            {
                var text = string.IsNullOrWhiteSpace(message) ? okText : message!;
                this.ShowActionStatus(text, GreenAccent);
                this.PushRecent(text);
                TrayLog.Write(this._tray.RootDir, $"[{key}] OK: {text}");
            }
            else
            {
                var text = string.IsNullOrWhiteSpace(message) ? this.T("The action failed.", "Thao tác thất bại.") : message!;
                this.ShowActionStatus(text, RedAccent);
                TrayLog.Write(this._tray.RootDir, $"[{key}] FAILED: {text}");
                this.SurfaceActionError(text);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or HttpRequestException or TaskCanceledException)
        {
            var text = this.T("The action failed: ", "Thao tác thất bại: ") + ex.Message;
            this.ShowActionStatus(text, RedAccent);
            TrayLog.Write(this._tray.RootDir, $"[{key}] FAILED: {ex.Message}");
            this.SurfaceActionError(text);
        }
        finally
        {
            this._busyActions.Remove(key);
            if (!this.IsDisposed)
            {
                this.UpdateButtonStates();
            }
        }
    }

    private void RunLocal(string key, string okText, Action action)
    {
        try
        {
            action();
            this.ShowActionStatus(okText, GreenAccent);
            this.PushRecent(okText);
            TrayLog.Write(this._tray.RootDir, $"[{key}] OK: {okText}");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            var text = this.T("Could not open it: ", "Không mở được: ") + ex.Message;
            this.ShowActionStatus(text, RedAccent);
            TrayLog.Write(this._tray.RootDir, $"[{key}] FAILED: {ex.Message}");
            this.SurfaceActionError(text);
        }
    }

    private async Task<(bool Ok, string? Message)> PostAsync(string path, object body)
    {
        var res = await this._tray.PostJsonDetailedAsync(path, body).ConfigureAwait(true);
        if (!res.IsSuccess)
        {
            return (false, res.ErrorMessage);
        }

        if (res.Body is { ValueKind: JsonValueKind.Object } obj)
        {
            var okFalse = obj.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.False;
            var kickedFalse = obj.TryGetProperty("kicked", out var kickedEl) && kickedEl.ValueKind == JsonValueKind.False;
            if (okFalse || kickedFalse)
            {
                var msg = obj.TryGetProperty("message", out var mEl) && mEl.ValueKind == JsonValueKind.String ? mEl.GetString()
                    : obj.TryGetProperty("error", out var eEl) && eEl.ValueKind == JsonValueKind.String ? eEl.GetString()
                    : null;
                return (false, !string.IsNullOrWhiteSpace(msg)
                    ? msg
                    : this.T("The server did not complete that action.", "Server chưa thực hiện được thao tác này."));
            }
        }

        return (true, null);
    }

    private async Task RefreshSummaryOnceAsync()
    {
        try
        {
            await this._tray.RefreshSummaryNowAsync().ConfigureAwait(true);
        }
        catch (NullReferenceException)
        {
            // Test forms run with a bare tray context.
        }
    }

    private async Task StartHnmoAsync() => await this.RunActionAsync(
        "start-hnmo",
        this.T("Starting HNMO…", "Đang bật HNMO…"),
        async () =>
        {
            var started = await this._tray.StartHnmoAsync().ConfigureAwait(true);
            return (started, started ? null : this._tray.LastActionError ?? this.T("HNMO could not be started now.", "Chưa bật được HNMO lúc này."));
        },
        this.T("HNMO is starting.", "HNMO đang khởi động.")).ConfigureAwait(true);

    private async Task UndoInterruptedRestoreAsync()
    {
        if (this._interruptedRestoreId is not { Length: > 0 } id)
        {
            return;
        }

        await this.RunActionAsync(
            "restore-undo",
            this.T("Putting your data back… this can take a few minutes. Don't close HNMO.", "Đang đưa dữ liệu cũ về… có thể mất vài phút. Đừng tắt HNMO."),
            async () =>
            {
                var undone = await this.PostAsync("/api/control/restore-snapshots/rollback", new { snapshotId = id }).ConfigureAwait(true);
                return undone.Ok
                    ? await this.PostAndFollowOperationAsync("/api/control/start", "HNMO").ConfigureAwait(true)
                    : undone;
            },
            this.T("Your data from before the restore is back and the seasons are running.", "Đã lấy lại dữ liệu trước khi khôi phục và các season đang chạy.")).ConfigureAwait(true);
        await this.RefreshSummaryOnceAsync().ConfigureAwait(true);
    }

    private async Task DeleteRescueCopyAsync()
    {
        if (this._interruptedRestoreId is not { Length: > 0 } id
            || !this.ConfirmAction(
                this.T(
                    "This deletes the copy of your game data from before the restore for good. HNMO then starts with the half-restored data. Delete it?",
                    "Thao tác này xóa hẳn bản dữ liệu game trước khi khôi phục. HNMO sẽ chạy với dữ liệu mới khôi phục một nửa. Xóa chứ?"),
                "HNMO",
                warning: true))
        {
            return;
        }

        await this.RunActionAsync(
            "restore-discard",
            this.T("Deleting the rescue copy…", "Đang xóa bản cứu…"),
            () => this.PostAsync("/api/control/restore-snapshots/discard", new { snapshotId = id, confirm = true }),
            this.T("The rescue copy is deleted.", "Đã xóa bản cứu.")).ConfigureAwait(true);
        await this.RefreshSummaryOnceAsync().ConfigureAwait(true);
    }

    private async Task RestartHnmoAsync()
    {
        if (!this.ConfirmAction(TrayState.HnmoActionConfirmText("restart", this._totalOnline, this.CurrentLanguage), "HNMO"))
        {
            return;
        }

        await this.RunActionAsync(
            "restart-hnmo",
            this.T("Restarting HNMO… saving players", "Đang khởi động lại HNMO… đang lưu người chơi"),
            async () =>
            {
                var restarted = await this._tray.RestartAsync().ConfigureAwait(true);
                return (restarted, restarted ? null : this._tray.LastActionError ?? TrayState.ShutdownNotStoppedText(this.CurrentLanguage));
            },
            this.T("HNMO restarted and is starting.", "HNMO đã khởi động lại và đang chạy lên.")).ConfigureAwait(true);
    }

    private async Task StopHnmoAsync()
    {
        if (!this.ConfirmAction(TrayState.HnmoActionConfirmText("stop", this._totalOnline, this.CurrentLanguage), "HNMO", warning: true))
        {
            return;
        }

        await this.RunActionAsync(
            "stop-hnmo",
            TrayState.StoppingProgressText(0, this.CurrentLanguage),
            async () =>
            {
                var stopped = await this._tray.StopHnmoAsync(confirm: false, playersOnline: this._totalOnline).ConfigureAwait(true);
                return (stopped, stopped ? null : this._tray.LastActionError);
            },
            this.T("HNMO stopped. Press Start HNMO to start it again.", "HNMO đã tắt. Bấm Bật HNMO để chạy lại.")).ConfigureAwait(true);
    }

    /// <summary>
    /// The update button (owner 22 Dec 2026, i376): asks the Hub for the newest version, asks the host, then lets HNMO
    /// download and install it. HNMO closes itself and this window for the installation and opens both again.
    /// </summary>
    /// <returns>The task.</returns>
    internal async Task CheckAndUpdateHnmoAsync()
    {
        TrayState.TrayUpdateStatus? offer = null;
        await this.RunActionAsync(
            UpdateKey,
            this.T("Checking for a new version…", "Đang kiểm tra bản mới…"),
            async () =>
            {
                offer = TrayState.ParseUpdateStatus(await this._tray.GetJsonAsync("/api/control/update?check=1", TrayTimeouts.Action).ConfigureAwait(true));
                if (offer is null)
                {
                    return (false, this.T("Could not check for updates. Try again in a minute.", "Chưa kiểm tra được bản mới. Hãy thử lại sau một phút."));
                }

                this.ApplyUpdateStatus(offer);
                if (offer.OfferProblem is { Length: > 0 })
                {
                    return (false, this.T(
                        "The offered update was refused: it is not a valid signed HNMO release. HNMO stays on this version.",
                        "Bản cập nhật bị từ chối vì không phải bản HNMO có chữ ký hợp lệ. HNMO giữ phiên bản hiện tại."));
                }

                if (offer.CheckFailed && !offer.Available && !offer.IsRunning)
                {
                    return (false, this.T(
                        "Couldn't check for a newer version. Try again later.",
                        "Chưa kiểm tra được bản mới. Hãy thử lại sau."));
                }

                return (true, offer.IsRunning
                    ? this.T("An update is already running.", "Đang có một bản cập nhật chạy rồi.")
                    : offer.Available
                    ? this.T($"HNMO {offer.Latest} is available.", $"Đã có HNMO {offer.Latest}.")
                    : this.T($"HNMO {offer.Current}: no newer version found.", $"HNMO {offer.Current}: chưa có bản mới hơn."));
            },
            string.Empty).ConfigureAwait(true);

        if (this.IsDisposed || offer is null || offer.OfferProblem is { Length: > 0 } || (!offer.Available && !offer.IsRunning))
        {
            return;
        }

        if (!offer.IsRunning)
        {
            if (!this.TryBeginDialog(UpdateKey))
            {
                return;
            }

            bool yes;
            try
            {
                var question = TrayState.UpdateConfirmText(offer.Latest!, this._totalOnline, this.CurrentLanguage);
                yes = this.ConfirmForTest is { } answer ? answer(question) : this.ConfirmAction(question, "HNMO");
            }
            finally
            {
                this.EndDialog(UpdateKey);
            }

            if (!yes)
            {
                return;
            }
        }

        await this.RunActionAsync(
            UpdateKey,
            this.T("Starting the update…", "Đang bắt đầu cập nhật…"),
            () => this.StartAndFollowUpdateAsync(start: !offer.IsRunning),
            this.T(
                "Installing the update: HNMO and this window close and open again by themselves in a few minutes.",
                "Đang cài bản mới: HNMO và cửa sổ này sẽ tự đóng rồi tự mở lại sau vài phút.")).ConfigureAwait(true);
    }

    /// <summary>Shows a new version on the update button (read about once a minute, without asking the Hub).</summary>
    /// <param name="status">The launcher's update status.</param>
    internal void ApplyUpdateStatus(TrayState.TrayUpdateStatus status)
    {
        if (this.IsDisposed || !this._actionButtons.TryGetValue(UpdateKey, out var buttons))
        {
            return;
        }

        if (status.IsRunning)
        {
            this.SetActionText(UpdateKey, "⇧ Updating…", "⇧ Đang cập nhật…");
        }
        else if (status.Available)
        {
            var trialEn = status.TestVersion ? " (Trial version)" : string.Empty;
            var trialVi = status.TestVersion ? " (Bản thử)" : string.Empty;
            this.SetActionText(UpdateKey, $"⇧ Update to {status.Latest}{trialEn}", $"⇧ Cập nhật lên {status.Latest}{trialVi}");
        }
        else
        {
            this.SetActionText(UpdateKey, "⇧ Check for updates", "⇧ Kiểm tra cập nhật");
        }

        var kind = status.Available || status.IsRunning ? ButtonKind.Primary : ButtonKind.Normal;
        foreach (var button in buttons)
        {
            button.Tag = kind;
            StyleButton(button, kind, this._theme);
        }
    }

    private async Task<(bool Ok, string? Message)> StartAndFollowUpdateAsync(bool start)
    {
        if (start)
        {
            var (ok, message) = await this.PostAsync("/api/control/update", new { }).ConfigureAwait(true);
            if (!ok)
            {
                return (false, message);
            }
        }

        var installing = false;
        var unreadable = 0;
        while (!this.IsDisposed)
        {
            await Task.Delay(OperationPollInterval).ConfigureAwait(true);
            if (this.IsDisposed)
            {
                break;
            }

            var status = TrayState.ParseUpdateStatus(await this._tray.GetJsonAsync("/api/control/update").ConfigureAwait(true));
            if (status is null)
            {
                // HNMO stops for the installation: no answer is expected then.
                if (installing)
                {
                    return (true, null);
                }

                if (++unreadable >= 5)
                {
                    return (false, this.T("The progress of the update could not be read. Check the HNMO version in the admin panel.", "Không đọc được tiến độ cập nhật. Hãy xem phiên bản HNMO trong trang quản trị."));
                }

                continue;
            }

            unreadable = 0;
            this.ApplyUpdateStatus(status);
            if (!status.IsRunning)
            {
                return status.State == "done"
                    ? (true, this.T($"HNMO {status.Current} is installed.", $"Đã cài HNMO {status.Current}."))
                    : (false, this.T("The update did not finish; HNMO stays on this version. ", "Cập nhật chưa xong, HNMO giữ phiên bản hiện tại. ") + TrayState.UpdateStatusMessage(status, this._tray.Settings.Language));
            }

            installing = status.State == "installing";
            this.ShowActionStatus(TrayState.UpdateProgressText(status, this.CurrentLanguage), TextMuted);
        }

        return (true, null);
    }

    private async Task RealmActionAsync(string season, string name, string action)
    {
        var online = this._realms.FirstOrDefault(r => string.Equals(r.Season, season, StringComparison.OrdinalIgnoreCase))?.OnlineCount ?? 0;
        if (action is "restart" or "stop"
            && !this.ConfirmAction(TrayState.RealmActionConfirmText(action, name, online, this.CurrentLanguage), name, warning: true))
        {
            return;
        }

        var (running, ok) = action switch
        {
            "start" => (this.T($"Starting {name}…", $"Đang bật {name}…"), this.T($"{name} started.", $"{name} đã bật.")),
            "restart" => (this.T($"Restarting {name}…", $"Đang khởi động lại {name}…"), this.T($"{name} restarted.", $"{name} đã khởi động lại.")),
            _ => (this.T($"Stopping {name}… saving players", $"Đang dừng {name}… đang lưu người chơi"), this.T($"{name} stopped.", $"{name} đã dừng.")),
        };
        await this.RunActionAsync($"realm-{action}:{season}", running, () => this.PostAndFollowOperationAsync($"/api/control/realms/{Uri.EscapeDataString(season)}/{action}", name), ok).ConfigureAwait(true);
        await this.RefreshSummaryOnceAsync().ConfigureAwait(true);
    }

    private async Task ShowRealmAgainAsync(string season, string name)
    {
        await this.RunActionAsync(
            $"realm-show:{season}",
            this.T($"Showing {name} to players…", $"Đang hiện lại {name} cho người chơi…"),
            async () =>
            {
                var res = await this._tray.PostJsonDetailedAsync($"/api/control/realms/{Uri.EscapeDataString(season)}/visibility", new { visible = true }).ConfigureAwait(true);
                return (res.IsSuccess, res.ErrorMessage);
            },
            this.T($"{name} is visible to players again.", $"{name} đã hiện lại với người chơi.")).ConfigureAwait(true);
        await this.RefreshSummaryOnceAsync().ConfigureAwait(true);
    }

    /// <summary>Gets or sets how often an accepted (HTTP 202) realm action is checked (tests shorten it).</summary>
    internal static TimeSpan OperationPollInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Gets or sets how long an accepted realm action is followed before the window stops waiting.</summary>
    internal static TimeSpan OperationPollLimit { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Posts a realm action; when HNMO answers HTTP 202 (accepted, still running) it follows
    /// <c>/api/control/operations/{id}</c> until the action is done or failed, so success is only reported once it is
    /// true (#753 review).
    /// </summary>
    /// <param name="path">The control path.</param>
    /// <param name="name">Realm display name (messages).</param>
    /// <returns>Whether it worked, and the message to show.</returns>
    internal async Task<(bool Ok, string? Message)> PostAndFollowOperationAsync(string path, string name)
    {
        var res = await this._tray.PostJsonDetailedAsync(path, new { }).ConfigureAwait(true);
        if (!res.IsSuccess)
        {
            return (false, res.ErrorMessage);
        }

        var op = TrayState.ParseControlOperation(res.Body);
        if (res.StatusCode != 202 && op is not { State: "accepted" })
        {
            return op is { State: "failed" }
                ? (false, TrayState.ControlOperationMessage(op, this.CurrentLanguage))
                : (true, null);
        }

        if (op?.OperationId is not { Length: > 0 } id)
        {
            return (true, this.T($"{name}: HNMO accepted the request; watch the season status.", $"{name}: HNMO đã nhận yêu cầu; hãy theo dõi trạng thái season."));
        }

        var deadline = DateTimeOffset.UtcNow + OperationPollLimit;
        var unreadable = 0;
        while (DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(OperationPollInterval).ConfigureAwait(true);
            if (this.IsDisposed)
            {
                return (true, null);
            }

            var polled = TrayState.ParseControlOperation(await this._tray.GetJsonAsync($"/api/control/operations/{Uri.EscapeDataString(id)}").ConfigureAwait(true));
            if (polled is null)
            {
                if (++unreadable >= 5)
                {
                    return (true, this.T($"{name}: HNMO accepted the request but its progress could not be read; watch the season status.", $"{name}: HNMO đã nhận yêu cầu nhưng không đọc được tiến độ; hãy theo dõi trạng thái season."));
                }

                continue;
            }

            unreadable = 0;
            if (polled.IsFinished)
            {
                return polled.Ok && polled.State == "done"
                    ? (true, null)
                    : (false, TrayState.ControlOperationMessage(polled, this.CurrentLanguage) ?? this.T($"{name}: the action failed.", $"{name}: thao tác thất bại."));
            }
        }

        return (true, this.T($"{name}: still working in the background; watch the season status.", $"{name}: vẫn đang xử lý; hãy theo dõi trạng thái season."));
    }

    private async Task ToggleRealmEnabledAsync(HostRealmSwitchRow sw, CheckBox box)
    {
        var wanted = !sw.Enabled;
        box.Checked = sw.Enabled; // the switch only moves once HNMO accepted the change
        if (!sw.CanToggle)
        {
            var reason = this.CurrentLanguage == "vi" ? sw.ReasonVi ?? sw.ReasonEn : sw.ReasonEn ?? sw.ReasonVi;
            this.SurfaceActionError(reason ?? this.T("This change is not allowed.", "Không được phép thay đổi này."));
            return;
        }

        var name = RealmDisplayNameStatic(sw.Season, this.CurrentLanguage);
        if (!this.ConfirmAction(this.RealmSwitchQuestion(sw), name))
        {
            return;
        }

        await this.RunActionAsync(
            $"realm-switch:{sw.Season}",
            wanted ? this.T($"Turning on {name}…", $"Đang bật {name}…") : this.T($"Turning off {name}…", $"Đang tắt {name}…"),
            () => this.PostAsync("/api/control/host-window/realm-enabled", new { season = sw.Season, enabled = wanted }),
            wanted ? this.T($"{name} now starts with HNMO.", $"{name} giờ chạy cùng HNMO.") : this.T($"{name} no longer starts with HNMO.", $"{name} không còn chạy cùng HNMO.")).ConfigureAwait(true);
        await this.RefreshSummaryOnceAsync().ConfigureAwait(true);
    }

    /// <summary>The question before a realm's "Starts with HNMO" switch flips, with the other realms which restart for it.</summary>
    /// <param name="sw">The switch as it is now.</param>
    /// <returns>The question.</returns>
    internal string RealmSwitchQuestion(HostRealmSwitchRow sw)
    {
        HostRealmRow? Row(string season) => this._realms.FirstOrDefault(r => string.Equals(r.Season, season, StringComparison.OrdinalIgnoreCase));
        var name = RealmDisplayNameStatic(sw.Season, this.CurrentLanguage);
        var question = sw.Enabled
            ? TurnOffRealmQuestion(name, Row(sw.Season)?.OnlineCount ?? 0, this.CurrentLanguage)
            : this.T($"Turn on {name}? It will start now and with every HNMO start.", $"Bật {name}? Season sẽ chạy ngay và mỗi lần HNMO khởi động.");
        var restarting = sw.Restarts.Select(Row).ToArray();
        int? players = restarting.All(r => r is { OnlineKnown: true }) ? restarting.Sum(r => r!.OnlineCount) : null;
        return question + TrayState.SwitchRestartsText(sw.Restarts.Select(s => RealmDisplayNameStatic(s, this.CurrentLanguage)).ToArray(), players, this.CurrentLanguage);
    }

    /// <summary>The question before turning a realm's "Starts with HNMO" switch off (reads naturally with 0 players).</summary>
    /// <param name="name">Realm display name.</param>
    /// <param name="online">Players online there.</param>
    /// <param name="language">UI language.</param>
    /// <returns>The question.</returns>
    internal static string TurnOffRealmQuestion(string name, int online, string? language) =>
        TrayState.L($"Turn off {name}? It stops now and no longer starts with HNMO.", $"Tắt {name}? Season dừng ngay và không chạy cùng HNMO nữa.", language)
        + " " + TrayState.RealmPlayersImpactText(online, language);

    private static string RealmDisplayNameStatic(string season, string language) => season.ToLowerInvariant() switch
    {
        "s6" => "Season 6.3",
        "s9" => "Season 9",
        "arena" => TrayState.L("Arena", "Đấu trường (Arena)", language),
        "classic" => TrayState.L("Classic 0.97d", "Classic 0.97d", language),
        _ => season,
    };

    internal int? TotalOnline => this._totalOnline;

    private async Task ScheduleRestartAsync()
    {
        int? chosenMinutes;
        if (this._selectedSection != SectionSeasons)
        {
            chosenMinutes = this.PromptRestartMinutes();
            if (chosenMinutes is null)
            {
                return;
            }
        }
        else
        {
            chosenMinutes = this._restartMinutesCombo.SelectedIndex switch { 1 => 10, 2 => 30, _ => 5 };
        }

        var minutes = chosenMinutes.Value;
        if (!this.ConfirmAction(TrayState.HnmoActionConfirmText("restart", this._totalOnline, this.CurrentLanguage) + Environment.NewLine + this.T($"Players get a {minutes}-minute countdown first.", $"Người chơi được báo đếm ngược {minutes} phút trước."), "HNMO"))
        {
            return;
        }

        await this.RunActionAsync(
            "schedule-restart",
            this.T("Scheduling the restart…", "Đang hẹn khởi động lại…"),
            async () =>
            {
                var res = await this._tray.PostJsonDetailedAsync("/api/control/host-window/restart-countdown", new { minutes }).ConfigureAwait(true);
                if (!res.IsSuccess)
                {
                    return (false, res.ErrorMessage);
                }

                this._countdownActive = true;
                this._countdownTargetUtc = res.Body is { } doc && doc.TryGetProperty("scheduledRestart", out var sr) && sr.TryGetProperty("targetUtc", out var tgt) && DateTimeOffset.TryParse(tgt.GetString(), out var parsed)
                    ? parsed
                    : DateTimeOffset.UtcNow.AddMinutes(minutes);
                this.UpdateHeaderBadgeAndBanners();
                return (true, null);
            },
            this.T($"HNMO restarts in {minutes} minutes; players were warned.", $"HNMO khởi động lại sau {minutes} phút; người chơi đã được báo.")).ConfigureAwait(true);
        await this.RefreshSummaryOnceAsync().ConfigureAwait(true);
    }

    private async Task CancelScheduledRestartAsync()
    {
        await this.RunActionAsync(
            "cancel-restart",
            this.T("Cancelling the scheduled restart…", "Đang hủy lịch khởi động lại…"),
            async () =>
            {
                var result = await this.PostAsync("/api/control/host-window/restart-countdown/cancel", new { }).ConfigureAwait(true);
                if (result.Ok)
                {
                    this._countdownActive = false;
                    this._countdownTargetUtc = null;
                    this.UpdateHeaderBadgeAndBanners();
                }

                return result;
            },
            this.T("Scheduled restart cancelled.", "Đã hủy lịch khởi động lại.")).ConfigureAwait(true);
        await this.RefreshSummaryOnceAsync().ConfigureAwait(true);
    }

    private async Task TriggerBackupNowAsync()
    {
        await this.RunActionAsync(
            "backup-now",
            this.T("Backing up… this can take a few minutes", "Đang sao lưu… có thể mất vài phút"),
            async () =>
            {
                var result = await this._tray.PostJsonDetailedAsync("/api/control/backup", new { manual = true }).ConfigureAwait(true);
                if (!result.IsSuccess)
                {
                    return (false, result.ErrorMessage);
                }

                if (result.Body is { } doc && doc.TryGetProperty("backup", out var bEl) && bEl.TryGetProperty("fileName", out var fn))
                {
                    var hasDb = doc.TryGetProperty("databaseDump", out var dd) && dd.ValueKind == JsonValueKind.True;
                    return TrayState.BackupResult(fn.GetString(), hasDb, this._tray.Settings.Language);
                }

                return (true, null);
            },
            this.T("Backup created.", "Đã tạo bản sao lưu.")).ConfigureAwait(true);
        await this.RefreshSummaryOnceAsync().ConfigureAwait(true);
    }

    /// <summary>Updates a toggle state from an explicit toggle response so transient summary errors do not revert it.</summary>
    /// <param name="key">Toggle key (<c>maintenance</c> or <c>weekend-boost</c>).</param>
    /// <param name="enabled">The confirmed toggle state.</param>
    public void ApplyToggleState(string key, bool enabled)
    {
        if (this.IsDisposed)
        {
            return;
        }

        if (this.InvokeRequired)
        {
            this.BeginInvoke(() => this.ApplyToggleState(key, enabled));
            return;
        }

        if (string.Equals(key, "maintenance", StringComparison.Ordinal))
        {
            this._maintenanceMode = enabled;
        }
        else if (string.Equals(key, "weekend-boost", StringComparison.Ordinal))
        {
            this._weekendBoost = enabled;
        }
        else if (string.Equals(key, "show-tailscale", StringComparison.Ordinal))
        {
            this._phone = this._phone with { ShownToPlayers = enabled };
        }

        this.ApplyStateTexts();
        this.UpdateHeaderBadgeAndBanners();
    }

    private async Task ToggleMaintenanceWithConfirmAsync()
    {
        if (this._maintenanceMode is not { } currentMaint)
        {
            return;
        }

        var next = !currentMaint;
        var msg = next
            ? this.T("Turn on maintenance mode? New player logins are paused; only admins can log in.", "Bật chế độ bảo trì? Tạm đóng đăng nhập mới; chỉ quản trị viên đăng nhập được.")
            : this.T("Turn off maintenance mode and reopen player logins?", "Tắt bảo trì và mở lại đăng nhập cho người chơi?");
        if (!this.ConfirmAction(msg, "HNMO"))
        {
            return;
        }

        await this.RunActionAsync(
            "maintenance",
            next ? this.T("Turning on maintenance mode…", "Đang bật bảo trì…") : this.T("Turning off maintenance mode…", "Đang tắt bảo trì…"),
            async () =>
            {
                var res = await this.PostAsync("/api/control/host-window/maintenance", new { enabled = next }).ConfigureAwait(true);
                if (res.Ok)
                {
                    this.ApplyToggleState("maintenance", next);
                }

                return res;
            },
            next ? this.T("Maintenance mode is on.", "Đã bật bảo trì.") : this.T("Maintenance mode is off.", "Đã tắt bảo trì.")).ConfigureAwait(true);
        await this.RefreshSummaryOnceAsync().ConfigureAwait(true);
    }

    private async Task ToggleWeekendBoostAsync()
    {
        if (this._weekendBoost is not { } currentBoost)
        {
            return;
        }

        var next = !currentBoost;
        var msg = next
            ? this.T("Turn on weekend boost (2x EXP)? Players will earn double experience.", "Bật tăng EXP cuối tuần (x2)? Người chơi sẽ nhận gấp đôi kinh nghiệm.")
            : this.T("Turn off weekend boost and return EXP to normal?", "Tắt tăng EXP cuối tuần và đưa EXP về bình thường?");
        if (!this.ConfirmAction(msg, "HNMO"))
        {
            return;
        }
        await this.RunActionAsync(
            "weekend-boost",
            next ? this.T("Turning on weekend boost…", "Đang bật tăng EXP cuối tuần…") : this.T("Turning off weekend boost…", "Đang tắt tăng EXP cuối tuần…"),
            async () =>
            {
                var res = await this.PostAsync("/api/control/host-window/weekend-boost", new { enabled = next }).ConfigureAwait(true);
                if (res.Ok)
                {
                    this.ApplyToggleState("weekend-boost", next);
                }

                return res;
            },
            next ? this.T("Weekend boost is on (double EXP).", "Đã bật tăng EXP cuối tuần (x2).") : this.T("Weekend boost is off.", "Đã tắt tăng EXP cuối tuần.")).ConfigureAwait(true);
        await this.RefreshSummaryOnceAsync().ConfigureAwait(true);
    }

    private async Task ToggleShowTailscaleAsync()
    {
        if (this._phone.ShownToPlayers is not { } now)
        {
            return;
        }

        await this.RunActionAsync(
            "show-tailscale",
            this.T("Saving…", "Đang lưu…"),
            async () =>
            {
                var res = await this.PostAsync("/api/control/host-window/show-tailscale", new { enabled = !now }).ConfigureAwait(true);
                if (res.Ok)
                {
                    this.ApplyToggleState("show-tailscale", !now);
                }

                return res;
            },
            now ? this.T("Players no longer see the Tailscale address.", "Người chơi không còn thấy địa chỉ Tailscale.") : this.T("Players now see the Tailscale address.", "Người chơi nay thấy địa chỉ Tailscale.")).ConfigureAwait(true);
        await this.RefreshSummaryOnceAsync().ConfigureAwait(true);
    }

    internal async Task SetWindowThemeAsync(string theme)
    {
        var key = HostWindowTheme.NormalizePresetKey(theme);
        var preset = HostWindowTheme.Presets.First(p => string.Equals(p.Key, key, StringComparison.Ordinal));
        var label = this.T(preset.EnglishName, preset.VietnameseName);
        await this.RunActionAsync(
            "settings-theme",
            this.T($"Applying {label}…", $"Đang đổi sang {label}…"),
            async () =>
            {
                var res = await this.PostAsync("/api/control/host-window/theme", new { theme = key }).ConfigureAwait(true);
                if (res.Ok)
                {
                    this._windowTheme = key;
                    if (!this._hasCustomBrand)
                    {
                        this._themeKey = $"{preset.AccentHex}|{preset.BackgroundHex}|{preset.PanelHex}|{preset.TextHex}";
                        this.ApplyTheme(HostWindowTheme.ForPreset(key));
                    }
                    else
                    {
                        this.ApplyThemeButtons();
                    }
                }

                return res;
            },
            this.T($"Window colour: {label}.", $"Màu cửa sổ: {label}.")).ConfigureAwait(true);
        await this.RefreshSummaryOnceAsync().ConfigureAwait(true);
    }

    private async Task MessageAllAsync()
    {
        var text = this.PromptText(this.T("Message all online players", "Nhắn cho tất cả người chơi"));
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        await this.RunActionAsync(
            "message-all",
            this.T("Sending the message…", "Đang gửi tin nhắn…"),
            () => this.PostAsync("/api/control/host-window/message", new { message = TrayState.TruncateNotice(text) }),
            this.T("Message sent to everyone online.", "Đã nhắn cho mọi người đang online.")).ConfigureAwait(true);
    }

    private async Task MessagePlayerAsync(string season, string name)
    {
        var text = this.PromptText(this.T($"Message {name}", $"Nhắn cho {name}"));
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        await this.RunActionAsync(
            $"player-message:{season}:{name}",
            this.T($"Sending to {name}…", $"Đang gửi cho {name}…"),
            () => this.PostAsync("/api/control/host-window/message", new { season, playerName = name, message = TrayState.TruncateNotice(text) }),
            this.T($"Message sent to {name}.", $"Đã nhắn cho {name}.")).ConfigureAwait(true);
    }

    private async Task KickPlayerAsync(string season, string name)
    {
        if (!this.ConfirmAction(this.T($"Kick {name} from the game?", $"Đá {name} khỏi game?"), "HNMO", warning: true))
        {
            return;
        }

        await this.RunActionAsync(
            $"player-kick:{season}:{name}",
            this.T($"Kicking {name}…", $"Đang đá {name}…"),
            () => this.PostAsync("/api/control/host-window/kick", new { season, playerName = name }),
            this.T($"{name} was kicked.", $"Đã đá {name} khỏi game.")).ConfigureAwait(true);
        await this.RefreshSummaryOnceAsync().ConfigureAwait(true);
    }

    private async Task TestFromOutsideAsync()
    {
        await this.RunActionAsync(
            "test-outside",
            this.T("Checking connection…", "Đang kiểm tra kết nối…"),
            async () =>
            {
                var res = await this._tray.PostJsonDetailedAsync("/api/control/host-window/test-outside", new { }).ConfigureAwait(true);
                if (!res.IsSuccess)
                {
                    this._testOutsideResultLabel.Text = res.ErrorMessage ?? string.Empty;
                    return (false, res.ErrorMessage);
                }

                var key = this.CurrentLanguage == "vi" ? "vi" : "en";
                var text = res.Body is { } doc && doc.TryGetProperty(key, out var m) ? m.GetString() ?? "—" : "—";
                this._testOutsideResultLabel.Text = text;
                return (true, text);
            },
            this.T("Test finished.", "Đã kiểm tra xong.")).ConfigureAwait(true);
    }

    private async Task DiagnosePortsAsync()
    {
        await this.RunActionAsync(
            "diagnose-ports",
            this.T("Checking ports…", "Đang kiểm tra cổng…"),
            async () =>
            {
                var res = await this._tray.GetJsonAsync("/api/control/ports").ConfigureAwait(true);
                if (res is not { ValueKind: JsonValueKind.Array } arr)
                {
                    return (false, this.T("Could not read the ports from HNMO.", "Không đọc được danh sách cổng từ HNMO."));
                }

                var lines = new List<string>();
                foreach (var p in arr.EnumerateArray())
                {
                    var svc = p.TryGetProperty("service", out var sv) ? sv.GetString() : "?";
                    var port = p.TryGetProperty("port", out var pt) && pt.ValueKind == JsonValueKind.Number ? pt.GetInt32() : 0;
                    var listening = p.TryGetProperty("listening", out var ls) && ls.ValueKind == JsonValueKind.True;
                    lines.Add($"{svc} ({port}): {(listening ? this.T("open", "đang mở") : this.T("closed", "đóng"))}");
                }

                this._portsOutputLabel.Text = string.Join(Environment.NewLine, lines);
                return (true, null);
            },
            this.T("Ports checked.", "Đã kiểm tra cổng.")).ConfigureAwait(true);
    }

    private void CopyAddress(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || url == "—")
        {
            this.ShowActionStatus(this.T("Nothing to copy yet.", "Chưa có địa chỉ để sao chép."), AmberAccent);
            return;
        }

        try
        {
            Clipboard.SetText(url);
            var text = this.T($"Copied {url}", $"Đã sao chép {url}");
            this.ShowActionStatus(text, GreenAccent);
            this.PushRecent(text);
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            this.SurfaceActionError(this.T("Could not copy: ", "Không sao chép được: ") + ex.Message);
        }
    }

    private async Task UnlinkHubAsync()
    {
        await this.RunActionAsync(
            "hub-unlink",
            this.T("Unlinking HNMO Hub…", "Đang hủy liên kết HNMO Hub…"),
            async () =>
            {
                var result = await this.PostAsync("/api/control/hub-link/unlink", new { }).ConfigureAwait(true);
                if (result.Ok)
                {
                    this.ApplyHubLinkStatus(false, null);
                }

                return result;
            },
            this.T("HNMO Hub unlinked.", "Đã hủy liên kết HNMO Hub.")).ConfigureAwait(true);
    }

    private void OpenSaveFolder()
    {
        var saveDir = Path.Combine(this._tray.RootDir, "save");
        this.RunLocal("open-save-folder", this.T("Opened the save folder.", "Đã mở thư mục lưu."), () =>
        {
            Directory.CreateDirectory(saveDir);
            Process.Start(new ProcessStartInfo("explorer.exe", saveDir) { UseShellExecute = true });
        });
    }

    private void ShowActionStatus(string text, Color color)
    {
        this._actionStatusLabel.Text = TrayState.TruncateNotice(text, 160);
        this._actionStatusLabel.ForeColor = color;
    }

    // ------------------------------------------------------------------ button state

    private void RegisterAction(string key, Button button)
    {
        if (!this._actionButtons.TryGetValue(key, out var list))
        {
            list = [];
            this._actionButtons[key] = list;
        }

        list.RemoveAll(b => b.IsDisposed);
        list.Add(button);
    }

    private void ClearDynamicActions(string prefix)
    {
        foreach (var key in this._actionButtons.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList())
        {
            foreach (var b in this._actionButtons[key])
            {
                this._localized.Remove(b);
            }

            this._actionButtons.Remove(key);
        }
    }

    private void SetActionText(string key, string en, string vi)
    {
        if (this._actionButtons.TryGetValue(key, out var list))
        {
            foreach (var b in list)
            {
                this.Loc(b, en, vi);
            }
        }
    }

    private void SetActionEnabledRule(string key, bool enabled)
    {
        this._enabledRules[key] = enabled;
        this.UpdateButtonStates();
    }

    private bool IsActionAllowed(string key)
    {
        if (this._enabledRules.TryGetValue(key, out var rule) && !rule)
        {
            return false;
        }

        if (this.NoHostAccount && !AllowedWithoutHostAccount.Contains(key))
        {
            return false;
        }

        var stoppedByHost = this._tray.IsStoppedByHost;
        switch (key)
        {
            case "start-hnmo":
                return this._currentStatus is not TrayStatus.Stopping
                    && (stoppedByHost || this._currentStatus is TrayStatus.Stopped or TrayStatus.Error || this.StartupFailed);
            case "restart-hnmo":
                return this.HnmoUp;
            case "stop-hnmo":
                return !stoppedByHost && this._currentStatus is not (TrayStatus.Stopping or TrayStatus.Stopped);
            case "cancel-restart":
                return this.HnmoUp && this._countdownActive;
            case "restore-undo":
            case "restore-discard":
                return this.HostAnswers && this.HasInterruptedRestore && !this._busyActions.Any(k => k.StartsWith("restore", StringComparison.Ordinal));
            case "create-account":
            case "create-account-offline":
                return this.HnmoUp && this.NoHostAccount;
            case "admin-panel":
            case "web-game":
            case "event-timetable":
            case "hub-link":
                return this.HnmoUp;
            case "view-logs":
            case "quick-guide":
            case "open-save-folder":
            case "settings-language":
            case "online-players":
            case "copy-lan":
            case "copy-internet":
            case "copy-tailscale":
                return true;
        }

        var colon = key.IndexOf(':', StringComparison.Ordinal);
        if (colon > 0 && key.StartsWith("realm-", StringComparison.Ordinal))
        {
            if (this.NoHostAccount)
            {
                return false;
            }

            var verb = key[..colon];
            var season = key[(colon + 1)..];
            var realm = this._realms.FirstOrDefault(r => string.Equals(r.Season, season, StringComparison.OrdinalIgnoreCase));
            var up = realm is not null && IsRealmUp(realm.State);
            return this.HnmoUp && verb switch
            {
                "realm-start" => realm is not null && !up,
                "realm-restart" or "realm-stop" => up,
                _ => true,
            };
        }

        // Everything else needs HNMO running (backups, toggles, messages, tests, restores).
        return this.HnmoUp;
    }

    private void UpdateButtonStates()
    {
        // Only the texts: the setup pane must not start before the host has answered.
        this.ApplyReadyTexts(this.NoHostAccount);
        foreach (var (key, list) in this._actionButtons)
        {
            var enabled = !this._busyActions.Contains(key) && this.IsActionAllowed(key);
            foreach (var b in list)
            {
                if (!b.IsDisposed)
                {
                    b.Enabled = enabled;
                }
            }
        }

        foreach (var (season, box) in this._realmSwitchBoxes)
        {
            var sw = this._switches.FirstOrDefault(s => string.Equals(s.Season, season, StringComparison.OrdinalIgnoreCase));
            box.Enabled = this.HnmoUp && !this.NoHostAccount && sw is { CanToggle: true } && !this._busyActions.Contains($"realm-switch:{season}");
        }

        this._restartMinutesCombo.Enabled = !this.NoHostAccount;
    }

    // ------------------------------------------------------------------ dialogs kept as dialogs (need a list or a choice)

    /// <summary>
    /// Marks a dialog as open (#753 review): its button is disabled and a second click does nothing until it closes.
    /// </summary>
    /// <param name="key">The busy key (the button's action key, or a dialog-only key).</param>
    /// <returns><c>false</c> when the window is closed or the dialog is already open.</returns>
    private bool TryBeginDialog(string key)
    {
        if (this.IsDisposed || !this._busyActions.Add(key))
        {
            return false;
        }

        this.UpdateButtonStates();
        return true;
    }

    private void EndDialog(string key)
    {
        this._busyActions.Remove(key);
        if (!this.IsDisposed)
        {
            this.UpdateButtonStates();
        }
    }

    private async Task ShowBackupHistoryDialogAsync()
    {
        if (!this.TryBeginDialog("backup-history"))
        {
            return;
        }

        try
        {
            await this.ShowBackupHistoryDialogCoreAsync().ConfigureAwait(true);
        }
        finally
        {
            this.EndDialog("backup-history");
        }
    }

    private async Task ShowBackupHistoryDialogCoreAsync()
    {
        var fresh = await this._tray.GetJsonAsync("/api/control/backups").ConfigureAwait(true);
        if (this.IsDisposed)
        {
            return;
        }

        if (fresh is { } doc && doc.TryGetProperty("backups", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            this.ReadBackups(arr);
            this.RenderBackupRows();
        }

        using var dlg = CreateModalDialog(this.T("Backup history & restore", "Lịch sử sao lưu & khôi phục"), 680, 470);
        var layout = DialogLayout(dlg);
        var list = new VStack();
        var scroller = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = BgCard };
        scroller.Controls.Add(list);
        void FitList()
        {
            var w = Math.Max(200, scroller.ClientSize.Width - SystemInformation.VerticalScrollBarWidth);
            list.SetBounds(scroller.AutoScrollPosition.X, scroller.AutoScrollPosition.Y, w, list.GetPreferredSize(new Size(w, 0)).Height);
            list.PerformLayout();
        }

        scroller.Resize += (_, _) => FitList();
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        layout.Controls.Add(scroller, 0, layout.RowCount++);

        void PopulateList()
        {
            list.SuspendLayout();
            list.ClearRows();
            if (this._backups.Count == 0)
            {
                AddRow(list, NewText(this.T("No backups found in save/backups.", "Chưa có bản sao lưu nào trong save/backups."), 9f, TextMuted));
            }

            foreach (var item in this._backups)
            {
                AddRow(list, this.BuildBackupRowControl(item), bottomGap: 6);
            }

            list.ResumeLayout(true);
            FitList();
            this.UpdateButtonStates();
        }

        PopulateList();

        var buttons = NewFlow();
        var backupBtn = CreateButton(this.T("↓ Back up now", "↓ Sao lưu ngay"), GreenAccent, PrimaryBtnFore, GreenAccent);
        backupBtn.Click += async (_, _) =>
        {
            backupBtn.Enabled = false;
            await this.TriggerBackupNowAsync().ConfigureAwait(true);
            if (backupBtn.IsDisposed || dlg.IsDisposed || this.IsDisposed)
            {
                return;
            }

            backupBtn.Enabled = true;
            PopulateList();
        };
        var folderBtn = CreateButton(this.T("Open backups folder", "Mở thư mục sao lưu"), BgButton, TextLight, ButtonBorder);
        folderBtn.Click += (_, _) =>
        {
            var dir = Path.Combine(this._tray.RootDir, "save", "backups");
            this.RunLocal("open-backups-folder", this.T("Opened the backups folder.", "Đã mở thư mục sao lưu."), () =>
            {
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
            });
        };
        var closeBtn = CreateButton(this.T("Close", "Đóng"), BgButton, TextLight, ButtonBorder);
        closeBtn.DialogResult = DialogResult.Cancel;
        buttons.Controls.AddRange([backupBtn, folderBtn, closeBtn]);
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(buttons, 0, layout.RowCount++);
        dlg.CancelButton = closeBtn;
        dlg.ShowDialog(this);
        if (!this.IsDisposed)
        {
            this.RenderBackupRows();
        }
    }

    private async Task ConfirmAndRestoreBackupAsync(HostBackupEntry backup)
    {
        // One restore question at a time, and none while a restore runs.
        if (this._busyActions.Any(k => k.StartsWith("restore:", StringComparison.Ordinal)) || !this.TryBeginDialog("restore-confirm"))
        {
            return;
        }

        string? selectedChoice;
        try
        {
            var origin = await this._tray.GetJsonAsync($"/api/control/backup-origin?file={Uri.EscapeDataString(backup.FileName)}").ConfigureAwait(true);
            if (this.IsDisposed)
            {
                return;
            }

            var fromOtherFolder = origin is { } origDoc && origDoc.TryGetProperty("fromOtherFolder", out var fo) && fo.ValueKind == JsonValueKind.True;
            selectedChoice = this.ShowRestoreTargetConfirmationDialog(backup, fromOtherFolder);
        }
        finally
        {
            this.EndDialog("restore-confirm");
        }

        if (selectedChoice is null || this.IsDisposed)
        {
            return;
        }

        await this.RunActionAsync(
            $"restore:{backup.FileName}",
            this.T($"Restoring {backup.FileName}… this can take a few minutes", $"Đang khôi phục {backup.FileName}… có thể mất vài phút"),
            async () =>
            {
                var res = await TrayState.PostRestoreWithConfirmationsAsync(
                    backup.FileName,
                    selectedChoice,
                    async body =>
                    {
                        var r = await this._tray.PostJsonDetailedAsync("/api/control/restore", body).ConfigureAwait(true);
                        return new TrayState.TrayRestoreResponse(r.IsSuccess, r.StatusCode, r.Body, r.ErrorMessage);
                    },
                    serverMsg => MessageBox.Show(
                        this,
                        TrayState.BuildLegacyUnverifiedRestorePrompt(backup.FileName, null, this.CurrentLanguage),
                        this.T("Older unverified backup", "Bản sao lưu cũ chưa xác minh"),
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2) == DialogResult.Yes,
                    serverMsg => MessageBox.Show(
                        this,
                        TrayState.BuildMissingRealmsRestorePrompt(backup.FileName, null, this.CurrentLanguage),
                        this.T("Missing season database", "Thiếu cơ sở dữ liệu season"),
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2) == DialogResult.Yes,
                    this.CurrentLanguage).ConfigureAwait(true);
                if (res.Cancelled)
                {
                    return (true, this.T("Restore cancelled.", "Đã hủy khôi phục."));
                }

                if (!res.IsSuccess)
                {
                    return (false, res.ErrorMessage);
                }

                return (true, res.Body is { } doc && doc.TryGetProperty("message", out var msg) ? msg.GetString() : null);
            },
            this.T("Restore finished.", "Đã khôi phục xong.")).ConfigureAwait(true);
        await this.RefreshSummaryOnceAsync().ConfigureAwait(true);
    }

    private string? ShowRestoreTargetConfirmationDialog(HostBackupEntry backup, bool fromOtherFolder)
    {
        using var dlg = CreateModalDialog(this.T("Confirm restore target", "Xác nhận mục tiêu khôi phục"), 540, fromOtherFolder ? 380 : 290);
        var layout = DialogLayout(dlg);
        var dumpPill = CreatePillLabel(backup.HasDatabaseDump ? GreenBadgeBg : AmberBadgeBg, backup.HasDatabaseDump ? GreenAccent : AmberAccent);
        dumpPill.Text = "●  " + TrayState.FormatBackupDumpBadge(backup.HasDatabaseDump, this.CurrentLanguage);
        SizePill(dumpPill);
        AddRow(layout, dumpPill);
        AddRow(layout, NewText(TrayState.BuildRestoreConfirmationMessage(backup.FileName, backup.CreatedSydney, backup.SizeBytes, backup.HasDatabaseDump, this.CurrentLanguage), 9f, TextLight));

        RadioButton? takeRadio = null;
        if (fromOtherFolder)
        {
            AddRow(layout, NewText(this.T("This backup comes from another HNMO folder:", "Bản sao lưu này đến từ một thư mục HNMO khác:"), 9f, AmberAccent, bold: true));
            var keepRadio = new RadioButton { AutoSize = true, MinimumSize = new Size(0, this.TouchMinHeight()), ForeColor = TextLight, Checked = true, Text = this.T("Keep this folder's server identity (data only)", "Giữ danh tính server hiện tại (chỉ chép dữ liệu)") };
            takeRadio = new RadioButton { AutoSize = true, MinimumSize = new Size(0, this.TouchMinHeight()), ForeColor = TextLight, Text = this.T("Take the backup's server identity (server moved here)", "Lấy danh tính từ bản sao lưu (chuyển server sang đây)") };
            AddRow(layout, keepRadio);
            AddRow(layout, takeRadio);
        }

        var buttons = NewFlow();
        var confirmBtn = CreateButton(this.T("Restore backup", "Khôi phục ngay"), RedBadgeBg, RedAccent, DangerBorder);
        confirmBtn.Font = UiFont(9.5f, FontStyle.Bold);
        confirmBtn.DialogResult = DialogResult.OK;
        var cancelBtn = CreateButton(this.T("Cancel", "Hủy"), BgButton, TextLight, ButtonBorder);
        cancelBtn.DialogResult = DialogResult.Cancel;
        buttons.Controls.AddRange([confirmBtn, cancelBtn]);
        AddRow(layout, buttons);
        dlg.CancelButton = cancelBtn;
        if (dlg.ShowDialog(this) != DialogResult.OK)
        {
            return null;
        }

        if (!fromOtherFolder)
        {
            return string.Empty;
        }

        return takeRadio is { Checked: true } ? "takeBackup" : "keepThisFolder";
    }

    private async Task ShowLogsDialogAsync()
    {
        if (!this.TryBeginDialog("view-logs"))
        {
            return;
        }

        try
        {
            await this.ShowLogsDialogCoreAsync().ConfigureAwait(true);
        }
        finally
        {
            this.EndDialog("view-logs");
        }
    }

    /// <summary>
    /// Reads the last lines of a log file for the logs dialog (#753 review: called off the UI thread). The file may be
    /// open for writing by HNMO, so it is shared for read/write; I/O errors come back as a readable line, never thrown.
    /// </summary>
    /// <param name="path">The log file.</param>
    /// <param name="lines">How many lines from the end.</param>
    /// <param name="language">UI language for the messages.</param>
    /// <returns>The text to show.</returns>
    internal static string ReadLogTail(string path, int lines, string? language, string? filter = null)
    {
        try
        {
            if (!File.Exists(path))
            {
                return TrayState.L("No logs available yet.", "Chưa có nhật ký.", language);
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var tail = new Queue<string>(lines);
            var query = string.IsNullOrWhiteSpace(filter) ? null : filter.Trim();
            while (reader.ReadLine() is { } line)
            {
                if (query is not null && !line.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (tail.Count == lines)
                {
                    tail.Dequeue();
                }

                tail.Enqueue(line);
            }

            return string.Join(Environment.NewLine, tail);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return TrayState.L("Could not read the log: ", "Không đọc được nhật ký: ", language) + ex.Message;
        }
    }

    private async Task ShowLogsDialogCoreAsync()
    {
        using var dlg = CreateModalDialog(this.T("Server logs", "Nhật ký server"), 720, 500);
        var layout = DialogLayout(dlg);
        var tools = NewFlow();
        (var fileSelectHost, var fileSelect) = this.CreateTouchComboBox(200, new Padding(0, 4, 8, 4));
        fileSelect.Items.AddRange(["all", "launcher.log", "server.log", "database.log", "tray.log"]);
        fileSelect.SelectedIndex = 0;
        var searchBox = new TextBox
        {
            Width = 200,
            Multiline = true,
            AcceptsReturn = false,
            Height = this.TouchMinHeight(),
            MinimumSize = new Size(200, this.TouchMinHeight()),
            Font = UiFont(11f),
            BackColor = BgCardInner,
            ForeColor = TextLight,
            PlaceholderText = this.T("Filter lines…", "Lọc dòng nhật ký…"),
            Margin = new Padding(0, 4, 8, 4),
        };
        var refreshBtn = CreateButton(this.T("Refresh", "Làm mới"), BgButton, TextLight, ButtonBorder);
        tools.Controls.AddRange([fileSelectHost, searchBox, refreshBtn]);
        AddRow(layout, tools);

        var logBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Font = UiFont(9f, FontStyle.Regular, "Consolas"),
            BackColor = BgCardInner,
            ForeColor = TextLight,
            BorderStyle = BorderStyle.FixedSingle,
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        layout.Controls.Add(logBox, 0, layout.RowCount++);

        async Task LoadAsync()
        {
            var file = fileSelect.SelectedItem?.ToString() ?? "all";
            var q = searchBox.Text.Trim();
            var language = this.CurrentLanguage;
            string text;
            if (file == "tray.log")
            {
                var trayLog = TrayLog.PathFor(this._tray.RootDir);
                text = await Task.Run(() => ReadLogTail(trayLog, 200, language, q)).ConfigureAwait(true);
            }
            else
            {
                var res = await this._tray.GetJsonAsync($"/api/control/logs?file={Uri.EscapeDataString(file)}&q={Uri.EscapeDataString(q)}&lines=200").ConfigureAwait(true);
                if (res is { } doc && doc.TryGetProperty("lines", out var linesEl) && linesEl.ValueKind == JsonValueKind.Array)
                {
                    text = string.Join(Environment.NewLine, linesEl.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() ?? string.Empty : string.Empty));
                }
                else
                {
                    var fallback = Path.Combine(this._tray.RootDir, "save", "logs", "launcher.log");
                    text = await Task.Run(() => ReadLogTail(fallback, 120, language, q)).ConfigureAwait(true);
                }
            }

            if (!logBox.IsDisposed && !dlg.IsDisposed)
            {
                logBox.Text = text;
            }
        }

        searchBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await LoadAsync().ConfigureAwait(true);
            }
        };
        refreshBtn.Click += async (_, _) => await LoadAsync().ConfigureAwait(true);

        var buttons = NewFlow();
        var downloadBtn = CreateButton(this.T("Download log", "Tải log"), GreenAccent, PrimaryBtnFore, GreenAccent);
        downloadBtn.Click += async (_, _) =>
        {
            var selected = fileSelect.SelectedItem?.ToString();
            var targetFile = string.IsNullOrWhiteSpace(selected) || selected is "all" or "tray.log" ? "launcher.log" : selected;
            using var sfd = new SaveFileDialog { FileName = targetFile, Filter = "Log files (*.log;*.gz)|*.log;*.gz|All files (*.*)|*.*" };
            if (sfd.ShowDialog(dlg) == DialogResult.OK)
            {
                var ok = await this._tray.DownloadFileAsync($"/api/control/logs/download?file={Uri.EscapeDataString(targetFile)}", sfd.FileName).ConfigureAwait(true);
                if (dlg.IsDisposed)
                {
                    return;
                }

                this.ShowNotice(dlg, ok ? this.T("Log downloaded.", "Đã tải file nhật ký.") : this.T("Could not download log.", "Không thể tải file nhật ký."), "HNMO");
            }
        };
        var copyBtn = CreateButton(this.T("Copy", "Sao chép"), BgButton, TextLight, ButtonBorder);
        copyBtn.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(logBox.Text))
            {
                this.ShowActionStatus(this.T("No logs to copy yet.", "Chưa có nhật ký để sao chép."), AmberAccent);
                return;
            }

            try
            {
                Clipboard.SetText(logBox.Text);
                var text = this.T("Copied logs.", "Đã sao chép nhật ký.");
                this.ShowActionStatus(text, GreenAccent);
                copyBtn.Text = text;
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException)
            {
                this.SurfaceActionError(this.T("Could not copy: ", "Không sao chép được: ") + ex.Message);
            }
        };
        var openLogsFolderBtn = CreateButton(this.T("Open logs folder", "Mở thư mục nhật ký"), BgButton, TextLight, ButtonBorder);
        openLogsFolderBtn.Click += (_, _) =>
        {
            var logsDir = Path.Combine(this._tray.RootDir, "save", "logs");
            this.RunLocal("open-logs-folder", this.T("Opened the logs folder.", "Đã mở thư mục nhật ký."), () =>
            {
                Directory.CreateDirectory(logsDir);
                Process.Start(new ProcessStartInfo("explorer.exe", logsDir) { UseShellExecute = true });
            });
        };
        var closeBtn = CreateButton(this.T("Close", "Đóng"), BgButton, TextLight, ButtonBorder);
        closeBtn.DialogResult = DialogResult.Cancel;
        buttons.Controls.AddRange([downloadBtn, copyBtn, openLogsFolderBtn, closeBtn]);
        AddRow(layout, buttons);
        dlg.CancelButton = closeBtn;

        this.PushRecent(this.T("Opened the server logs.", "Đã mở nhật ký server."));
        await LoadAsync().ConfigureAwait(true);
        if (this.IsDisposed)
        {
            return;
        }

        dlg.ShowDialog(this);
    }

    private bool ConfirmAction(string message, string title, bool warning = false)
    {
        using var dlg = CreateModalDialog(title, 460, 175);
        var layout = DialogLayout(dlg);
        AddRow(layout, NewText(message, 9.5f, TextLight));
        var buttons = NewFlow();
        var yes = CreateButton(
            this.T("Yes", "Có"),
            warning ? RedAccent : GreenAccent,
            PrimaryBtnFore,
            warning ? RedAccent : GreenAccent);
        yes.DialogResult = DialogResult.Yes;
        var no = CreateButton(this.T("No", "Không"), BgButton, TextLight, ButtonBorder);
        no.DialogResult = DialogResult.No;
        buttons.Controls.AddRange([yes, no]);
        AddRow(layout, buttons);
        dlg.AcceptButton = yes;
        dlg.CancelButton = no;
        return dlg.ShowDialog(this) == DialogResult.Yes;
    }

    private void ShowNotice(IWin32Window owner, string message, string title)
    {
        using var dlg = CreateModalDialog(title, 420, 155);
        var layout = DialogLayout(dlg);
        AddRow(layout, NewText(message, 9.5f, TextLight));
        var buttons = NewFlow();
        var ok = CreateButton(this.T("OK", "Đóng"), GreenAccent, PrimaryBtnFore, GreenAccent);
        ok.DialogResult = DialogResult.OK;
        buttons.Controls.Add(ok);
        AddRow(layout, buttons);
        dlg.AcceptButton = ok;
        dlg.CancelButton = ok;
        dlg.ShowDialog(owner);
    }

    private int? PromptRestartMinutes()
    {
        using var dlg = CreateModalDialog(this.T("Schedule restart", "Hẹn khởi động lại"), 420, 175);
        var layout = DialogLayout(dlg);
        AddRow(layout, NewText(this.T("Choose how long players have to finish up before HNMO restarts:", "Chọn thời gian đếm ngược trước khi HNMO khởi động lại:"), 9.5f, TextLight));
        (var comboHost, var combo) = this.CreateTouchComboBox(180, new Padding(0, 4, 0, 8));
        combo.Items.AddRange([
            this.T("5 minutes", "5 phút"),
            this.T("10 minutes", "10 phút"),
            this.T("30 minutes", "30 phút"),
        ]);
        combo.SelectedIndex = this._restartMinutesCombo.SelectedIndex is >= 0 and <= 2 ? this._restartMinutesCombo.SelectedIndex : 0;
        AddRow(layout, comboHost);
        var buttons = NewFlow();
        var ok = CreateButton(this.T("Continue", "Tiếp tục"), GreenAccent, PrimaryBtnFore, GreenAccent);
        ok.DialogResult = DialogResult.OK;
        var cancel = CreateButton(this.T("Cancel", "Hủy"), BgButton, TextLight, ButtonBorder);
        cancel.DialogResult = DialogResult.Cancel;
        buttons.Controls.AddRange([ok, cancel]);
        AddRow(layout, buttons);
        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;
        if (dlg.ShowDialog(this) != DialogResult.OK)
        {
            return null;
        }

        this._restartMinutesCombo.SelectedIndex = combo.SelectedIndex;
        return combo.SelectedIndex switch { 1 => 10, 2 => 30, _ => 5 };
    }

    private string? PromptText(string title)
    {
        using var dlg = CreateModalDialog(title, 460, 210);
        var layout = DialogLayout(dlg);
        var tb = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            AcceptsReturn = false,
            Height = this.TouchMinHeight(),
            MinimumSize = new Size(0, this.TouchMinHeight()),
            Font = UiFont(11f),
            BackColor = BgCardInner,
            ForeColor = TextLight,
            MaxLength = 160,
        };
        AddRow(layout, tb);
        var buttons = NewFlow();
        var ok = CreateButton(this.T("Send", "Gửi"), GreenAccent, PrimaryBtnFore, GreenAccent);
        ok.DialogResult = DialogResult.OK;
        var cancel = CreateButton(this.T("Cancel", "Hủy"), BgButton, TextLight, ButtonBorder);
        cancel.DialogResult = DialogResult.Cancel;
        buttons.Controls.AddRange([ok, cancel]);
        AddRow(layout, buttons);
        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;
        return dlg.ShowDialog(this) == DialogResult.OK ? tb.Text : null;
    }

    // ------------------------------------------------------------------ builders

    private Button ActionButton(string key, string en, string vi, ButtonKind kind, bool localize = true)
    {
        var btn = CreateButton(this.T(en, vi), BgButton, TextLight, ButtonBorder);
        btn.Tag = kind;
        StyleButton(btn, kind, this._theme);
        if (localize)
        {
            this._localized[btn] = (en, vi);
        }

        this.RegisterAction(key, btn);
        return btn;
    }

    private void Loc(Control control, string en, string vi)
    {
        this._localized[control] = (en, vi);
        control.Text = this.T(en, vi);
    }

    private Label CardTitle(string en, string vi)
    {
        var lbl = NewText(this.T(en, vi), 12f, TextLight, bold: true);
        this._localized[lbl] = (en, vi);
        return lbl;
    }

    private Label Hint(string en, string vi)
    {
        var lbl = NewText(this.T(en, vi), 8.75f, TextMuted);
        this._localized[lbl] = (en, vi);
        return lbl;
    }

    private Label NewInlineText(string en, string vi)
    {
        var lbl = new Label
        {
            AutoSize = true,
            ForeColor = TextLight,
            BackColor = Color.Transparent,
            UseMnemonic = false,
            Text = this.T(en, vi),
            Margin = new Padding(0, 7, 0, 0),
        };
        return lbl;
    }

    private (Label Address, Button Copy) AddressRow(CardPanel card, string key)
    {
        var flow = NewFlow();
        var lbl = new Label
        {
            AutoSize = true,
            ForeColor = TextLight,
            BackColor = Color.Transparent,
            UseMnemonic = false,
            Margin = new Padding(0, 7, 10, 0),
        };
        var copy = this.ActionButton(key, "Copy", "Sao chép", ButtonKind.Normal);
        flow.SizeChanged += (_, _) => lbl.MaximumSize = new Size(Math.Max(160, flow.ClientSize.Width - copy.Width - 28), 0);
        flow.Controls.AddRange([lbl, copy]);
        card.AddRow(flow);
        return (lbl, copy);
    }

    private CheckBox SettingCheck(CardPanel card, string en, string vi, bool value, Action<bool> apply)
    {
        var box = new CheckBox
        {
            AutoSize = true,
            MinimumSize = new Size(0, this.TouchMinHeight()),
            ForeColor = TextLight,
            BackColor = Color.Transparent,
            Checked = value,
            UseMnemonic = false,
            Margin = new Padding(0, 3, 0, 3),
        };
        this.Loc(box, en, vi);
        box.Paint += PaintDisabledCheckText;
        AttachDarkFocusRing(box);
        box.CheckedChanged += (_, _) =>
        {
            apply(box.Checked);
            try
            {
                this._tray.SaveSettings();
                var text = this.T($"Saved: {en} = {(box.Checked ? "on" : "off")}", $"Đã lưu: {vi} = {(box.Checked ? "bật" : "tắt")}");
                this.ShowActionStatus(text, GreenAccent);
                this.PushRecent(text);
                TrayLog.Write(this._tray.RootDir, $"[settings] {en} = {box.Checked}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                this.SurfaceActionError(this.T("Could not save settings: ", "Không lưu được cài đặt: ") + ex.Message);
            }
        };
        card.AddRow(box);
        return box;
    }

    private (Panel Banner, Label Text, Button Action) CreateBanner(Color back, Color fore, string btnEn, string btnVi)
    {
        var banner = new CardPanel(back, BgDark) { Margin = new Padding(0, 0, 0, 8), Padding = new Padding(14, 6, 10, 6), Visible = false };
        var lbl = new Label
        {
            AutoSize = true,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = fore,
            BackColor = Color.Transparent,
            Font = UiFont(9.5f, FontStyle.Bold),
            UseMnemonic = false,
            Margin = new Padding(0, 2, 0, 4),
        };
        var btn = CreateButton(this.T(btnEn, btnVi), BgButton, TextLight, ButtonBorder);
        this._localized[btn] = (btnEn, btnVi);
        var btnRow = NewFlow();
        btnRow.Controls.Add(btn);
        banner.AddRow(lbl);
        banner.AddRow(btnRow);
        return (banner, lbl, btn);
    }

    private (Panel Card, Label Title, Label Value, Label Subtitle) BuildKpiCard(string titleEn, string titleVi, string value, string subEn, string subVi)
    {
        var card = new CardPanel { Margin = new Padding(0) };
        var titleLbl = NewText(this.T(titleEn, titleVi), 9f, TextMuted, bold: true);
        this._localized[titleLbl] = (titleEn, titleVi);
        var valLbl = NewText(value, 20f, TextLight, bold: true);
        var subLbl = NewText(this.T(subEn, subVi), 8.5f, TextMuted);
        this._localized[subLbl] = (subEn, subVi);
        card.AddRow(titleLbl);
        card.AddRow(valLbl);
        card.AddRow(subLbl);
        return (card, titleLbl, valLbl, subLbl);
    }

    private VStack NewStack(Panel page)
    {
        var stack = new VStack();
        page.Controls.Add(stack);
        this._stacks.Add((page, stack));
        page.Resize += (_, _) => this.RefitSections();
        return stack;
    }

    /// <summary>
    /// Sizes each section's column to the page width and its height to the real wrapped content. A docked auto-size
    /// table measured itself at a tiny width (one word per line), which made cards very tall; measuring at the real width
    /// keeps text wrapping inside the window and lets the page scroll vertically, never horizontally.
    /// </summary>
    internal void RefitSections()
    {
        if (this._refitting)
        {
            return;
        }

        this._refitting = true;
        try
        {
            foreach (var (page, stack) in this._stacks)
            {
                if (!ReferenceEquals(page, this._sections[this._selectedSection]))
                {
                    continue;
                }

                ((ScrollPage)page).Fit(stack);
            }
        }
        finally
        {
            this._refitting = false;
        }
    }

    private static TableLayoutPanel NewStackTable()
    {
        var stack = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 0,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        return stack;
    }

    private static void AddRow(VStack stack, Control control, int bottomGap = 0) => stack.AddRow(control, bottomGap == 0 && control is CardPanel or EqualColumns ? 12 : bottomGap);

    private static void AddRow(TableLayoutPanel table, Control control, int bottomGap = 0)
    {
        control.Dock = DockStyle.Fill;
        if (bottomGap > 0)
        {
            control.Margin = new Padding(control.Margin.Left, control.Margin.Top, control.Margin.Right, bottomGap);
        }

        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.Controls.Add(control, 0, table.RowCount);
        table.RowCount++;
    }

    private static FlowLayoutPanel NewFlow() => new()
    {
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.LeftToRight,
        WrapContents = true,
        BackColor = Color.Transparent,
        Margin = new Padding(0, 2, 0, 2),
        Padding = new Padding(0),
    };

    /// <summary>
    /// Shared fonts (#753 review): every label, button, row rebuild and section switch reuses one
    /// <see cref="Font"/> per family/size/style instead of making a new GDI font each time. They live for the process.
    /// </summary>
    /// <param name="size">Size in points.</param>
    /// <param name="style">Style.</param>
    /// <param name="family">Font family.</param>
    /// <returns>The shared font.</returns>
    internal static Font UiFont(float size, FontStyle style = FontStyle.Regular, string family = "Segoe UI")
    {
        lock (FontCache)
        {
            if (!FontCache.TryGetValue((family, size, style), out var font))
            {
                font = new Font(family, size, style);
                FontCache[(family, size, style)] = font;
            }

            return font;
        }
    }

    private static Label NewText(string text, float size, Color color, bool bold = false) => new()
    {
        AutoSize = true,
        Text = text,
        Font = UiFont(size, bold ? FontStyle.Bold : FontStyle.Regular),
        ForeColor = color,
        BackColor = Color.Transparent,
        UseMnemonic = false,
        UseCompatibleTextRendering = true,
        Margin = new Padding(0, 2, 0, 4),
    };

    private static TableLayoutPanel DialogLayout(Form dlg)
    {
        var layout = NewStackTable();
        layout.AutoSize = false;
        layout.Dock = DockStyle.Fill;
        layout.Padding = new Padding(20, 12, 20, 16);
        dlg.Controls.Add(layout);
        layout.BringToFront();
        return layout;
    }

    /// <summary>Builds a dialog whose CLIENT area is <paramref name="width"/> × <paramref name="height"/> (H4: the title bar no
    /// longer eats the content), laid out by a table so nothing needs a horizontal scroll. The size is meant
    /// for 96 dpi: layout stays suspended until the dialog loads, so it is scaled once, together with its content.</summary>
    private static Form CreateModalDialog(string title, int width, int height)
    {
        var dlg = new Form
        {
            Text = title,
            ClientSize = new Size(width, height),
            MinimumSize = new Size(Math.Min(width, 360), Math.Min(height, 160)),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.Sizable,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false,
            BackColor = BgCard,
            ForeColor = TextLight,
            Font = UiFont(9.5f),
        };

        // Without the suspension the form scales itself as soon as AutoScaleMode is set, before it has a size or content.
        dlg.SuspendLayout();
        dlg.AutoScaleDimensions = new SizeF(96F, 96F);
        dlg.AutoScaleMode = AutoScaleMode.Dpi;
        dlg.Load += (_, _) =>
        {
            var before = dlg.Bounds;
            dlg.PerformAutoScale();
            ResizePills(dlg);
            dlg.ResumeLayout(true);
            FitDialog(dlg, before, Screen.FromControl(dlg).WorkingArea);
        };
        var heading = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(20, 16, 20, 0),
            Font = UiFont(13.5f, FontStyle.Bold),
            ForeColor = TextLight,
            Text = title,
            UseMnemonic = false,
        };
        dlg.Controls.Add(heading);
        return dlg;
    }

    /// <summary>
    /// Grows a dialog to the height its content needs, at most to the working area (then the content scrolls), and keeps
    /// it centred where it was. A dialog with a filling row (log, backup list) keeps its size: that row scrolls itself.
    /// </summary>
    /// <param name="dlg">The scaled dialog.</param>
    /// <param name="before">Its bounds before scaling.</param>
    /// <param name="workingArea">The screen's working area.</param>
    private static void FitDialog(Form dlg, Rectangle before, Rectangle workingArea)
    {
        if (workingArea.Width <= 0 || workingArea.Height <= 0)
        {
            return;
        }

        var width = Math.Min(dlg.Width, workingArea.Width);
        var height = dlg.Height;
        if (dlg.Controls.OfType<TableLayoutPanel>().FirstOrDefault() is { } layout
            && !layout.RowStyles.Cast<RowStyle>().Any(r => r.SizeType == SizeType.Percent))
        {
            var clientWidth = width - (dlg.Width - dlg.ClientSize.Width);
            var needed = dlg.Controls.OfType<Label>().Sum(l => l.GetPreferredSize(new Size(clientWidth, 0)).Height)
                + layout.GetPreferredSize(new Size(clientWidth, 0)).Height;
            height = Math.Max(height, needed + dlg.Height - dlg.ClientSize.Height);
            layout.AutoScroll = height > workingArea.Height;
        }

        height = Math.Min(height, workingArea.Height);
        dlg.MinimumSize = new Size(Math.Min(dlg.MinimumSize.Width, width), Math.Min(dlg.MinimumSize.Height, height));
        dlg.SetBounds(
            Math.Clamp(before.X + ((before.Width - width) / 2), workingArea.Left, workingArea.Right - width),
            Math.Clamp(before.Y + ((before.Height - height) / 2), workingArea.Top, workingArea.Bottom - height),
            width,
            height);
    }

    private int TouchMinHeight() =>
        this.IsHandleCreated ? (int)Math.Round(40F * Math.Max(1F, this.DeviceDpi / 96F)) : 40;

    internal void SelectSectionForTests(int index) => this.SelectSection(index);

    private (Panel Host, ComboBox Combo) CreateTouchComboBox(int width, Padding margin)
    {
        var scale = Math.Max(1F, this.DeviceDpi / 96F);
        var targetH = (int)Math.Round(40F * scale);
        var combo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = Math.Max(34, targetH - 6),
            BackColor = BgCardInner,
            ForeColor = TextLight,
            Width = width,
            Margin = Padding.Empty,
        };
        var host = new Panel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(3),
            Margin = margin,
            BackColor = BgCardInner,
        };
        host.Controls.Add(combo);
        combo.GotFocus += (_, _) => host.Invalidate();
        combo.LostFocus += (_, _) => host.Invalidate();
        host.Paint += (_, e) =>
        {
            if (combo.Focused)
            {
                using var pen = new Pen(GreenAccent, 2F);
                e.Graphics.DrawRectangle(pen, Rectangle.Inflate(host.ClientRectangle, -1, -1));
            }
        };
        combo.DrawItem += (_, e) =>
        {
            if (e.Index < 0 || e.Index >= combo.Items.Count)
            {
                return;
            }

            var selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            using var bg = new SolidBrush(selected ? BgButton : BgCardInner);
            e.Graphics.FillRectangle(bg, e.Bounds);
            var text = combo.GetItemText(combo.Items[e.Index]);
            TextRenderer.DrawText(
                e.Graphics,
                text,
                e.Font ?? combo.Font,
                e.Bounds,
                selected ? GreenAccent : TextLight,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        };
        return (host, combo);
    }

    private Button CreateButton(string text, Color back, Color fore, Color border)
    {
        var btn = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(0, this.TouchMinHeight()),
            BackColor = back,
            ForeColor = fore,
            FlatStyle = FlatStyle.Flat,
            Padding = new Padding(6, 0, 6, 0),
            Margin = new Padding(0, 0, 6, 6),
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
        };
        btn.FlatAppearance.BorderColor = border;
        btn.FlatAppearance.BorderSize = 1;
        btn.Paint += PaintDisabledButton;
        AttachDarkFocusRing(btn);
        return btn;
    }

    private static Color ResolveOpaqueBackColor(Control control)
    {
        for (Control? current = control; current is not null; current = current.Parent)
        {
            var bg = current.BackColor;
            if (bg != Color.Transparent && bg.A == 255)
            {
                return bg;
            }
        }

        return BgDark;
    }

    private static void AttachDarkFocusRing(Control control)
    {
        control.GotFocus += (_, _) => control.Invalidate();
        control.LostFocus += (_, _) => control.Invalidate();
        control.Paint += (_, e) =>
        {
            if (control.Focused)
            {
                var bg = ResolveOpaqueBackColor(control);
                var luma = ((0.2126 * bg.R) + (0.7152 * bg.G) + (0.0722 * bg.B)) / 255.0;
                var ringColor = luma > 0.35 ? PrimaryBtnFore : GreenAccent;
                using var pen = new Pen(ringColor, 2F);
                e.Graphics.DrawRectangle(pen, Rectangle.Inflate(control.ClientRectangle, -2, -2));
            }
        };
    }

    /// <summary>
    /// Every disabled button gets the same quiet look. Windows would keep the colours of the enabled button and write its
    /// text nearly black, which can't be read on the dark window.
    /// </summary>
    private static void PaintDisabledButton(object? sender, PaintEventArgs e)
    {
        if (sender is not Button { Enabled: false } btn)
        {
            return;
        }

        var t = (btn.FindForm() as HostWindowForm)?._theme ?? HostWindowTheme.Default;
        var inside = Rectangle.Inflate(btn.ClientRectangle, -1, -1);
        using var back = new SolidBrush(ToColor(t.BgInner));
        e.Graphics.FillRectangle(back, btn.ClientRectangle);
        if (btn.FlatAppearance.BorderSize > 0)
        {
            using var border = new Pen(ToColor(t.DisabledBorder));
            e.Graphics.DrawRectangle(border, 0, 0, btn.Width - 1, btn.Height - 1);
        }

        TextRenderer.DrawText(
            e.Graphics,
            btn.Text,
            btn.Font,
            inside,
            ToColor(t.TextMuted),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }

    /// <summary>The same for the text of a disabled check box; its box is drawn by Windows.</summary>
    private static void PaintDisabledCheckText(object? sender, PaintEventArgs e)
    {
        if (sender is not CheckBox { Enabled: false } box)
        {
            return;
        }

        var parent = box.Parent;
        while (parent is { BackColor.A: < 255, Parent: not null })
        {
            parent = parent.Parent;
        }

        var glyph = CheckBoxRenderer.GetGlyphSize(e.Graphics, System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedDisabled).Width + 2;
        var text = new Rectangle(glyph, 0, box.Width - glyph, box.Height);
        using var back = new SolidBrush(parent?.BackColor ?? BgCard);
        e.Graphics.FillRectangle(back, text);
        TextRenderer.DrawText(
            e.Graphics,
            box.Text,
            box.Font,
            text,
            TextMuted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }

    private static Color ToColor(HNMO.ClientLauncher.Core.BrandRgb rgb) =>
        Color.FromArgb(rgb.R, rgb.G, rgb.B);

    internal void ApplyBrand(
        string? logoUrl,
        string? accentColor,
        string? backgroundColor,
        string? panelColor,
        string? textColor)
    {
        var key = $"{accentColor}|{backgroundColor}|{panelColor}|{textColor}";
        if (!string.Equals(this._themeKey, key, StringComparison.Ordinal))
        {
            this._themeKey = key;
            var resolved = HostWindowTheme.Resolve(accentColor, backgroundColor, panelColor, textColor);
            this.ApplyTheme(resolved);
        }
        else
        {
            this.ApplyThemeButtons();
        }

        this.ApplyLogo(logoUrl);
    }

    private void CaptureInitialThemeRoles(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            if (child is CardPanel card)
            {
                this._themeRoles[card] = card.FillColor == BgCard
                    ? ThemeRole.Card
                    : card.FillColor == BgCardInner
                        ? ThemeRole.Inner
                        : ThemeRole.Fixed;
            }
            else if (child is Button btn && btn.Tag is ButtonKind kind)
            {
                this._themeRoles[btn] = kind switch
                {
                    ButtonKind.Primary => ThemeRole.ButtonPrimary,
                    ButtonKind.Danger => ThemeRole.ButtonDanger,
                    _ => ThemeRole.ButtonNormal,
                };
            }
            else if (child is Label lbl)
            {
                var fg = lbl.ForeColor;
                var bg = lbl.BackColor;
                var isFixedStatusColor = fg == AmberAccent || fg == RedAccent || fg == NoticeText || fg == GreenAccent
                    || bg == AmberBadgeBg || bg == RedBadgeBg || bg == GreenBadgeBg || bg == NoticeBg;
                if (isFixedStatusColor)
                {
                    this._themeRoles[lbl] = ThemeRole.Fixed;
                }
                else if (fg == TextMuted)
                {
                    this._themeRoles[lbl] = ThemeRole.TextMuted;
                }
                else if (fg == TextLight)
                {
                    var onWindow = lbl.Parent is not null && this._themeRoles.TryGetValue(lbl.Parent, out var pr) && pr == ThemeRole.Window;
                    this._themeRoles[lbl] = onWindow ? ThemeRole.TextOnWindow : ThemeRole.TextPrimary;
                }
            }
            else if (child is not ProgressBar && child is not PictureBox)
            {
                if (child.BackColor == BgDark)
                {
                    this._themeRoles[child] = ThemeRole.Window;
                }
                else if (child.BackColor == BgCard)
                {
                    this._themeRoles[child] = ThemeRole.Card;
                }
                else if (child.BackColor == BgCardInner)
                {
                    this._themeRoles[child] = ThemeRole.Inner;
                }
            }

            if (child.HasChildren)
            {
                this.CaptureInitialThemeRoles(child);
            }
        }
    }

    private void ApplyTheme(HostWindowTheme next)
    {
        this._theme = next;
        var nextBgWindow = ToColor(next.BgWindow);
        var nextBgCard = ToColor(next.BgCard);
        var nextBgInner = ToColor(next.BgInner);
        var nextBorder = ToColor(next.BorderLine);
        var nextTextOnWindow = ToColor(next.TextOnWindow);
        var nextTextPrimary = ToColor(next.TextPrimary);
        var nextTextMuted = ToColor(next.TextMuted);

        this.SuspendLayout();
        try
        {
            this.BackColor = nextBgWindow;
            this.ForeColor = nextTextOnWindow;
            this.ApplyThemeToChildren(
                this,
                next,
                nextBgWindow,
                nextBgCard,
                nextBgInner,
                nextBorder,
                nextTextOnWindow,
                nextTextPrimary,
                nextTextMuted);
            this.ApplyLanguageButtons();
            this.ApplyThemeButtons();
            this._creditFooterLabel.ForeColor = nextTextMuted;
            this._creditFooterLabel.Visible = true;
            this._creditFooterPanel.Visible = true;
            for (var i = 0; i < this._navButtons.Length; i++)
            {
                var selected = this._navButtons[i].AccessibleDescription == "selected";
                this._navButtons[i].BackColor = selected ? (next.IsBranded ? nextBgInner : GreenBadgeBg) : nextBgWindow;
                this._navButtons[i].ForeColor = selected ? ToColor(next.AccentOnPanel) : nextTextMuted;
            }

            this.Invalidate(true);
        }
        finally
        {
            this.ResumeLayout(performLayout: true);
        }
    }

    private void ApplyThemeToChildren(
        Control parent,
        HostWindowTheme next,
        Color nextBgWindow,
        Color nextBgCard,
        Color nextBgInner,
        Color nextBorder,
        Color nextTextOnWindow,
        Color nextTextPrimary,
        Color nextTextMuted)
    {
        foreach (Control child in parent.Controls)
        {
            // A control without a role keeps its colours; without this check it would get the first role, the window's background.
            var hasRole = this._themeRoles.TryGetValue(child, out var role);
            if (child is CardPanel card)
            {
                if (role == ThemeRole.Card)
                {
                    card.SetTheme(nextBgCard, nextBgWindow, nextBorder);
                }
                else if (role == ThemeRole.Inner)
                {
                    card.SetTheme(nextBgInner, nextBgCard, nextBorder);
                }
                else
                {
                    card.SetOutside(nextBgWindow);
                }
            }
            else if (child is Button btn && btn.Tag is ButtonKind kind)
            {
                StyleButton(btn, kind, next);
            }
            else if (hasRole && child is Label lbl)
            {
                switch (role)
                {
                    case ThemeRole.TextMuted:
                        lbl.ForeColor = nextTextMuted;
                        break;
                    case ThemeRole.TextPrimary:
                        lbl.ForeColor = nextTextPrimary;
                        break;
                    case ThemeRole.TextOnWindow:
                        lbl.ForeColor = nextTextOnWindow;
                        break;
                }
            }
            else if (hasRole && child is not ProgressBar && child is not PictureBox)
            {
                switch (role)
                {
                    case ThemeRole.Window:
                        child.BackColor = nextBgWindow;
                        break;
                    case ThemeRole.Card:
                        child.BackColor = nextBgCard;
                        break;
                    case ThemeRole.Inner:
                        child.BackColor = nextBgInner;
                        break;
                }
            }

            if (child.HasChildren)
            {
                this.ApplyThemeToChildren(
                    child,
                    next,
                    nextBgWindow,
                    nextBgCard,
                    nextBgInner,
                    nextBorder,
                    nextTextOnWindow,
                    nextTextPrimary,
                    nextTextMuted);
            }
        }
    }

    private void ApplyLogo(string? rawLogoUrl)
    {
        if (this._logoBox is null)
        {
            return;
        }

        var webPort = TrayState.ReadPorts(this._tray.RootDir).WebPort;
        var resolved = HostBrandLogoCache.ResolveLogoUrl(rawLogoUrl, webPort) ?? string.Empty;
        if (string.Equals(this._logoUrl, resolved, StringComparison.Ordinal))
        {
            return;
        }

        this._logoUrl = resolved;
        if (string.IsNullOrEmpty(resolved))
        {
            this._customLogoBytes = null;
            this.SetLogoImage(null);
            return;
        }

        var cached = HostBrandLogoCache.TryGetCachedBytes(this._tray.RootDir, resolved, webPort);
        if (cached is not null && this.TrySetLogoBytes(cached))
        {
            this._customLogoBytes = cached;
        }
        else
        {
            // Never wait for the network: show HNMO's logo immediately and swap when ready.
            this._customLogoBytes = null;
            this.SetLogoImage(null);
        }

        _ = Task.Run(async () =>
        {
            var downloaded = await HostBrandLogoCache.FetchAndCacheAsync(this._tray.RootDir, resolved, webPort: webPort).ConfigureAwait(false);
            if (downloaded is null || this.IsDisposed)
            {
                return;
            }

            if (this._customLogoBytes is not null && downloaded.AsSpan().SequenceEqual(this._customLogoBytes))
            {
                return;
            }

            try
            {
                this.BeginInvoke(() =>
                {
                    if (!this.IsDisposed && string.Equals(this._logoUrl, resolved, StringComparison.Ordinal))
                    {
                        if (this.TrySetLogoBytes(downloaded))
                        {
                            this._customLogoBytes = downloaded;
                        }
                    }
                });
            }
            catch (ObjectDisposedException)
            {
            }
            catch (InvalidOperationException)
            {
            }
        });
    }

    private bool TrySetLogoBytes(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            using var loaded = Image.FromStream(ms);
            var copy = new Bitmap(loaded);
            this.SetLogoImage(copy);
            return true;
        }
        catch (ArgumentException)
        {
            this.SetLogoImage(null);
            return false;
        }
    }

    private void SetLogoImage(Image? custom)
    {
        if (this._logoBox is null)
        {
            custom?.Dispose();
            return;
        }

        var old = this._customLogoImage;
        this._customLogoImage = custom;
        this._logoBox.Image = custom ?? HnmoLogo.Picture;
        old?.Dispose();

        var oldIcon = this._customWindowIcon;
        if (custom is not null)
        {
            using var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.DrawImage(custom, new Rectangle(0, 0, 32, 32));
            }

            var hIcon = bmp.GetHicon();
            try
            {
                using var temp = Icon.FromHandle(hIcon);
                this._customWindowIcon = (Icon)temp.Clone();
                this.Icon = this._customWindowIcon;
            }
            finally
            {
                DestroyIcon(hIcon);
            }
        }
        else
        {
            this._customWindowIcon = null;
            this.Icon = HnmoLogo.WindowIcon;
        }

        oldIcon?.Dispose();
        this._tray.SetCustomBrandIcon(custom);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static void StyleButton(Button btn, ButtonKind kind, HostWindowTheme? theme = null)
    {
        var t = theme ?? HostWindowTheme.Default;
        var (back, fore, border, bold) = kind switch
        {
            ButtonKind.Primary => (ToColor(t.Accent), ToColor(t.AccentInk), ToColor(t.Accent), true),
            ButtonKind.Danger => (RedBadgeBg, RedAccent, DangerBorder, false),
            _ => (ToColor(t.ButtonBack), ToColor(t.ButtonFore), ToColor(t.ButtonBorder), false),
        };
        btn.BackColor = back;
        btn.ForeColor = fore;
        btn.FlatAppearance.BorderColor = border;
        if (kind == ButtonKind.Primary)
        {
            btn.FlatAppearance.MouseOverBackColor = ToColor(t.AccentHover);
        }

        btn.Font = UiFont(9.25f, bold ? FontStyle.Bold : FontStyle.Regular);
    }

    private static Label CreatePillLabel(Color back, Color fore)
    {
        var lbl = new Label
        {
            AutoSize = false,
            Size = new Size(136, 24),
            TextAlign = ContentAlignment.MiddleCenter,
            Font = UiFont(8.5f, FontStyle.Bold),
            BackColor = back,
            ForeColor = fore,
            UseMnemonic = false,
        };
        lbl.Resize += (_, _) => ApplyRoundedRegion(lbl, 11);
        return lbl;
    }

    private static void SetPill(Label lbl, string text, Color back, Color fore)
    {
        text = "●  " + text;
        if (lbl.Text == text && lbl.BackColor == back && lbl.ForeColor == fore)
        {
            return;
        }

        lbl.BackColor = back;
        lbl.ForeColor = fore;
        lbl.Text = text;
        SizePill(lbl);
    }

    private static void SizePill(Label lbl)
    {
        var measured = TextRenderer.MeasureText(lbl.Text, lbl.Font);
        lbl.Size = new Size(Math.Max(92, measured.Width + 20), Math.Max(24, measured.Height + 8));
        ApplyRoundedRegion(lbl, 11);
    }

    private static (Color Back, Color Fore) ColorsForTone(string tone) => tone switch
    {
        "healthy" => (GreenBadgeBg, GreenAccent),
        "warn" => (AmberBadgeBg, AmberAccent),
        "bad" => (RedBadgeBg, RedAccent),
        _ => (NeutralBadgeBg, TextMuted),
    };

    private static (Color Back, Color Fore) GetRealmStateColors(string state) => state switch
    {
        "ready" => (GreenBadgeBg, GreenAccent),
        "starting" or "restarting" => (AmberBadgeBg, AmberAccent),
        "stopped" => (RedBadgeBg, RedAccent),
        _ => (NeutralBadgeBg, TextMuted),
    };

    /// <summary>Pills (the labels with a rounded region) are measured in real pixels, so scaling must not enlarge them again.</summary>
    private static void ResizePills(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            if (child is Label { Region: not null } pill)
            {
                SizePill(pill);
            }

            ResizePills(child);
        }
    }

    private static void ApplyRoundedRegion(Control control, int radius)
    {
        if (control.Width <= 0 || control.Height <= 0)
        {
            return;
        }

        using var path = CreateRoundedRectPath(new Rectangle(0, 0, control.Width, control.Height), radius);
        control.Region?.Dispose();
        control.Region = new Region(path);
    }

    private static GraphicsPath CreateRoundedRectPath(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        var d = Math.Max(2, Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height)));
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>Holds back painting while rows are replaced, so the old and the new rows change in one step.</summary>
    private sealed class PaintPause : IDisposable
    {
        private const int WmSetRedraw = 0x000B;
        private readonly Control? _control;

        public PaintPause(Control control)
        {
            if (control is { IsHandleCreated: true, Visible: true })
            {
                this._control = control;
                SendMessage(control.Handle, WmSetRedraw, 0, 0);
            }
        }

        public void Dispose()
        {
            if (this._control is { IsDisposed: false } control)
            {
                SendMessage(control.Handle, WmSetRedraw, 1, 0);
                control.Refresh();
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
        private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);
    }

    /// <summary>
    /// A section page that scrolls vertically only (owner 21 Dec: too small means scroll down, never hide and never
    /// scroll sideways). The content always gets the page width; a scroll bar appears only when it is taller.
    /// </summary>
    internal sealed class ScrollPage : Panel
    {
        private readonly VScrollBar _bar = new() { Dock = DockStyle.Right, Visible = false, TabStop = false };
        private Control? _content;

        public ScrollPage()
        {
            this.AutoScroll = false;
            this.DoubleBuffered = true;
            this.Controls.Add(this._bar);
            this._bar.ValueChanged += (_, _) => this.PlaceContent();
        }

        /// <summary>Gets a value indicating whether the vertical scroll bar is showing.</summary>
        public bool VerticalBarVisible => this._bar.Visible;

        /// <summary>Gets the scroll offset in pixels.</summary>
        public int ScrollOffset => this._bar.Visible ? this._bar.Value : 0;

        /// <summary>Sizes <paramref name="content"/> to the page width and its wrapped height, and updates the scroll bar.</summary>
        /// <param name="content">The section's content stack.</param>
        public void Fit(Control content)
        {
            this._content = content;
            var pad = this.Padding;
            var width = Math.Max(120, this.ClientSize.Width - pad.Horizontal);
            var height = content.GetPreferredSize(new Size(width, 0)).Height;
            var needBar = height + pad.Vertical > this.ClientSize.Height && this.ClientSize.Height > 0;
            if (needBar)
            {
                width = Math.Max(120, this.ClientSize.Width - pad.Horizontal - this._bar.Width);
                height = content.GetPreferredSize(new Size(width, 0)).Height;
            }

            content.Size = new Size(width, height);
            var total = height + pad.Vertical;
            this._bar.Visible = needBar;
            if (needBar)
            {
                this._bar.Minimum = 0;
                this._bar.LargeChange = Math.Max(1, this.ClientSize.Height);
                this._bar.SmallChange = 32;
                this._bar.Maximum = Math.Max(0, total - 1);
                var maxValue = Math.Max(0, total - this.ClientSize.Height);
                if (this._bar.Value > maxValue)
                {
                    this._bar.Value = maxValue;
                }
            }
            else
            {
                this._bar.Value = 0;
            }

            this.PlaceContent();
            content.PerformLayout();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            this.ScrollBy(-e.Delta / 120 * 48);
        }

        private void ScrollBy(int pixels)
        {
            if (!this._bar.Visible)
            {
                return;
            }

            var maxValue = Math.Max(0, this._bar.Maximum - this._bar.LargeChange + 1);
            this._bar.Value = Math.Clamp(this._bar.Value + pixels, 0, maxValue);
        }

        private void PlaceContent()
        {
            if (this._content is { } c)
            {
                c.Location = new Point(this.Padding.Left, this.Padding.Top - this.ScrollOffset);
            }
        }
    }

    /// <summary>
    /// A vertical stack: every row gets the full width and the height it needs at that width (text wraps, flows wrap).
    /// Docked auto-size tables measured rows at a tiny width and grew very tall; this measures at the real width.
    /// </summary>
    internal class VStack : Panel
    {
        public VStack()
        {
            this.DoubleBuffered = true;
            this.BackColor = Color.Transparent;
            this.Margin = new Padding(0);
            this.Padding = new Padding(0);
        }

        public T AddRow<T>(T control, int bottomGap = 0)
            where T : Control
        {
            if (control is not TextBoxBase and not ComboBox)
            {
                control.AutoSize = false;
            }

            control.Dock = DockStyle.None;
            if (bottomGap > 0)
            {
                control.Margin = new Padding(control.Margin.Left, control.Margin.Top, control.Margin.Right, bottomGap);
            }

            this.Controls.Add(control);
            return control;
        }

        public void ClearRows()
        {
            var old = this.Controls.Cast<Control>().ToList();
            this.Controls.Clear();
            foreach (var c in old)
            {
                c.Dispose();
            }
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            var w = proposedSize.Width > 1 && proposedSize.Width < int.MaxValue / 2 ? proposedSize.Width : Math.Max(this.Width, 200);
            var inner = Math.Max(1, w - this.Padding.Horizontal);
            var h = this.Padding.Vertical;
            foreach (Control c in this.Controls)
            {
                var cw = Math.Max(1, inner - c.Margin.Horizontal);
                h += c.Margin.Vertical + c.GetPreferredSize(new Size(cw, 0)).Height;
            }

            return new Size(w, h);
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            var inner = Math.Max(1, this.ClientSize.Width - this.Padding.Horizontal);
            var y = this.Padding.Top;
            foreach (Control c in this.Controls)
            {
                var cw = Math.Max(1, inner - c.Margin.Horizontal);
                var ch = c.GetPreferredSize(new Size(cw, 0)).Height;
                c.SetBounds(this.Padding.Left + c.Margin.Left, y + c.Margin.Top, cw, ch);
                if (c is VStack or EqualColumns or FlowLayoutPanel)
                {
                    c.PerformLayout();
                }

                y += c.Margin.Vertical + ch;
            }
        }
    }

    /// <summary>Equal-width columns (KPI cards), as tall as the tallest one at that width.</summary>
    internal sealed class EqualColumns : Panel
    {
        private const int Gap = 10;

        public EqualColumns()
        {
            this.DoubleBuffered = true;
            this.Margin = new Padding(0);
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            var w = proposedSize.Width > 1 && proposedSize.Width < int.MaxValue / 2 ? proposedSize.Width : Math.Max(this.Width, 300);
            var colW = this.ColumnWidth(w);
            var h = 0;
            foreach (Control c in this.Controls)
            {
                h = Math.Max(h, c.GetPreferredSize(new Size(colW, 0)).Height);
            }

            return new Size(w, h);
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            var colW = this.ColumnWidth(this.ClientSize.Width);
            var x = 0;
            foreach (Control c in this.Controls)
            {
                c.SetBounds(x, 0, colW, this.ClientSize.Height);
                c.PerformLayout();
                x += colW + Gap;
            }
        }

        private int ColumnWidth(int width)
        {
            var n = Math.Max(1, this.Controls.Count);
            return Math.Max(60, (width - (Gap * (n - 1))) / n);
        }
    }

    /// <summary>A rounded card: a <see cref="VStack"/> painted with the card fill and border.</summary>
    private sealed class CardPanel : VStack
    {
        private Color _fill;
        private Color _outside;
        private Color _border = BorderLine;

        public CardPanel()
            : this(BgCard, BgDark)
        {
        }

        public CardPanel(Color fill, Color outside)
            : this(fill, outside, BorderLine)
        {
        }

        public CardPanel(Color fill, Color outside, Color border)
        {
            this._fill = fill;
            this._outside = outside;
            this._border = border;
            this.ResizeRedraw = true;
            this.BackColor = fill;
            this.Padding = new Padding(16, 12, 16, 12);
        }

        public Color FillColor => this._fill;

        public void SetTheme(Color fill, Color outside, Color border)
        {
            this._fill = fill;
            this._outside = outside;
            this._border = border;
            this.BackColor = fill;
            this.Invalidate();
        }

        public void SetOutside(Color outside)
        {
            this._outside = outside;
            this.Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(this.Parent?.BackColor is { A: 255 } parentBack ? parentBack : this._outside);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, Math.Max(1, this.Width - 1), Math.Max(1, this.Height - 1));
            using var path = CreateRoundedRectPath(rect, 10);
            using var fillBrush = new SolidBrush(this._fill);
            e.Graphics.FillPath(fillBrush, path);
            using var pen = new Pen(this._border, 1f);
            e.Graphics.DrawPath(pen, path);
        }
    }
}

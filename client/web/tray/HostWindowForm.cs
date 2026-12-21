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

internal sealed record HostRealmRow(string Season, string Name, string State, int OnlineCount, int? ElapsedSeconds);

/// <summary>
/// Mock-up V2 Host Window: forest-dark single-page Server Overview with top status pill,
/// Invite friends, Operations modal, overflow menu, Web Relay warning banner, live 5/10/30m
/// scheduled restart countdown banner with Cancel, DB-dump backup history, and Diagnostics/Logs dialogs.
/// </summary>
internal sealed class HostWindowForm : Form
{
    private static readonly Color BgDark = Color.FromArgb(17, 22, 19);         // #111613
    private static readonly Color BgCard = Color.FromArgb(25, 31, 27);         // #191f1b
    private static readonly Color BgCardInner = Color.FromArgb(29, 37, 31);    // #1d251f
    private static readonly Color BgButton = Color.FromArgb(35, 44, 37);       // #232c25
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

    private readonly TrayAppContext _tray;
    private readonly System.Windows.Forms.Timer _clockTimer;
    private readonly List<string> _recentLog = [];
    private readonly List<HostBackupEntry> _backups = [];
    private readonly List<HostRealmRow> _realms = [];
    private readonly List<(string Name, string Season, string Map)> _players = [];

    // Header controls
    private readonly Panel _headerPanel;
    private readonly Label _statusBadgeLabel;
    private readonly Label _serverTitleLabel;
    private readonly Label _metaLabel;
    private readonly FlowLayoutPanel _headerActionsPanel;
    private readonly Button _inviteBtn;
    private readonly Button _operationsBtn;
    private readonly Button _overflowBtn;
    private readonly ContextMenuStrip _overflowMenu;
    private readonly Label _developerCreditLabel;

    // Banners
    private readonly Panel _bannersContainer;
    private readonly Panel _relayBannerPanel;
    private readonly Label _relayBannerLabel;
    private readonly Button _diagnoseBannerBtn;
    private readonly Panel _countdownBannerPanel;
    private readonly Label _countdownBannerLabel;
    private readonly Button _cancelRestartBtn;
    private readonly Panel _actionErrorBannerPanel;
    private readonly Label _actionErrorBannerLabel;
    private readonly Button _dismissActionErrorBtn;

    // Body + KPIs + Grids
    private readonly Panel _bodyScrollPanel;
    private readonly TableLayoutPanel _kpiTable;
    private readonly Label _kpiOnlineTitle;
    private readonly Label _kpiOnline;
    private readonly Label _kpiOnlineSub;
    private readonly Label _kpiRealmsTitle;
    private readonly Label _kpiRealms;
    private readonly Label _kpiRealmsSub;
    private readonly Label _kpiBackupTitle;
    private readonly Label _kpiBackup;
    private readonly Label _kpiBackupSub;

    private readonly TableLayoutPanel _contentGrid;
    private readonly Label _realmsCardTitle;
    private readonly Label _realmsActiveLabel;
    private readonly FlowLayoutPanel _realmsRowsPanel;

    private readonly Label _backupsCardTitle;
    private readonly Label _backupTotalLabel;
    private readonly Button _backupNowInlineBtn;
    private readonly Button _backupHistoryBtn;
    private readonly FlowLayoutPanel _backupsRowsPanel;

    private readonly Label _recentCardTitle;
    private readonly Label _overviewEventsLabel;

    private readonly Label _connectionsCardTitle;
    private readonly Label _webConnNameLabel;
    private readonly Label _webConnBadge;
    private readonly Label _desktopConnNameLabel;
    private readonly Label _desktopConnBadge;
    private readonly Button _systemDetailsBtn;

    private readonly Label _opsCardTitle;
    private readonly Button _opsScheduleBtn;
    private readonly Button _opsMaintenanceBtn;
    private readonly Button _opsLogsBtn;
    private readonly Button _opsPlayersBtn;

    private readonly Panel _hubCard;
    private readonly Label _hubCardTitle;
    private readonly Label _hubLinkStatusLabel;
    private readonly Button _hubLinkBtn;
    private readonly Button _hubUnlinkBtn;

    // Cached summary state
    private TrayStatus _currentStatus = TrayStatus.Starting;
    private JsonElement? _lastSummary;
    private string _gameName = "HenryN Mu Online";
    private string _lastVersion = "—";
    private int? _lastUptime;
    private string? _lastServerTime;
    private string? _lastTimeZone;
    private bool? _desktopReady;
    private bool _webGameReady;
    private string? _webGameState;
    private string? _webGameReason;
    private bool _databaseUp;
    private bool _maintenanceMode;
    private bool _weekendBoost;
    private double? _ramUsedMb;
    private double? _freeDiskGb;
    private bool _countdownActive;
    private DateTimeOffset? _countdownTargetUtc;
    private Panel _creditFooterPanel = null!;
    private Label _creditFooterLabel = null!;

    public bool IsCreditFooterVisible => this._creditFooterPanel.Visible && this._developerCreditLabel.Visible && this._creditFooterLabel.Visible && this._creditFooterPanel.Height > 0;

    public string CreditFooterText => $"{this._developerCreditLabel.Text}{this._creditFooterLabel.Text}";

    private bool _hasActionError;
    private bool _hubLinked;
    private string? _hubMaskedEmail;

    public HostWindowForm(TrayAppContext tray)
    {
        this._tray = tray;
        this.Text = "HNMO";
        this.AutoScaleDimensions = new SizeF(96F, 96F);
        this.AutoScaleMode = AutoScaleMode.Dpi;
        this.MinimumSize = new Size(680, 420);
        this.Size = new Size(1020, 720);
        this.StartPosition = FormStartPosition.CenterScreen;
        this.BackColor = BgDark;
        this.ForeColor = TextLight;
        this.Font = new Font("Segoe UI", 9.5f);

        this.FormClosing += async (_, e) =>
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                if (this._tray.Settings.KeepRunningOnClose)
                {
                    e.Cancel = true;
                    this.Hide();
                }
                else
                {
                    e.Cancel = true;
                    await this._tray.ConfirmStopAsync().ConfigureAwait(true);
                }
            }
        };

        // Header
        this._headerPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 104,
            BackColor = BgDark,
            Padding = new Padding(18, 12, 18, 10),
        };
        this._headerPanel.Paint += (_, e) =>
        {
            using var pen = new Pen(BorderLine, 1f);
            e.Graphics.DrawLine(pen, 0, this._headerPanel.Height - 1, this._headerPanel.Width, this._headerPanel.Height - 1);
        };

        var headerLeft = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.Transparent,
        };
        this._statusBadgeLabel = CreatePillLabel(AmberBadgeBg, AmberAccent);
        this._statusBadgeLabel.Location = new Point(0, 2);

        this._serverTitleLabel = new Label
        {
            Location = new Point(0, 30),
            AutoSize = true,
            Font = new Font("Segoe UI", 18.5f, FontStyle.Bold),
            ForeColor = TextLight,
            Text = this.T("Server Operations", "Điều hành máy chủ"),
            UseMnemonic = false,
        };

        this._metaLabel = new Label
        {
            Location = new Point(0, 68),
            Size = new Size(560, 20),
            AutoSize = false,
            AutoEllipsis = true,
            Font = new Font("Segoe UI", 9f),
            ForeColor = TextMuted,
            Text = this.FormatMetaText(),
            UseMnemonic = false,
        };
        headerLeft.SizeChanged += (_, _) =>
        {
            var maxHeaderLeftW = Math.Max(140, headerLeft.ClientSize.Width - 10);
            this._serverTitleLabel.MaximumSize = new Size(maxHeaderLeftW, 0);
            this._metaLabel.Width = maxHeaderLeftW;
        };
        headerLeft.Controls.AddRange([this._statusBadgeLabel, this._serverTitleLabel, this._metaLabel]);

        this._headerActionsPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(0, 22, 0, 0),
        };

        this._overflowMenu = new ContextMenuStrip
        {
            BackColor = BgCard,
            ForeColor = TextLight,
            Renderer = new DarkMenuRenderer(),
        };

        this._overflowBtn = CreateActionButton("⋯", BgButton, TextLight, BorderLine, 38, 36);
        this._overflowBtn.Font = new Font("Segoe UI", 12f, FontStyle.Bold);
        this._overflowBtn.Padding = new Padding(0);
        this._overflowBtn.Margin = new Padding(8, 0, 0, 0);
        this._overflowBtn.AccessibleName = this.T("More host actions", "Thao tác khác");
        this._overflowBtn.Click += (_, _) =>
        {
            this.RebuildOverflowMenu();
            this._overflowMenu.Show(this._overflowBtn, new Point(0, this._overflowBtn.Height + 4));
        };

        this._operationsBtn = CreateActionButton(this.T("Operations ›", "Vận hành ›"), GreenAccent, PrimaryBtnFore, GreenAccent, 122, 36);
        this._operationsBtn.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        this._operationsBtn.Margin = new Padding(8, 0, 0, 0);
        this._operationsBtn.Click += (_, _) => this.ShowOperationsDialog();

        this._inviteBtn = CreateActionButton(this.T("Invite friends", "Mời bạn bè"), BgButton, TextLight, BorderLine, 118, 36);
        this._inviteBtn.Margin = new Padding(0);
        this._inviteBtn.Click += (_, _) => this.ShowInviteFriendsDialog();

        this._headerActionsPanel.Controls.AddRange([this._overflowBtn, this._operationsBtn, this._inviteBtn]);
        this._headerPanel.Controls.Add(headerLeft);
        this._headerPanel.Controls.Add(this._headerActionsPanel);

        // Banners (Web relay warning + Restart countdown)
        this._bannersContainer = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(24, 10, 24, 0),
            Visible = false,
        };

        this._relayBannerPanel = CreateRoundedCard(960, 48, NoticeBg, NoticeBorder);
        this._relayBannerPanel.Margin = new Padding(0, 0, 0, 8);
        this._relayBannerPanel.Padding = new Padding(14, 8, 14, 8);
        this._relayBannerPanel.Visible = false;
        this._relayBannerLabel = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = NoticeText,
            Font = new Font("Segoe UI", 9.5f),
            AutoEllipsis = true,
            UseMnemonic = false,
        };
        this._diagnoseBannerBtn = CreateActionButton(this.T("View diagnostics", "Xem chẩn đoán"), BgButton, TextLight, BorderLine, 128, 30);
        this._diagnoseBannerBtn.Dock = DockStyle.Right;
        this._diagnoseBannerBtn.Click += (_, _) => this.ShowSystemDetailsDialog();
        this._relayBannerPanel.Controls.Add(this._relayBannerLabel);
        this._relayBannerPanel.Controls.Add(this._diagnoseBannerBtn);

        this._countdownBannerPanel = CreateRoundedCard(960, 48, NoticeBg, NoticeBorder);
        this._countdownBannerPanel.Margin = new Padding(0, 0, 0, 8);
        this._countdownBannerPanel.Padding = new Padding(14, 8, 14, 8);
        this._countdownBannerPanel.Visible = false;
        this._countdownBannerLabel = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = NoticeText,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            AutoEllipsis = true,
            UseMnemonic = false,
        };
        this._cancelRestartBtn = CreateActionButton(this.T("Cancel", "Hủy lịch"), BgButton, TextLight, BorderLine, 92, 30);
        this._cancelRestartBtn.Dock = DockStyle.Right;
        this._cancelRestartBtn.Click += async (_, _) => await this.CancelScheduledRestartAsync().ConfigureAwait(true);
        this._countdownBannerPanel.Controls.Add(this._countdownBannerLabel);
        this._countdownBannerPanel.Controls.Add(this._cancelRestartBtn);

        this._actionErrorBannerPanel = CreateRoundedCard(960, 44, RedBadgeBg, NoticeBorder);
        this._actionErrorBannerPanel.Margin = new Padding(0);
        this._actionErrorBannerPanel.Padding = new Padding(14, 6, 14, 6);
        this._actionErrorBannerPanel.Visible = false;
        this._actionErrorBannerLabel = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = RedAccent,
            Font = new Font("Segoe UI", 9.5f),
            AutoEllipsis = true,
            UseMnemonic = false,
        };
        this._dismissActionErrorBtn = CreateActionButton(this.T("Dismiss", "Đóng"), BgButton, TextLight, BorderLine, 84, 30);
        this._dismissActionErrorBtn.Dock = DockStyle.Right;
        this._dismissActionErrorBtn.Click += (_, _) =>
        {
            this._hasActionError = false;
            this.UpdateHeaderBadgeAndBanners();
        };
        this._actionErrorBannerPanel.Controls.Add(this._actionErrorBannerLabel);
        this._actionErrorBannerPanel.Controls.Add(this._dismissActionErrorBtn);

        this._bannersContainer.Controls.Add(this._relayBannerPanel);
        this._bannersContainer.Controls.Add(this._countdownBannerPanel);
        this._bannersContainer.Controls.Add(this._actionErrorBannerPanel);
        this._bannersContainer.SizeChanged += (_, _) =>
        {
            var scale = Math.Max(1f, this.DeviceDpi / 96f);
            var bannerWidth = Math.Max(280, this._bannersContainer.ClientSize.Width - (int)Math.Round(48f * scale));
            this._relayBannerPanel.Width = bannerWidth;
            this._countdownBannerPanel.Width = bannerWidth;
            this._actionErrorBannerPanel.Width = bannerWidth;
        };

        // Scrollable Body
        this._bodyScrollPanel = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            Padding = new Padding(18, 14, 18, 20),
        };

        // 3 KPI Cards
        this._kpiTable = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 120,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 14),
        };
        this._kpiTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        this._kpiTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        this._kpiTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34f));

        (var kpi1, this._kpiOnlineTitle, this._kpiOnline, this._kpiOnlineSub) = BuildKpiCard(
            this.T("Players online", "Người chơi online"),
            "0",
            this.T("Across running realms", "Tổng các realm đang chạy"));
        kpi1.Margin = new Padding(0, 0, 8, 0);

        (var kpi2, this._kpiRealmsTitle, this._kpiRealms, this._kpiRealmsSub) = BuildKpiCard(
            this.T("Realms running", "Realm đang chạy"),
            "0/0",
            this.T("Waiting for host status...", "Đang chờ trạng thái máy chủ..."));
        kpi2.Margin = new Padding(4, 0, 4, 0);

        (var kpi3, this._kpiBackupTitle, this._kpiBackup, this._kpiBackupSub) = BuildKpiCard(
            this.T("Last backup", "Sao lưu gần nhất"),
            "—",
            this.T("Host local time", "Giờ trên máy host"));
        kpi3.Margin = new Padding(8, 0, 0, 0);

        this._kpiTable.Controls.Add(kpi1, 0, 0);
        this._kpiTable.Controls.Add(kpi2, 1, 0);
        this._kpiTable.Controls.Add(kpi3, 2, 0);

        // Main 2-column content grid
        this._contentGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(0, 12, 0, 0),
        };
        this._contentGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 63f));
        this._contentGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 37f));

        var leftCol = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Margin = new Padding(0, 0, 8, 0),
        };

        var rightCol = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Margin = new Padding(8, 0, 0, 0),
        };

        // Left: Realms card
        var realmsCard = CreateRoundedCard(580, 258, BgCard, BorderLine);
        realmsCard.Margin = new Padding(0, 0, 0, 14);
        realmsCard.Padding = new Padding(16);
        var realmsHead = new Panel { Dock = DockStyle.Top, Height = 28 };
        this._realmsCardTitle = new Label { Dock = DockStyle.Left, AutoSize = true, Font = new Font("Segoe UI", 12f, FontStyle.Bold), ForeColor = TextLight, Text = this.T("Realms", "Realm"), UseMnemonic = false };
        this._realmsActiveLabel = new Label { Dock = DockStyle.Right, AutoSize = true, Font = new Font("Segoe UI", 8.5f), ForeColor = TextMuted, TextAlign = ContentAlignment.MiddleRight, Text = this.T("0 active", "0 đang hoạt động"), UseMnemonic = false };
        realmsHead.Controls.AddRange([this._realmsActiveLabel, this._realmsCardTitle]);
        this._realmsRowsPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(0, 8, 0, 0), AutoScroll = true };
        realmsCard.Controls.Add(this._realmsRowsPanel);
        realmsCard.Controls.Add(realmsHead);

        // Left: Backups card (displays HasDatabaseDump badges and Restore target confirmation)
        var backupsCard = CreateRoundedCard(580, 266, BgCard, BorderLine);
        backupsCard.Margin = new Padding(0, 0, 0, 14);
        backupsCard.Padding = new Padding(16);
        var backupsHead = new Panel { Dock = DockStyle.Top, Height = 34 };
        this._backupsCardTitle = new Label { Dock = DockStyle.Left, AutoSize = true, Font = new Font("Segoe UI", 12f, FontStyle.Bold), ForeColor = TextLight, Text = this.T("Backups", "Lịch sử sao lưu"), UseMnemonic = false };
        var backupHeaderBtns = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        this._backupHistoryBtn = CreateActionButton(this.T("All backups ›", "Tất cả ›"), BgButton, TextLight, BorderLine, 96, 30);
        this._backupHistoryBtn.Click += async (_, _) => await this.ShowBackupHistoryDialogAsync().ConfigureAwait(true);
        this._backupNowInlineBtn = CreateActionButton(this.T("Back up now", "Sao lưu ngay"), GreenAccent, PrimaryBtnFore, GreenAccent, 108, 30);
        this._backupNowInlineBtn.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        this._backupNowInlineBtn.Margin = new Padding(0, 0, 6, 0);
        this._backupNowInlineBtn.Click += async (_, _) => await this.TriggerBackupNowAsync().ConfigureAwait(true);
        backupHeaderBtns.Controls.AddRange([this._backupHistoryBtn, this._backupNowInlineBtn]);
        this._backupTotalLabel = new Label { Dock = DockStyle.Top, Height = 20, Font = new Font("Segoe UI", 8.5f), ForeColor = TextMuted, Text = this.T("No backups yet.", "Chưa có bản sao lưu."), UseMnemonic = false };
        backupsHead.Controls.AddRange([backupHeaderBtns, this._backupsCardTitle]);
        this._backupsRowsPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(0, 6, 0, 0), AutoScroll = true };
        backupsCard.Controls.Add(this._backupsRowsPanel);
        backupsCard.Controls.Add(this._backupTotalLabel);
        backupsCard.Controls.Add(backupsHead);

        // Left: Recent Activity card
        var recentCard = CreateRoundedCard(580, 146, BgCard, BorderLine);
        recentCard.Margin = new Padding(0);
        recentCard.Padding = new Padding(16);
        this._recentCardTitle = new Label { Dock = DockStyle.Top, Height = 28, Font = new Font("Segoe UI", 12f, FontStyle.Bold), ForeColor = TextLight, Text = this.T("Recent activity", "Hoạt động gần đây"), UseMnemonic = false };
        this._overviewEventsLabel = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 9f),
            Text = "—",
            UseMnemonic = false,
        };
        recentCard.Controls.Add(this._overviewEventsLabel);
        recentCard.Controls.Add(this._recentCardTitle);

        leftCol.Controls.AddRange([realmsCard, backupsCard, recentCard]);

        // Right: Player connections card
        var connectionsCard = CreateRoundedCard(340, 198, BgCard, BorderLine);
        connectionsCard.Margin = new Padding(0, 0, 0, 14);
        connectionsCard.Padding = new Padding(16);
        this._connectionsCardTitle = new Label { Dock = DockStyle.Top, Height = 28, Font = new Font("Segoe UI", 12f, FontStyle.Bold), ForeColor = TextLight, Text = this.T("Player connections", "Kết nối người chơi"), UseMnemonic = false };
        var connRows = new Panel { Dock = DockStyle.Top, Height = 82 };
        var webRow = new Panel { Dock = DockStyle.Top, Height = 38 };
        this._webConnNameLabel = new Label { Dock = DockStyle.Left, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, Text = "Web game S6", ForeColor = TextLight, UseMnemonic = false };
        this._webConnBadge = CreatePillLabel(AmberBadgeBg, AmberAccent);
        this._webConnBadge.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        this._webConnBadge.Location = new Point(webRow.Width - this._webConnBadge.Width, 7);
        webRow.SizeChanged += (_, _) => this._webConnBadge.Left = Math.Max(110, webRow.ClientSize.Width - this._webConnBadge.Width);
        webRow.Controls.AddRange([this._webConnNameLabel, this._webConnBadge]);

        var deskRow = new Panel { Dock = DockStyle.Top, Height = 38 };
        this._desktopConnNameLabel = new Label { Dock = DockStyle.Left, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, Text = "Desktop S6", ForeColor = TextLight, UseMnemonic = false };
        this._desktopConnBadge = CreatePillLabel(AmberBadgeBg, AmberAccent);
        this._desktopConnBadge.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        this._desktopConnBadge.Location = new Point(deskRow.Width - this._desktopConnBadge.Width, 7);
        deskRow.SizeChanged += (_, _) => this._desktopConnBadge.Left = Math.Max(110, deskRow.ClientSize.Width - this._desktopConnBadge.Width);
        deskRow.Controls.AddRange([this._desktopConnNameLabel, this._desktopConnBadge]);
        connRows.Controls.AddRange([deskRow, webRow]);

        this._systemDetailsBtn = CreateActionButton(this.T("System details ›", "Chi tiết hệ thống ›"), BgButton, TextLight, BorderLine, 148, 34);
        this._systemDetailsBtn.Dock = DockStyle.Bottom;
        this._systemDetailsBtn.Click += (_, _) => this.ShowSystemDetailsDialog();
        connectionsCard.Controls.AddRange([this._systemDetailsBtn, connRows, this._connectionsCardTitle]);

        // Right: Quick Operations card
        var opsCard = CreateRoundedCard(340, 232, BgCard, BorderLine);
        opsCard.Margin = new Padding(0, 0, 0, 14);
        opsCard.Padding = new Padding(16);
        this._opsCardTitle = new Label { Dock = DockStyle.Top, Height = 28, Font = new Font("Segoe UI", 12f, FontStyle.Bold), ForeColor = TextLight, Text = this.T("Operations", "Vận hành"), UseMnemonic = false };
        var opsStack = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(0, 4, 0, 0) };
        this._opsScheduleBtn = CreateActionButton(this.T("◷  Schedule restart (5 / 10 / 30m)", "◷  Hẹn khởi động lại (5 / 10 / 30p)"), BgCardInner, TextLight, BorderLine, 180, 38);
        this._opsScheduleBtn.AutoSize = false;
        this._opsScheduleBtn.MinimumSize = new Size(0, 38);
        this._opsScheduleBtn.AutoEllipsis = true;
        this._opsScheduleBtn.TextAlign = ContentAlignment.MiddleLeft;
        this._opsScheduleBtn.Margin = new Padding(0, 0, 0, 6);
        this._opsScheduleBtn.Click += (_, _) => this.ShowScheduleRestartDialog();

        this._opsMaintenanceBtn = CreateActionButton(this.T("◇  Maintenance mode: Off", "◇  Chế độ bảo trì: Tắt"), BgCardInner, TextLight, BorderLine, 180, 38);
        this._opsMaintenanceBtn.AutoSize = false;
        this._opsMaintenanceBtn.MinimumSize = new Size(0, 38);
        this._opsMaintenanceBtn.AutoEllipsis = true;
        this._opsMaintenanceBtn.TextAlign = ContentAlignment.MiddleLeft;
        this._opsMaintenanceBtn.Margin = new Padding(0, 0, 0, 6);
        this._opsMaintenanceBtn.Click += async (_, _) => await this.ToggleMaintenanceWithConfirmAsync().ConfigureAwait(true);

        this._opsPlayersBtn = CreateActionButton(this.T("☺  Online players (0)", "☺  Người chơi online (0)"), BgCardInner, TextLight, BorderLine, 180, 38);
        this._opsPlayersBtn.AutoSize = false;
        this._opsPlayersBtn.MinimumSize = new Size(0, 38);
        this._opsPlayersBtn.AutoEllipsis = true;
        this._opsPlayersBtn.TextAlign = ContentAlignment.MiddleLeft;
        this._opsPlayersBtn.Margin = new Padding(0, 0, 0, 6);
        this._opsPlayersBtn.Click += (_, _) => this.ShowPlayersDialog();

        this._opsLogsBtn = CreateActionButton(this.T("▤  View server logs", "▤  Xem nhật ký máy chủ"), BgCardInner, TextLight, BorderLine, 180, 38);
        this._opsLogsBtn.AutoSize = false;
        this._opsLogsBtn.MinimumSize = new Size(0, 38);
        this._opsLogsBtn.AutoEllipsis = true;
        this._opsLogsBtn.TextAlign = ContentAlignment.MiddleLeft;
        this._opsLogsBtn.Margin = new Padding(0);
        this._opsLogsBtn.Click += async (_, _) => await this.ShowLogsDialogAsync().ConfigureAwait(true);

        opsStack.Controls.AddRange([this._opsScheduleBtn, this._opsMaintenanceBtn, this._opsPlayersBtn, this._opsLogsBtn]);
        opsCard.Controls.AddRange([opsStack, this._opsCardTitle]);

        void ResizeOpsButtons()
        {
            var w = Math.Max(140, opsStack.ClientSize.Width - 2);
            this._opsScheduleBtn.Width = w;
            this._opsMaintenanceBtn.Width = w;
            this._opsPlayersBtn.Width = w;
            this._opsLogsBtn.Width = w;
        }

        opsStack.SizeChanged += (_, _) => ResizeOpsButtons();

        // Right: HNMO Hub (Google) link card
        this._hubCard = CreateRoundedCard(340, 134, BgCard, BorderLine);
        this._hubCard.Margin = new Padding(0);
        this._hubCard.Padding = new Padding(16);
        this._hubCardTitle = new Label
        {
            Dock = DockStyle.Top,
            Height = 26,
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            ForeColor = TextLight,
            Text = "HNMO Hub (Google)",
            UseMnemonic = false,
        };
        this._hubLinkStatusLabel = new Label
        {
            Dock = DockStyle.Top,
            Height = 36,
            Font = new Font("Segoe UI", 9f),
            ForeColor = TextMuted,
            Text = this.T("HNMO Hub (Google): Not linked", "HNMO Hub (Google): Chưa liên kết"),
            AutoEllipsis = true,
            UseMnemonic = false,
        };
        var hubBtnRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 36,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
        };
        this._hubLinkBtn = CreateActionButton(
            this.T("Sign in with Google (HNMO Hub)", "Đăng nhập Google (HNMO Hub)"),
            GreenAccent,
            PrimaryBtnFore,
            GreenAccent,
            180,
            34);
        this._hubLinkBtn.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
        this._hubLinkBtn.Click += (_, _) => this._tray.OpenAdminLoginPage();

        this._hubUnlinkBtn = CreateActionButton(
            this.T("Unlink HNMO Hub", "Hủy liên kết HNMO Hub"),
            BgButton,
            TextLight,
            BorderLine,
            140,
            34);
        this._hubUnlinkBtn.Visible = false;
        this._hubUnlinkBtn.Click += async (_, _) => await this.UnlinkHubAsync().ConfigureAwait(true);

        hubBtnRow.Controls.AddRange([this._hubLinkBtn, this._hubUnlinkBtn]);
        this._hubCard.Controls.AddRange([hubBtnRow, this._hubLinkStatusLabel, this._hubCardTitle]);

        rightCol.Controls.AddRange([connectionsCard, opsCard, this._hubCard]);

        this._contentGrid.Controls.Add(leftCol, 0, 0);
        this._contentGrid.Controls.Add(rightCol, 1, 0);

        this._contentGrid.SizeChanged += (_, _) =>
        {
            var scale = Math.Max(1f, this.DeviceDpi / 96f);
            var pad = (int)Math.Round(16f * scale);
            var gap = (int)Math.Round(16f * scale);
            var avail = Math.Max(460, this._contentGrid.ClientSize.Width - pad);
            var leftWidth = Math.Max(260, (int)(avail * 0.60));
            var rightWidth = avail - leftWidth - gap;
            var minRight = (int)Math.Round(220f * scale);
            if (rightWidth < minRight)
            {
                rightWidth = Math.Min(minRight, avail / 2);
                leftWidth = Math.Max(220, avail - rightWidth - gap);
            }

            realmsCard.Width = leftWidth;
            backupsCard.Width = leftWidth;
            recentCard.Width = leftWidth;
            connectionsCard.Width = rightWidth;
            opsCard.Width = rightWidth;
            this._hubCard.Width = rightWidth;
            ResizeOpsButtons();
            this.RenderRealmsRows();
            this.RenderBackupRows();
        };

        this._creditFooterPanel = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 30,
            BackColor = BgDark,
            Padding = new Padding(12, 0, 12, 0),
            Visible = true,
        };
        this._developerCreditLabel = new Label
        {
            Dock = DockStyle.Left,
            AutoSize = true,
            Padding = new Padding(0, 0, 16, 0),
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.25f),
            TextAlign = ContentAlignment.MiddleLeft,
            Text = TrayState.DeveloperCreditText(this._tray.Settings.Language),
            UseMnemonic = false,
            Visible = true,
        };
        this._creditFooterLabel = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.25f),
            TextAlign = ContentAlignment.MiddleLeft,
            UseMnemonic = false,
            Visible = true,
            Text = TrayState.L(
                " · HNMO Developments only develops the software; this server is run by its host.",
                " · HNMO Developments chỉ phát triển phần mềm; máy chủ này do chủ máy chủ vận hành.",
                this._tray.Settings.Language),
        };
        this._creditFooterPanel.Controls.Add(this._creditFooterLabel);
        this._creditFooterPanel.Controls.Add(this._developerCreditLabel);

        this._bodyScrollPanel.Controls.Add(this._contentGrid);
        this._bodyScrollPanel.Controls.Add(this._kpiTable);

        this.Controls.Add(this._bodyScrollPanel);
        this.Controls.Add(this._creditFooterPanel);
        this.Controls.Add(this._bannersContainer);
        this.Controls.Add(this._headerPanel);

        this._clockTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        this._clockTimer.Tick += (_, _) => this.OnClockTick();
        this._clockTimer.Start();

        this.RenderRealmsRows();
        this.RenderBackupRows();
        this.UpdateHeaderBadgeAndBanners();
    }

    internal string CurrentLanguage => this._tray.Settings.Language;

    internal bool IsRelayBannerVisible => this._relayBannerPanel.Visible;

    internal bool IsCountdownBannerVisible => this._countdownBannerPanel.Visible;

    internal string CountdownBannerText => this._countdownBannerLabel.Text;

    internal IReadOnlyList<HostBackupEntry> BackupItems => this._backups;

    internal IReadOnlyList<HostRealmRow> RealmItems => this._realms;

    internal IReadOnlyList<string> RecentLogEntries => this._recentLog;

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

    /// <summary>Focuses the requested host dashboard section (including settings / HNMO Hub controls).</summary>
    internal void SelectSection(int index)
    {
        if (index == 5 && this._hubCard.IsHandleCreated)
        {
            this._bodyScrollPanel.ScrollControlIntoView(this._hubCard);
        }
    }

    /// <summary>Clamps MinimumSize and Size so the host window stays cleanly within the screen working area.</summary>
    internal void ApplyResponsiveBounds(Rectangle workingArea, bool clampPosition = false)
    {
        if (workingArea.Width <= 0 || workingArea.Height <= 0)
        {
            return;
        }

        var scale = Math.Max(1f, this.DeviceDpi / 96f);
        var baseMinW = (int)Math.Round(680f * scale);
        var baseMinH = (int)Math.Round(420f * scale);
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
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        this.ApplyResponsiveBounds(Screen.FromControl(this).WorkingArea, clampPosition: false);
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
            this._hubLinkBtn.Visible = false;
            this._hubUnlinkBtn.Visible = true;
        }
        else
        {
            this._hubLinkStatusLabel.Text = this.T("HNMO Hub (Google): Not linked", "HNMO Hub (Google): Chưa liên kết");
            this._hubLinkBtn.Visible = true;
            this._hubUnlinkBtn.Visible = false;
        }
    }

    public void UpdateStatus(TrayStatus status)
    {
        if (this._currentStatus != status || this._recentLog.Count == 0)
        {
            this._currentStatus = status;
            this.PushRecent(TrayState.StatusText(status, this._tray.Settings.Language));
        }

        this.UpdateHeaderBadgeAndBanners();
    }

    public void ApplySummary(JsonElement summary)
    {
        this._lastSummary = summary.Clone();
        this._gameName = summary.TryGetProperty("gameName", out var gn) && !string.IsNullOrWhiteSpace(gn.GetString())
            ? gn.GetString()!.Trim()
            : "HenryN Mu Online";
        this._lastVersion = summary.TryGetProperty("version", out var v) ? v.GetString() ?? "—" : "—";
        this._serverTitleLabel.Text = this._gameName;
        this.Text = this._gameName;
        this._creditFooterPanel.Visible = true;
        this._developerCreditLabel.Visible = true;
        this._creditFooterLabel.Visible = true;

        var totalOnline = 0;
        var hasOnline = false;
        int? uptime = null;
        string? serverTime = null;
        string? timeZone = null;
        this._players.Clear();
        var maint = summary.TryGetProperty("maintenanceMode", out var mmTop) && mmTop.ValueKind == JsonValueKind.True;
        var boost = summary.TryGetProperty("weekendBoost", out var wbTop) && wbTop.ValueKind == JsonValueKind.True;
        var snapshotOnlineByRealm = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        if (summary.TryGetProperty("snapshots", out var snaps) && snaps.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in snaps.EnumerateArray())
            {
                var snapRealm = s.TryGetProperty("realm", out var rEl) ? rEl.GetString() ?? "s6" : "s6";
                if (s.TryGetProperty("onlineCount", out var oc) && oc.TryGetInt32(out var cnt))
                {
                    totalOnline += cnt;
                    hasOnline = true;
                    snapshotOnlineByRealm[snapRealm] = cnt;
                }

                if (uptime is null && s.TryGetProperty("uptimeSeconds", out var up) && up.TryGetInt32(out var upSec))
                {
                    uptime = upSec;
                }

                serverTime ??= s.TryGetProperty("serverTime", out var st) ? st.GetString() : null;
                timeZone ??= s.TryGetProperty("timeZone", out var tz) ? tz.GetString() : null;
                if (s.TryGetProperty("maintenanceMode", out var mm) && mm.ValueKind == JsonValueKind.True)
                {
                    maint = true;
                }

                if (s.TryGetProperty("weekendBoost", out var wb) && wb.ValueKind == JsonValueKind.True)
                {
                    boost = true;
                }

                if (s.TryGetProperty("players", out var pls) && pls.ValueKind == JsonValueKind.Array)
                {
                    foreach (var p in pls.EnumerateArray())
                    {
                        var pName = p.TryGetProperty("name", out var pn) ? pn.GetString() ?? "—" : "—";
                        var pSeason = p.TryGetProperty("season", out var ps) ? ps.GetString() ?? "s6" : "s6";
                        var pMap = p.TryGetProperty("map", out var pm) ? pm.GetString() ?? "—" : "—";
                        this._players.Add((pName, pSeason, pMap));
                    }
                }
            }
        }

        this._lastUptime = uptime;
        this._lastServerTime = serverTime;
        this._lastTimeZone = timeZone;
        this._maintenanceMode = maint;
        this._weekendBoost = boost;
        this._databaseUp = summary.TryGetProperty("database", out var dbEl) && dbEl.ValueKind == JsonValueKind.True;
        this._webGameReady = summary.TryGetProperty("webGame", out var wEl) && wEl.ValueKind == JsonValueKind.True;
        this._webGameState = summary.TryGetProperty("webGameState", out var wgsEl) ? wgsEl.GetString() : null;
        this._webGameReason = summary.TryGetProperty("webGameReason", out var wgrEl) ? wgrEl.GetString() : null;
        this._desktopReady = summary.TryGetProperty("desktopReady", out var drEl) && (drEl.ValueKind == JsonValueKind.True || drEl.ValueKind == JsonValueKind.False)
            ? drEl.GetBoolean()
            : (bool?)null;
        this._ramUsedMb = summary.TryGetProperty("ramUsedMb", out var rEl2) && rEl2.ValueKind == JsonValueKind.Number ? rEl2.GetDouble() : null;
        this._freeDiskGb = summary.TryGetProperty("disk", out var dEl) && dEl.TryGetProperty("freeDriveBytes", out var fEl)
            ? dEl.GetInt64() / (1024.0 * 1024.0 * 1024.0)
            : null;

        this._kpiOnline.Text = hasOnline ? totalOnline.ToString() : "0";
        this._opsPlayersBtn.Text = this.T($"☺  Online players ({totalOnline})", $"☺  Người chơi online ({totalOnline})");

        // Realms
        this._realms.Clear();
        if (summary.TryGetProperty("realmStatuses", out var realms) && realms.ValueKind == JsonValueKind.Array)
        {
            foreach (var r in realms.EnumerateArray())
            {
                var season = r.TryGetProperty("season", out var sEl) ? sEl.GetString() ?? string.Empty : string.Empty;
                var name = r.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? season : season;
                var state = r.TryGetProperty("state", out var stEl) ? stEl.GetString() ?? "off" : "off";
                var elapsed = r.TryGetProperty("elapsedSeconds", out var elEl) && elEl.ValueKind == JsonValueKind.Number ? (int?)elEl.GetInt32() : null;
                var online = r.TryGetProperty("onlineCount", out var ocEl) && ocEl.ValueKind == JsonValueKind.Number
                    ? ocEl.GetInt32()
                    : snapshotOnlineByRealm.TryGetValue(season, out var snapCnt) ? snapCnt : 0;
                this._realms.Add(new HostRealmRow(season, name, state, online, elapsed));
            }
        }

        this.RenderRealmsRows();

        var activeRealms = this._realms.Count(r => r.State is "ready" or "starting" or "restarting");
        this._kpiRealms.Text = this._realms.Count > 0 ? $"{activeRealms}/{this._realms.Count}" : "0/0";
        this._kpiRealmsSub.Text = this._realms.Count > 0
            ? string.Join(" · ", this._realms.Select(r => r.Name))
            : this.T("Waiting for host status...", "Đang chờ trạng thái máy chủ...");
        this._realmsActiveLabel.Text = this.T($"{activeRealms} active", $"{activeRealms} đang hoạt động");

        // Desktop readiness fallback from running realm state if explicit desktopReady omitted (supports Classic 0.97d and S6+)
        var effectiveDesktopReady = this._desktopReady ?? this._realms.Any(r => r.State == "ready");
        this._desktopReady = effectiveDesktopReady;

        // Backups (including HasDatabaseDump)
        this._backups.Clear();
        if (summary.TryGetProperty("backups", out var backupsEl) && backupsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var b in backupsEl.EnumerateArray())
            {
                var file = b.TryGetProperty("fileName", out var fn) ? fn.GetString() ?? string.Empty : string.Empty;
                if (string.IsNullOrWhiteSpace(file))
                {
                    continue;
                }

                var size = b.TryGetProperty("sizeBytes", out var sb) && sb.TryGetInt64(out var sz) ? sz : 0L;
                var created = b.TryGetProperty("createdSydney", out var cs) ? cs.GetString() ?? string.Empty : string.Empty;
                var hasDump = b.TryGetProperty("hasDatabaseDump", out var hd) && hd.ValueKind == JsonValueKind.True;
                this._backups.Add(new HostBackupEntry(file, size, created, hasDump));
            }
        }

        this.RenderBackupRows();

        var latestBackup = this._backups.FirstOrDefault();
        if (latestBackup is null && summary.TryGetProperty("lastBackup", out var lbEl) && lbEl.ValueKind == JsonValueKind.Object)
        {
            var fn = lbEl.TryGetProperty("fileName", out var lbFn) ? lbFn.GetString() ?? string.Empty : string.Empty;
            if (!string.IsNullOrWhiteSpace(fn))
            {
                var sz = lbEl.TryGetProperty("sizeBytes", out var lbSz) && lbSz.TryGetInt64(out var s) ? s : 0L;
                var cs = lbEl.TryGetProperty("createdSydney", out var lbCs) ? lbCs.GetString() ?? string.Empty : string.Empty;
                var hd = lbEl.TryGetProperty("hasDatabaseDump", out var lbHd) && lbHd.ValueKind == JsonValueKind.True;
                latestBackup = new HostBackupEntry(fn, sz, cs, hd);
            }
        }

        this._kpiBackup.Text = latestBackup is not null ? TrayState.FormatBackupClockTime(latestBackup.CreatedSydney) : "—";
        this._kpiBackupSub.Text = latestBackup is not null
            ? TrayState.FormatBackupDumpBadge(latestBackup.HasDatabaseDump, this.CurrentLanguage)
            : this.T("Host local time", "Giờ trên máy host");

        // Recent events
        if (summary.TryGetProperty("recentEvents", out var recEl) && recEl.ValueKind == JsonValueKind.Array)
        {
            var recLines = new List<string>();
            foreach (var ev in recEl.EnumerateArray().Take(4))
            {
                var ts = ev.TryGetProperty("time", out var tEl) ? tEl.GetString() : null;
                var msg = ev.TryGetProperty("message", out var mEl) ? mEl.GetString() : ev.ToString();
                if (!string.IsNullOrWhiteSpace(msg))
                {
                    recLines.Add(string.IsNullOrWhiteSpace(ts) ? msg! : $"{ts}   {msg}");
                }
            }

            if (recLines.Count > 0)
            {
                this._overviewEventsLabel.Text = string.Join(Environment.NewLine, recLines);
            }
        }

        // Scheduled restart countdown
        if (summary.TryGetProperty("scheduledRestart", out var sr) && sr.TryGetProperty("active", out var act) && act.ValueKind == JsonValueKind.True)
        {
            this._countdownActive = true;
            if (sr.TryGetProperty("targetUtc", out var tgtEl) && DateTimeOffset.TryParse(tgtEl.GetString(), out var parsedTarget))
            {
                this._countdownTargetUtc = parsedTarget;
            }
            else if (sr.TryGetProperty("remainingSeconds", out var remEl) && remEl.TryGetInt32(out var rem))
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
        this._opsMaintenanceBtn.Text = this._maintenanceMode
            ? this.T("◇  Maintenance mode: ON", "◇  Chế độ bảo trì: Đang bật")
            : this.T("◇  Maintenance mode: Off", "◇  Chế độ bảo trì: Tắt");

        this.UpdateHeaderBadgeAndBanners();
    }

    private void ApplyLocalization()
    {
        this._serverTitleLabel.Text = this._lastSummary is not null
            ? this._gameName
            : this.T("Server Operations", "Điều hành máy chủ");
        this._inviteBtn.Text = this.T("Invite friends", "Mời bạn bè");
        this._operationsBtn.Text = this.T("Operations ›", "Vận hành ›");
        this._diagnoseBannerBtn.Text = this.T("View diagnostics", "Xem chẩn đoán");
        this._cancelRestartBtn.Text = this.T("Cancel", "Hủy lịch");
        this._kpiOnlineTitle.Text = this.T("Players online", "Người chơi online");
        this._kpiOnlineSub.Text = this.T("Across running realms", "Tổng các realm đang chạy");
        this._kpiRealmsTitle.Text = this.T("Realms running", "Realm đang chạy");
        this._kpiBackupTitle.Text = this.T("Last backup", "Sao lưu gần nhất");
        this._realmsCardTitle.Text = this.T("Realms", "Realm");
        this._backupsCardTitle.Text = this.T("Backups", "Lịch sử sao lưu");
        this._backupNowInlineBtn.Text = this.T("Back up now", "Sao lưu ngay");
        this._backupHistoryBtn.Text = this.T("All backups ›", "Tất cả ›");
        this._recentCardTitle.Text = this.T("Recent activity", "Hoạt động gần đây");
        this._connectionsCardTitle.Text = this.T("Player connections", "Kết nối người chơi");
        this._systemDetailsBtn.Text = this.T("System details ›", "Chi tiết hệ thống ›");
        this._opsCardTitle.Text = this.T("Operations", "Vận hành");
        this._opsScheduleBtn.Text = this.T("◷  Schedule restart (5 / 10 / 30m)", "◷  Hẹn khởi động lại (5 / 10 / 30p)");
        this._opsLogsBtn.Text = this.T("▤  View server logs", "▤  Xem nhật ký máy chủ");
        this._developerCreditLabel.Text = TrayState.DeveloperCreditText(this._tray.Settings.Language);
        this._creditFooterLabel.Text = TrayState.L(
            " · HNMO Developments only develops the software; this server is run by its host.",
            " · HNMO Developments chỉ phát triển phần mềm; máy chủ này do chủ máy chủ vận hành.",
            this._tray.Settings.Language);
        this._creditFooterPanel.Visible = true;
        this._developerCreditLabel.Visible = true;
        this._creditFooterLabel.Visible = true;
        this._hubLinkBtn.Text = this.T("Sign in with Google (HNMO Hub)", "Đăng nhập Google (HNMO Hub)");
        this._hubUnlinkBtn.Text = this.T("Unlink HNMO Hub", "Hủy liên kết HNMO Hub");
        this.ApplyHubLinkStatus(this._hubLinked, this._hubMaskedEmail);

        if (this._lastSummary is { } summary)
        {
            this.ApplySummary(summary);
        }
        else
        {
            this._kpiRealmsSub.Text = this.T("Waiting for host status...", "Đang chờ trạng thái máy chủ...");
            this._kpiBackupSub.Text = this.T("Host local time", "Giờ trên máy host");
            this.RenderRealmsRows();
            this.RenderBackupRows();
            this.UpdateHeaderBadgeAndBanners();
        }
    }

    private string T(string en, string vi) => TrayState.L(en, vi, this._tray.Settings.Language);

    private void OnClockTick()
    {
        this._metaLabel.Text = this.FormatMetaText();
        if (this._countdownActive)
        {
            this.UpdateCountdownBannerText();
        }
    }

    private string FormatMetaText() =>
        $"{this._gameName} Host  ·  v{TrayState.FormatOrDash(this._lastVersion)}  ·  {this.T("Uptime", "Hoạt động")}: {TrayState.FormatDuration(this._lastUptime)}  ·  {TrayState.FormatOrDash(this._lastServerTime)} ({TrayState.FormatOrDash(this._lastTimeZone)})  ·  ◷ {DateTime.Now:HH:mm:ss}";

    public void PushRecent(string message)
    {
        this._recentLog.Insert(0, $"{DateTime.Now:HH:mm}   {TrayState.TruncateNotice(message, 120)}");
        if (this._recentLog.Count > 6)
        {
            this._recentLog.RemoveRange(6, this._recentLog.Count - 6);
        }

        if (this._overviewEventsLabel is not null && this._lastSummary is null)
        {
            this._overviewEventsLabel.Text = string.Join(Environment.NewLine, this._recentLog.Take(4));
        }
    }

    private void UpdateHeaderBadgeAndBanners()
    {
        var (badgeText, tone) = TrayState.ResolveHostBadge(
            this._currentStatus,
            this._desktopReady,
            this._webGameReady,
            this._maintenanceMode,
            this.CurrentLanguage);

        var (badgeBack, badgeFore) = ColorsForTone(tone);
        this._statusBadgeLabel.BackColor = badgeBack;
        this._statusBadgeLabel.ForeColor = badgeFore;
        this._statusBadgeLabel.Text = "●  " + badgeText;
        SizePill(this._statusBadgeLabel);

        // Player connection badges
        var desktopReady = this._desktopReady ?? false;
        if (this._webGameReady)
        {
            SetPill(this._webConnBadge, this.T("Ready", "Sẵn sàng"), GreenBadgeBg, GreenAccent);
        }
        else if (desktopReady)
        {
            SetPill(this._webConnBadge, this.T("Relay error", "Relay lỗi"), AmberBadgeBg, AmberAccent);
        }
        else
        {
            SetPill(this._webConnBadge, this.T("Not ready", "Chưa sẵn sàng"), AmberBadgeBg, AmberAccent);
        }

        if (this._webConnBadge.Parent is Control webParent)
        {
            this._webConnBadge.Location = new Point(Math.Max(110, webParent.ClientSize.Width - this._webConnBadge.Width), 7);
        }

        if (desktopReady)
        {
            SetPill(this._desktopConnBadge, this.T("Ready", "Sẵn sàng"), GreenBadgeBg, GreenAccent);
        }
        else
        {
            SetPill(this._desktopConnBadge, this.T("Not ready", "Chưa sẵn sàng"), AmberBadgeBg, AmberAccent);
        }

        if (this._desktopConnBadge.Parent is Control deskParent)
        {
            this._desktopConnBadge.Location = new Point(Math.Max(110, deskParent.ClientSize.Width - this._desktopConnBadge.Width), 7);
        }

        // Web relay warning banner: visible when Desktop S6 is ready while Web relay is not
        var relayWarning = desktopReady && !this._webGameReady;
        this._bannersContainer.Visible = relayWarning || this._countdownActive || this._hasActionError;
        this._dismissActionErrorBtn.Text = this.T("Dismiss", "Đóng");
        this._actionErrorBannerPanel.Visible = this._hasActionError;
        this._relayBannerPanel.Visible = relayWarning;
        if (relayWarning)
        {
            this._relayBannerLabel.Text = this.T(
                "Web relay not ready. Desktop players can still connect.",
                "Web relay chưa sẵn sàng. Người chơi desktop vẫn có thể kết nối.");
        }

        // Scheduled restart countdown banner
        this._countdownBannerPanel.Visible = this._countdownActive;
        if (this._countdownActive)
        {
            this.UpdateCountdownBannerText();
        }
    }

    private void UpdateCountdownBannerText()
    {
        var remaining = this._countdownTargetUtc is { } target
            ? Math.Max(0, (int)Math.Ceiling((target - DateTimeOffset.UtcNow).TotalSeconds))
            : 0;
        var clock = TrayState.FormatCountdownClock(remaining);
        this._countdownBannerLabel.Text = this.T(
            $"Server restart scheduled in {clock}",
            $"Khởi động lại máy chủ sau {clock}");
    }

    private void RenderRealmsRows()
    {
        this._realmsRowsPanel.Controls.Clear();
        if (this._realms.Count == 0)
        {
            this._realmsRowsPanel.Controls.Add(new Label
            {
                AutoSize = true,
                ForeColor = TextMuted,
                Font = new Font("Segoe UI", 9f),
                Text = this.T("Waiting for configured realms...", "Đang chờ danh sách realm..."),
                UseMnemonic = false,
            });
            return;
        }

        var rowWidth = Math.Max(220, this._realmsRowsPanel.ClientSize.Width - 8);
        foreach (var realm in this._realms)
        {
            var row = new Panel
            {
                Width = rowWidth,
                Height = 52,
                BackColor = BgCardInner,
                Margin = new Padding(0, 0, 0, 8),
                Padding = new Padding(12, 8, 12, 8),
            };

            var isUp = realm.State is "ready" or "starting" or "restarting";
            var subText = realm.State == "ready"
                ? this.T($"{realm.OnlineCount} players", $"{realm.OnlineCount} người chơi")
                : realm.State is "starting" or "restarting"
                    ? TrayState.RealmStateLabel(realm.State, realm.ElapsedSeconds, this.CurrentLanguage)
                    : this.T("Not accepting connections", "Chưa mở kết nối");

            var titleLbl = new Label
            {
                Location = new Point(12, 6),
                Size = new Size(Math.Max(90, rowWidth - 260), 20),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = TextLight,
                Text = realm.Name,
                AutoEllipsis = true,
                UseMnemonic = false,
            };
            var subLbl = new Label
            {
                Location = new Point(12, 27),
                Size = new Size(Math.Max(90, rowWidth - 260), 18),
                Font = new Font("Segoe UI", 8.5f),
                ForeColor = TextMuted,
                Text = subText,
                AutoEllipsis = true,
                UseMnemonic = false,
            };

            var (pillBack, pillFore) = GetRealmStateColors(realm.State);
            var statePill = CreatePillLabel(pillBack, pillFore);
            statePill.Text = "●  " + TrayState.RealmStateLabel(realm.State, realm.ElapsedSeconds, this.CurrentLanguage);
            SizePill(statePill);
            statePill.Location = new Point(Math.Max(140, rowWidth - statePill.Width - 118), 14);

            Button actionBtn;
            if (isUp)
            {
                actionBtn = CreateActionButton("⋯", BgButton, TextLight, BorderLine, 38, 32);
                var captured = realm;
                actionBtn.Click += (_, _) => this.ShowRealmActionsDialog(captured);
            }
            else
            {
                actionBtn = CreateActionButton(this.T("▷ Start", "▷ Khởi động"), BgButton, TextLight, BorderLine, 96, 32);
                var captured = realm;
                actionBtn.Click += async (_, _) =>
                {
                    var res = await this._tray.PostJsonDetailedAsync($"/api/control/realms/{captured.Season}/start", new { }).ConfigureAwait(true);
                    if (res.IsSuccess)
                    {
                        this.PushRecent(this.T($"Starting {captured.Name}.", $"Đang khởi động {captured.Name}."));
                    }
                    else
                    {
                        this._tray.SurfaceActionError(res.ErrorMessage);
                    }
                };
            }

            var actionWidth = Math.Max(actionBtn.Width, actionBtn.GetPreferredSize(Size.Empty).Width);
            actionBtn.Location = new Point(Math.Max(160, rowWidth - actionWidth - 12), 10);
            statePill.Location = new Point(Math.Max(100, actionBtn.Left - statePill.Width - 10), 14);
            var textMaxWidth = Math.Max(70, statePill.Left - 18);
            titleLbl.Width = textMaxWidth;
            subLbl.Width = textMaxWidth;

            row.Controls.AddRange([titleLbl, subLbl, statePill, actionBtn]);
            this._realmsRowsPanel.Controls.Add(row);
        }
    }

    private void RenderBackupRows()
    {
        this._backupsRowsPanel.Controls.Clear();
        var totalBytes = this._backups.Sum(b => b.SizeBytes);
        this._backupTotalLabel.Text = this._backups.Count == 0
            ? this.T("No backups yet.", "Chưa có bản sao lưu nào.")
            : this.T(
                $"{this._backups.Count} backup(s)  ·  Total {TrayState.FormatBackupSize(totalBytes)}",
                $"{this._backups.Count} bản sao lưu  ·  Tổng {TrayState.FormatBackupSize(totalBytes)}");

        var rowWidth = Math.Max(220, this._backupsRowsPanel.ClientSize.Width - 8);
        if (this._backups.Count == 0)
        {
            this._backupsRowsPanel.Controls.Add(new Label
            {
                AutoSize = true,
                ForeColor = TextMuted,
                Text = this.T("Press Back up now to create an archive with save files and PostgreSQL dump.", "Bấm Sao lưu ngay để tạo bản sao lưu dữ liệu và CSDL PostgreSQL."),
                UseMnemonic = false,
            });
            return;
        }

        foreach (var backup in this._backups.Take(3))
        {
            this._backupsRowsPanel.Controls.Add(this.BuildBackupRowControl(backup, rowWidth));
        }
    }

    private Panel BuildBackupRowControl(HostBackupEntry backup, int rowWidth)
    {
        var row = new Panel
        {
            Width = rowWidth,
            Height = 56,
            BackColor = BgCardInner,
            Margin = new Padding(0, 0, 0, 8),
            Padding = new Padding(12, 8, 12, 8),
        };

        var nameLbl = new Label
        {
            Location = new Point(12, 7),
            Size = new Size(Math.Max(90, rowWidth - 270), 20),
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            ForeColor = TextLight,
            Text = backup.FileName,
            AutoEllipsis = true,
            UseMnemonic = false,
        };
        var metaLbl = new Label
        {
            Location = new Point(12, 29),
            Size = new Size(Math.Max(90, rowWidth - 270), 18),
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = TextMuted,
            Text = $"{TrayState.FormatOrDash(backup.CreatedSydney)}  ·  {TrayState.FormatBackupSize(backup.SizeBytes)}",
            AutoEllipsis = true,
            UseMnemonic = false,
        };

        var dumpPill = CreatePillLabel(
            backup.HasDatabaseDump ? GreenBadgeBg : AmberBadgeBg,
            backup.HasDatabaseDump ? GreenAccent : AmberAccent);
        dumpPill.Text = "●  " + TrayState.FormatBackupDumpBadge(backup.HasDatabaseDump, this.CurrentLanguage);
        SizePill(dumpPill);
        dumpPill.Location = new Point(Math.Max(140, rowWidth - dumpPill.Width - 98), 16);

        var restoreBtn = CreateActionButton(this.T("Restore", "Khôi phục"), BgButton, TextLight, BorderLine, 82, 30);
        var restoreWidth = Math.Max(restoreBtn.Width, restoreBtn.GetPreferredSize(Size.Empty).Width);
        restoreBtn.Location = new Point(Math.Max(160, rowWidth - restoreWidth - 12), 13);
        dumpPill.Location = new Point(Math.Max(100, restoreBtn.Left - dumpPill.Width - 10), 16);
        var textWidth = Math.Max(70, dumpPill.Left - 18);
        nameLbl.Width = textWidth;
        metaLbl.Width = textWidth;
        restoreBtn.Click += async (_, _) => await this.ConfirmAndRestoreBackupAsync(backup).ConfigureAwait(true);

        row.Controls.AddRange([nameLbl, metaLbl, dumpPill, restoreBtn]);
        return row;
    }

    private void RebuildOverflowMenu()
    {
        this._overflowMenu.Items.Clear();
        this._overflowMenu.Items.Add(this.T("Backup history & restore", "Lịch sử sao lưu & khôi phục"), null, async (_, _) => await this.ShowBackupHistoryDialogAsync().ConfigureAwait(true));
        this._overflowMenu.Items.Add(this.T("Online players", "Người chơi online"), null, (_, _) => this.ShowPlayersDialog());
        this._overflowMenu.Items.Add(new ToolStripSeparator());
        this._overflowMenu.Items.Add(this.T("Admin panel", "Trang quản trị"), null, (_, _) => this._tray.OpenAdminPanel());
        this._overflowMenu.Items.Add(this.T("Web game", "Mở game web"), null, (_, _) => this._tray.OpenGame());
        this._overflowMenu.Items.Add(new ToolStripSeparator());

        var boostItem = new ToolStripMenuItem(this.T("Weekend boost (2x EXP)", "Tăng EXP cuối tuần (x2)"))
        {
            Checked = this._weekendBoost,
        };
        boostItem.Click += async (_, _) =>
        {
            await this._tray.PostJsonAsync("/api/control/host-window/weekend-boost", new { enabled = !this._weekendBoost }).ConfigureAwait(true);
            await this.RefreshSummaryOnceAsync().ConfigureAwait(true);
        };
        this._overflowMenu.Items.Add(boostItem);

        this._overflowMenu.Items.Add(this.T("Settings & Language (EN / VI)", "Cài đặt & Ngôn ngữ (EN / VI)"), null, (_, _) => this.ShowSettingsDialog());
        this._overflowMenu.Items.Add(this.T("Open save folder", "Mở thư mục lưu"), null, (_, _) => this.OpenSaveFolder());
        this._overflowMenu.Items.Add(new ToolStripSeparator());
        this._overflowMenu.Items.Add(this.T("Restart HNMO", "Khởi động lại HNMO"), null, async (_, _) => await this._tray.RestartAsync().ConfigureAwait(true));
        this._overflowMenu.Items.Add(this.T("Stop HNMO", "Tắt HNMO"), null, async (_, _) => await this._tray.ConfirmStopAsync().ConfigureAwait(true));
    }

    private void ShowRealmActionsDialog(HostRealmRow realm)
    {
        using var dlg = CreateModalDialog(realm.Name, 360, 200);
        var info = new Label
        {
            Location = new Point(20, 56),
            Size = new Size(320, 36),
            ForeColor = TextMuted,
            Text = this.T("Restarting or stopping a realm disconnects players inside it.", "Khởi động lại hoặc dừng realm sẽ ngắt kết nối người chơi trong realm."),
            UseMnemonic = false,
        };

        var restartBtn = CreateActionButton(this.T("↻  Restart realm", "↻  Khởi động lại realm"), BgButton, TextLight, BorderLine, 320, 36);
        restartBtn.Location = new Point(20, 102);
        restartBtn.Click += async (_, _) =>
        {
            var confirm = MessageBox.Show(
                dlg,
                this.T($"Restart {realm.Name}? Connected players will be disconnected.", $"Khởi động lại {realm.Name}? Người chơi đang kết nối sẽ bị ngắt."),
                realm.Name,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (confirm == DialogResult.Yes)
            {
                var res = await this._tray.PostJsonDetailedAsync($"/api/control/realms/{realm.Season}/restart", new { }).ConfigureAwait(true);
                if (!res.IsSuccess)
                {
                    this.PushRecent(res.ErrorMessage ?? this.T("Restart failed.", "Khởi động lại thất bại."));
                    MessageBox.Show(dlg, res.ErrorMessage ?? this.T("Restart failed.", "Khởi động lại thất bại."), realm.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                dlg.Close();
            }
        };
        var stopBtn = CreateActionButton(this.T("■  Stop realm", "■  Dừng realm"), RedBadgeBg, RedAccent, NoticeBorder, 320, 36);
        stopBtn.Location = new Point(20, 146);
        stopBtn.Click += async (_, _) =>
        {
            var confirm = MessageBox.Show(
                dlg,
                this.T($"Stop {realm.Name}? Connected players will be disconnected.", $"Dừng {realm.Name}? Người chơi đang kết nối sẽ bị ngắt."),
                realm.Name,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (confirm == DialogResult.Yes)
            {
                var res = await this._tray.PostJsonDetailedAsync($"/api/control/realms/{realm.Season}/stop", new { }).ConfigureAwait(true);
                if (!res.IsSuccess)
                {
                    this.PushRecent(res.ErrorMessage ?? this.T("Stop failed.", "Dừng realm thất bại."));
                    MessageBox.Show(dlg, res.ErrorMessage ?? this.T("Stop failed.", "Dừng realm thất bại."), realm.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                dlg.Close();
            }
        };

        dlg.Controls.AddRange([info, restartBtn, stopBtn]);
        dlg.ShowDialog(this);
    }

    private void ShowOperationsDialog()
    {
        using var dlg = CreateModalDialog(this.T("Server Operations", "Vận hành máy chủ"), 440, 360);
        var y = 60;
        void AddOpRow(string title, string detail, Func<Task> onClick)
        {
            var btn = CreateActionButton($"{title}\n{detail}", BgCardInner, TextLight, BorderLine, 400, 48);
            btn.Location = new Point(20, y);
            btn.TextAlign = ContentAlignment.MiddleLeft;
            btn.Padding = new Padding(12, 4, 12, 4);
            btn.Click += async (_, _) =>
            {
                dlg.Close();
                await onClick().ConfigureAwait(true);
            };
            dlg.Controls.Add(btn);
            y += 54;
        }

        AddOpRow(
            this.T("↓  Back up now", "↓  Sao lưu ngay"),
            this.T("Create a backup archive with save data & database dump", "Tạo bản sao lưu dữ liệu và cơ sở dữ liệu"),
            () => this.TriggerBackupNowAsync());

        AddOpRow(
            this.T("▤  Backup history & restore", "▤  Lịch sử sao lưu & khôi phục"),
            this.T("Inspect DB dump status and restore backups", "Xem trạng thái CSDL và khôi phục bản sao lưu"),
            () => this.ShowBackupHistoryDialogAsync());

        AddOpRow(
            this._countdownActive ? this.T("◷  Change restart schedule", "◷  Đổi lịch khởi động lại") : this.T("◷  Schedule restart", "◷  Hẹn khởi động lại"),
            this.T("Send 5 / 10 / 30 min in-game countdown before restart", "Báo đếm ngược 5 / 10 / 30 phút cho người chơi trong game"),
            () => { this.ShowScheduleRestartDialog(); return Task.CompletedTask; });

        AddOpRow(
            this._maintenanceMode ? this.T("◇  Disable maintenance mode", "◇  Kết thúc bảo trì") : this.T("◇  Enable maintenance mode", "◇  Bật bảo trì"),
            this.T("Control new player logins", "Điều khiển phiên đăng nhập mới"),
            () => this.ToggleMaintenanceWithConfirmAsync());

        AddOpRow(
            this.T("≡  View server logs", "≡  Xem nhật ký máy chủ"),
            this.T("Inspect live logs or download archive", "Mở nhật ký trực tiếp hoặc tải về"),
            () => this.ShowLogsDialogAsync());

        dlg.Height = y + 24;
        dlg.ShowDialog(this);
    }

    private void ShowScheduleRestartDialog()
    {
        using var dlg = CreateModalDialog(this.T("Schedule restart", "Hẹn khởi động lại"), 420, 230);
        var desc = new Label
        {
            Location = new Point(20, 56),
            Size = new Size(380, 42),
            ForeColor = TextMuted,
            Text = this.T("The launcher sends countdown notices in-game so players can prepare before the host restarts.", "Launcher gửi đếm ngược trong game để người chơi chuẩn bị trước khi host khởi động lại."),
            UseMnemonic = false,
        };

        var combo = new ComboBox
        {
            Location = new Point(20, 108),
            Width = 380,
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = BgCardInner,
            ForeColor = TextLight,
        };
        combo.Items.AddRange(
        [
            this.T("5 minutes", "5 phút"),
            this.T("10 minutes", "10 phút"),
            this.T("30 minutes", "30 phút"),
        ]);
        combo.SelectedIndex = 0;

        var cancelBtn = CreateActionButton(this.T("Cancel", "Hủy"), BgButton, TextLight, BorderLine, 92, 34);
        cancelBtn.Location = new Point(200, 152);
        cancelBtn.DialogResult = DialogResult.Cancel;

        var scheduleBtn = CreateActionButton(this.T("Schedule", "Đặt lịch"), GreenAccent, PrimaryBtnFore, GreenAccent, 100, 34);
        scheduleBtn.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        scheduleBtn.Location = new Point(300, 152);
        scheduleBtn.Click += async (_, _) =>
        {
            var minutes = combo.SelectedIndex switch { 1 => 10, 2 => 30, _ => 5 };
            var res = await this._tray.PostJsonDetailedAsync("/api/control/host-window/restart-countdown", new { minutes }).ConfigureAwait(true);
            if (!res.IsSuccess)
            {
                this.PushRecent(res.ErrorMessage ?? this.T("Could not schedule restart.", "Không thể hẹn lịch khởi động lại."));
                MessageBox.Show(dlg, res.ErrorMessage ?? this.T("Could not schedule restart.", "Không thể hẹn lịch khởi động lại."), "HNMO", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            this._countdownActive = true;
            if (res.Body is { } doc && doc.TryGetProperty("scheduledRestart", out var sr) && sr.TryGetProperty("targetUtc", out var tgt) && DateTimeOffset.TryParse(tgt.GetString(), out var parsed))
            {
                this._countdownTargetUtc = parsed;
            }
            else
            {
                this._countdownTargetUtc = DateTimeOffset.UtcNow.AddMinutes(minutes);
            }

            this.UpdateHeaderBadgeAndBanners();
            await this.RefreshSummaryOnceAsync().ConfigureAwait(true);
            dlg.DialogResult = DialogResult.OK;
            dlg.Close();
        };

        dlg.Controls.AddRange([desc, combo, cancelBtn, scheduleBtn]);
        dlg.CancelButton = cancelBtn;
        dlg.ShowDialog(this);
    }

    private async Task CancelScheduledRestartAsync()
    {
        await this._tray.PostJsonAsync("/api/control/host-window/restart-countdown/cancel", new { }).ConfigureAwait(true);
        this._countdownActive = false;
        this._countdownTargetUtc = null;
        this.UpdateHeaderBadgeAndBanners();
        await this.RefreshSummaryOnceAsync().ConfigureAwait(true);
    }

    private async Task TriggerBackupNowAsync()
    {
        var result = await this._tray.PostJsonDetailedAsync("/api/control/backup", new { }).ConfigureAwait(true);
        await this.RefreshSummaryOnceAsync().ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            this._tray.SurfaceActionError(result.ErrorMessage);
            return;
        }

        if (result.Body is { } doc && doc.TryGetProperty("backup", out var bEl) && bEl.TryGetProperty("fileName", out var fn))
        {
            var hasDb = doc.TryGetProperty("databaseDump", out var dd) && dd.ValueKind == JsonValueKind.True;
            var msg = hasDb
                ? this.T($"Backup created ({fn.GetString()}) with PostgreSQL dump.", $"Đã tạo bản sao lưu ({fn.GetString()}) kèm CSDL PostgreSQL.")
                : this.T($"Backup created ({fn.GetString()}) — configuration only (database offline).", $"Đã tạo bản sao lưu ({fn.GetString()}) — chỉ cấu hình (CSDL ngoại tuyến).");
            MessageBox.Show(this, msg, "HNMO", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private async Task ShowBackupHistoryDialogAsync()
    {
        var fresh = await this._tray.GetJsonAsync("/api/control/backups").ConfigureAwait(true);
        if (fresh is { } doc && doc.TryGetProperty("backups", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            this._backups.Clear();
            foreach (var b in arr.EnumerateArray())
            {
                var file = b.TryGetProperty("fileName", out var fn) ? fn.GetString() ?? string.Empty : string.Empty;
                if (string.IsNullOrWhiteSpace(file))
                {
                    continue;
                }

                var size = b.TryGetProperty("sizeBytes", out var sb) && sb.TryGetInt64(out var sz) ? sz : 0L;
                var created = b.TryGetProperty("createdSydney", out var cs) ? cs.GetString() ?? string.Empty : string.Empty;
                var hasDump = b.TryGetProperty("hasDatabaseDump", out var hd) && hd.ValueKind == JsonValueKind.True;
                this._backups.Add(new HostBackupEntry(file, size, created, hasDump));
            }

            this.RenderBackupRows();
        }

        using var dlg = CreateModalDialog(this.T("Backup history & restore", "Lịch sử sao lưu & khôi phục"), 660, 460);
        var listPanel = new FlowLayoutPanel
        {
            Location = new Point(20, 56),
            Size = new Size(620, 332),
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
        };

        void PopulateList()
        {
            listPanel.Controls.Clear();
            if (this._backups.Count == 0)
            {
                listPanel.Controls.Add(new Label
                {
                    AutoSize = true,
                    ForeColor = TextMuted,
                    Text = this.T("No backups found in save/backups.", "Chưa có bản sao lưu nào trong save/backups."),
                    UseMnemonic = false,
                });
                return;
            }

            foreach (var item in this._backups)
            {
                listPanel.Controls.Add(this.BuildBackupRowControl(item, 594));
            }
        }

        PopulateList();

        var backupBtn = CreateActionButton(this.T("Back up now", "Sao lưu ngay"), GreenAccent, PrimaryBtnFore, GreenAccent, 118, 34);
        backupBtn.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        backupBtn.Location = new Point(20, 404);
        backupBtn.Click += async (_, _) =>
        {
            await this.TriggerBackupNowAsync().ConfigureAwait(true);
            PopulateList();
        };

        var folderBtn = CreateActionButton(this.T("Open backups folder", "Mở thư mục sao lưu"), BgButton, TextLight, BorderLine, 160, 34);
        folderBtn.Location = new Point(146, 404);
        folderBtn.Click += (_, _) =>
        {
            var dir = Path.Combine(this._tray.RootDir, "save", "backups");
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
        };

        var closeBtn = CreateActionButton(this.T("Close", "Đóng"), BgButton, TextLight, BorderLine, 92, 34);
        closeBtn.Location = new Point(548, 404);
        closeBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange([listPanel, backupBtn, folderBtn, closeBtn]);
        dlg.ShowDialog(this);
    }

    private async Task ConfirmAndRestoreBackupAsync(HostBackupEntry backup)
    {
        var origin = await this._tray.GetJsonAsync($"/api/control/backup-origin?file={Uri.EscapeDataString(backup.FileName)}").ConfigureAwait(true);
        var fromOtherFolder = origin is { } origDoc && origDoc.TryGetProperty("fromOtherFolder", out var fo) && fo.ValueKind == JsonValueKind.True;

        var selectedChoice = this.ShowRestoreTargetConfirmationDialog(backup, fromOtherFolder);
        if (selectedChoice is null)
        {
            return;
        }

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
                this.T("Missing realm database", "Thiếu cơ sở dữ liệu cụm"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes,
            this.CurrentLanguage).ConfigureAwait(true);
        await this.RefreshSummaryOnceAsync().ConfigureAwait(true);
        if (res.Cancelled)
        {
            return;
        }

        if (!res.IsSuccess)
        {
            this._tray.SurfaceActionError(res.ErrorMessage);
            return;
        }

        if (res.Body is { } doc && doc.TryGetProperty("message", out var msg))
        {
            MessageBox.Show(this, msg.GetString(), "HNMO", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        else
        {
            MessageBox.Show(this, this.T("Restore request completed.", "Đã thực hiện khôi phục."), "HNMO", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private string? ShowRestoreTargetConfirmationDialog(HostBackupEntry backup, bool fromOtherFolder)
    {
        using var dlg = CreateModalDialog(
            this.T("Confirm restore target", "Xác nhận mục tiêu khôi phục"),
            500,
            fromOtherFolder ? 360 : 270);

        var targetBox = CreateRoundedCard(460, 128, BgCardInner, BorderLine);
        targetBox.Location = new Point(20, 58);
        targetBox.Padding = new Padding(12);

        var dumpPill = CreatePillLabel(
            backup.HasDatabaseDump ? GreenBadgeBg : AmberBadgeBg,
            backup.HasDatabaseDump ? GreenAccent : AmberAccent);
        dumpPill.Text = "●  " + TrayState.FormatBackupDumpBadge(backup.HasDatabaseDump, this.CurrentLanguage);
        SizePill(dumpPill);
        dumpPill.Location = new Point(12, 10);

        var detailsLbl = new Label
        {
            Location = new Point(12, 42),
            Size = new Size(436, 76),
            ForeColor = TextLight,
            Font = new Font("Segoe UI", 9f),
            Text = TrayState.BuildRestoreConfirmationMessage(backup.FileName, backup.CreatedSydney, backup.SizeBytes, backup.HasDatabaseDump, this.CurrentLanguage),
            UseMnemonic = false,
        };
        targetBox.Controls.AddRange([dumpPill, detailsLbl]);
        dlg.Controls.Add(targetBox);

        RadioButton? keepRadio = null;
        RadioButton? takeRadio = null;
        if (fromOtherFolder)
        {
            var idLabel = new Label
            {
                Location = new Point(20, 196),
                Size = new Size(460, 22),
                ForeColor = AmberAccent,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                Text = this.T("This backup comes from another HNMO folder:", "Bản sao lưu này đến từ một thư mục HNMO khác:"),
                UseMnemonic = false,
            };
            keepRadio = new RadioButton
            {
                Location = new Point(24, 222),
                Size = new Size(452, 24),
                ForeColor = TextLight,
                Checked = true,
                Text = this.T("Keep this folder's server identity (data only)", "Giữ danh tính máy chủ hiện tại (chỉ chép dữ liệu)"),
            };
            takeRadio = new RadioButton
            {
                Location = new Point(24, 250),
                Size = new Size(452, 24),
                ForeColor = TextLight,
                Text = this.T("Take the backup's server identity (server moved here)", "Lấy danh tính từ bản sao lưu (chuyển máy chủ sang đây)"),
            };
            dlg.Controls.AddRange([idLabel, keepRadio, takeRadio]);
        }

        var btnY = fromOtherFolder ? 296 : 206;
        var cancelBtn = CreateActionButton(this.T("Cancel", "Hủy"), BgButton, TextLight, BorderLine, 96, 34);
        cancelBtn.Location = new Point(236, btnY);
        cancelBtn.DialogResult = DialogResult.Cancel;

        var confirmBtn = CreateActionButton(this.T("Restore backup", "Khôi phục ngay"), RedBadgeBg, RedAccent, NoticeBorder, 140, 34);
        confirmBtn.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        confirmBtn.Location = new Point(340, btnY);
        confirmBtn.DialogResult = DialogResult.OK;

        dlg.Controls.AddRange([cancelBtn, confirmBtn]);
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

    private async Task ToggleMaintenanceWithConfirmAsync()
    {
        var next = !this._maintenanceMode;
        var msg = next
            ? this.T("Enable maintenance mode? New player logins will be paused.", "Bật chế độ bảo trì? Tạm đóng đăng nhập mới.")
            : this.T("Disable maintenance mode and reopen player logins?", "Kết thúc bảo trì và mở lại đăng nhập mới?");
        if (MessageBox.Show(this, msg, "HNMO", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        await this._tray.PostJsonAsync("/api/control/host-window/maintenance", new { enabled = next }).ConfigureAwait(true);
        await this.RefreshSummaryOnceAsync().ConfigureAwait(true);
    }

    private void ShowInviteFriendsDialog()
    {
        string lanUrl = "—";
        string? tsUrl = null;
        string? inetUrl = null;
        if (this._lastSummary is { } s && s.TryGetProperty("addresses", out var addr))
        {
            lanUrl = addr.TryGetProperty("lanUrl", out var l) ? l.GetString() ?? "—" : "—";
            tsUrl = addr.TryGetProperty("tailscaleUrl", out var t) ? t.GetString() : null;
            inetUrl = addr.TryGetProperty("internetUrl", out var i) ? i.GetString() : null;
        }

        using var dlg = CreateModalDialog(this.T("Invite friends", "Mời bạn bè"), 480, 300);
        var kindLabel = new Label { Location = new Point(20, 56), AutoSize = true, ForeColor = TextMuted, Text = this.T("Connection network", "Loại kết nối"), UseMnemonic = false };
        var combo = new ComboBox { Location = new Point(20, 80), Width = 440, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = BgCardInner, ForeColor = TextLight };
        var choices = new List<(string Label, string Value)>
        {
            (this.T("Same Wi-Fi / LAN", "Cùng mạng LAN"), lanUrl),
        };
        if (!string.IsNullOrWhiteSpace(tsUrl))
        {
            choices.Add((this.T("Tailscale network", "Mạng Tailscale"), tsUrl!));
        }

        if (!string.IsNullOrWhiteSpace(inetUrl))
        {
            choices.Add(("Internet", inetUrl!));
        }

        foreach (var (label, _) in choices)
        {
            combo.Items.Add(label);
        }

        combo.SelectedIndex = 0;

        var addrBox = new TextBox
        {
            Location = new Point(20, 118),
            Width = 440,
            ReadOnly = true,
            BackColor = BgCardInner,
            ForeColor = TextLight,
            BorderStyle = BorderStyle.FixedSingle,
            Text = choices[0].Value,
        };
        combo.SelectedIndexChanged += (_, _) =>
        {
            if (combo.SelectedIndex >= 0 && combo.SelectedIndex < choices.Count)
            {
                addrBox.Text = choices[combo.SelectedIndex].Value;
            }
        };

        var copyBtn = CreateActionButton(this.T("Copy address", "Sao chép địa chỉ"), GreenAccent, PrimaryBtnFore, GreenAccent, 130, 34);
        copyBtn.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        copyBtn.Location = new Point(20, 162);
        copyBtn.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(addrBox.Text) && addrBox.Text != "—")
            {
                Clipboard.SetText(addrBox.Text);
                dlg.Close();
            }
        };

        var testBtn = CreateActionButton(this.T("Test from outside", "Kiểm tra từ bên ngoài"), BgButton, TextLight, BorderLine, 162, 34);
        testBtn.Location = new Point(158, 162);
        var resultLabel = new Label { Location = new Point(20, 206), Size = new Size(440, 78), ForeColor = AmberAccent, UseMnemonic = false };
        testBtn.Click += async (_, _) =>
        {
            var res = await this._tray.PostJsonForResultAsync("/api/control/host-window/test-outside", new { }).ConfigureAwait(true);
            if (res is { } doc)
            {
                var key = this.CurrentLanguage == "vi" ? "vi" : "en";
                resultLabel.Text = doc.TryGetProperty(key, out var m) ? m.GetString() ?? "—" : "—";
            }
        };

        dlg.Controls.AddRange([kindLabel, combo, addrBox, copyBtn, testBtn, resultLabel]);
        dlg.ShowDialog(this);
    }

    private void ShowSystemDetailsDialog()
    {
        using var dlg = CreateModalDialog(this.T("System details & diagnostics", "Chi tiết hệ thống & chẩn đoán"), 500, 360);
        var desktopReady = this._desktopReady ?? false;

        var infoText = new Label
        {
            Location = new Point(20, 56),
            Size = new Size(460, 146),
            ForeColor = TextLight,
            Font = new Font("Segoe UI", 9.5f),
            Text =
                $"• Web game S6: {(this._webGameReady ? this.T("Ready", "Sẵn sàng") : (desktopReady ? this.T("Relay error", "Relay lỗi") : this.T("Not ready", "Chưa sẵn sàng")))}\n" +
                $"• Desktop S6: {(desktopReady ? this.T("Ready", "Sẵn sàng") : this.T("Not ready", "Chưa sẵn sàng"))}\n" +
                $"• PostgreSQL: {(this._databaseUp ? this.T("Healthy", "Bình thường") : this.T("Unavailable", "Không phản hồi"))}\n" +
                $"• {this.T("Free disk", "Ổ đĩa còn trống")}: {(this._freeDiskGb.HasValue ? $"{this._freeDiskGb.Value:F1} GB" : "—")}  ·  RAM: {(this._ramUsedMb.HasValue ? $"{this._ramUsedMb.Value:F1} MB" : "—")}\n" +
                (string.IsNullOrWhiteSpace(this._webGameReason) ? string.Empty : $"\n{this.T("Reason", "Nguyên nhân")}: {this._webGameReason}"),
            UseMnemonic = false,
        };

        var diagOutput = new TextBox
        {
            Location = new Point(20, 210),
            Size = new Size(460, 80),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = BgCardInner,
            ForeColor = TextMuted,
            BorderStyle = BorderStyle.FixedSingle,
            Text = string.Empty,
        };

        var portsBtn = CreateActionButton(this.T("Diagnose ports", "Kiểm tra cổng"), BgButton, TextLight, BorderLine, 136, 34);
        portsBtn.Location = new Point(20, 304);
        portsBtn.Click += async (_, _) =>
        {
            var res = await this._tray.GetJsonAsync("/api/control/ports").ConfigureAwait(true);
            if (res is { } arr && arr.ValueKind == JsonValueKind.Array)
            {
                var lines = new List<string>();
                foreach (var p in arr.EnumerateArray())
                {
                    var svc = p.TryGetProperty("service", out var sv) ? sv.GetString() : "?";
                    var port = p.TryGetProperty("port", out var pt) ? pt.GetInt32() : 0;
                    var listening = p.TryGetProperty("listening", out var ls) && ls.ValueKind == JsonValueKind.True;
                    lines.Add($"{svc} ({port}): {(listening ? "LISTENING" : "closed")}");
                }

                diagOutput.Text = string.Join(Environment.NewLine, lines);
            }
        };

        var logsBtn = CreateActionButton(this.T("View server logs", "Xem nhật ký"), GreenAccent, PrimaryBtnFore, GreenAccent, 136, 34);
        logsBtn.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        logsBtn.Location = new Point(164, 304);
        logsBtn.Click += async (_, _) =>
        {
            dlg.Close();
            await this.ShowLogsDialogAsync().ConfigureAwait(true);
        };

        var closeBtn = CreateActionButton(this.T("Close", "Đóng"), BgButton, TextLight, BorderLine, 92, 34);
        closeBtn.Location = new Point(388, 304);
        closeBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange([infoText, diagOutput, portsBtn, logsBtn, closeBtn]);
        dlg.ShowDialog(this);
    }

    private async Task ShowLogsDialogAsync()
    {
        using var dlg = CreateModalDialog(this.T("Server logs", "Nhật ký máy chủ"), 680, 480);
        var fileSelect = new ComboBox
        {
            Location = new Point(20, 58),
            Width = 220,
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = BgCardInner,
            ForeColor = TextLight,
        };
        fileSelect.Items.AddRange(["all", "launcher.log", "server.log", "database.log"]);
        fileSelect.SelectedIndex = 0;

        var searchBox = new TextBox
        {
            Location = new Point(248, 58),
            Width = 220,
            BackColor = BgCardInner,
            ForeColor = TextLight,
            PlaceholderText = this.T("Filter lines…", "Lọc dòng nhật ký…"),
        };

        var logBox = new TextBox
        {
            Location = new Point(20, 96),
            Size = new Size(640, 314),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Font = new Font("Consolas", 9f),
            BackColor = BgCardInner,
            ForeColor = TextLight,
            BorderStyle = BorderStyle.FixedSingle,
        };

        async Task LoadAsync()
        {
            var file = fileSelect.SelectedItem?.ToString() ?? "all";
            var q = searchBox.Text.Trim();
            var res = await this._tray.GetJsonAsync($"/api/control/logs?file={Uri.EscapeDataString(file)}&q={Uri.EscapeDataString(q)}&lines=200").ConfigureAwait(true);
            if (res is { } doc)
            {
                if (doc.TryGetProperty("files", out var filesEl) && filesEl.ValueKind == JsonValueKind.Array && fileSelect.Items.Count <= 4)
                {
                    var current = fileSelect.SelectedItem?.ToString() ?? "all";
                    fileSelect.Items.Clear();
                    fileSelect.Items.Add("all");
                    foreach (var f in filesEl.EnumerateArray())
                    {
                        var fn = f.TryGetProperty("fileName", out var fName) ? fName.GetString() : null;
                        if (!string.IsNullOrWhiteSpace(fn))
                        {
                            fileSelect.Items.Add(fn!);
                        }
                    }

                    fileSelect.SelectedItem = fileSelect.Items.Contains(current) ? current : "all";
                }

                if (doc.TryGetProperty("lines", out var linesEl) && linesEl.ValueKind == JsonValueKind.Array)
                {
                    logBox.Text = string.Join(Environment.NewLine, linesEl.EnumerateArray().Select(x => x.GetString() ?? string.Empty));
                }
            }
            else
            {
                var fallback = Path.Combine(this._tray.RootDir, "save", "logs", "launcher.log");
                logBox.Text = File.Exists(fallback)
                    ? string.Join(Environment.NewLine, File.ReadLines(fallback).TakeLast(120))
                    : this.T("No logs available yet.", "Chưa có nhật ký.");
            }
        }

        var refreshBtn = CreateActionButton(this.T("Refresh", "Làm mới"), BgButton, TextLight, BorderLine, 92, 30);
        refreshBtn.Location = new Point(476, 56);
        refreshBtn.Click += async (_, _) => await LoadAsync().ConfigureAwait(true);

        var downloadBtn = CreateActionButton(this.T("Download log", "Tải log"), GreenAccent, PrimaryBtnFore, GreenAccent, 120, 34);
        downloadBtn.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        downloadBtn.Location = new Point(20, 424);
        downloadBtn.Click += async (_, _) =>
        {
            var selected = fileSelect.SelectedItem?.ToString();
            var targetFile = string.IsNullOrWhiteSpace(selected) || selected == "all" ? "launcher.log" : selected;
            using var sfd = new SaveFileDialog { FileName = targetFile, Filter = "Log files (*.log;*.gz)|*.log;*.gz|All files (*.*)|*.*" };
            if (sfd.ShowDialog(dlg) == DialogResult.OK)
            {
                var ok = await this._tray.DownloadFileAsync($"/api/control/logs/download?file={Uri.EscapeDataString(targetFile)}", sfd.FileName).ConfigureAwait(true);
                MessageBox.Show(dlg, ok ? this.T("Log downloaded.", "Đã tải file nhật ký.") : this.T("Could not download log.", "Không thể tải file nhật ký."), "HNMO");
            }
        };

        var closeBtn = CreateActionButton(this.T("Close", "Đóng"), BgButton, TextLight, BorderLine, 92, 34);
        closeBtn.Location = new Point(568, 424);
        closeBtn.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange([fileSelect, searchBox, refreshBtn, logBox, downloadBtn, closeBtn]);
        await LoadAsync().ConfigureAwait(true);
        dlg.ShowDialog(this);
    }

    private void ShowPlayersDialog()
    {
        using var dlg = CreateModalDialog(this.T("Online players", "Người chơi online"), 640, 420);
        var searchBox = new TextBox
        {
            Location = new Point(20, 58),
            Width = 440,
            BackColor = BgCardInner,
            ForeColor = TextLight,
            PlaceholderText = this.T("Search player…", "Tìm người chơi…"),
        };
        var msgAllBtn = CreateActionButton(this.T("Message all", "Nhắn tất cả"), GreenAccent, PrimaryBtnFore, GreenAccent, 130, 30);
        msgAllBtn.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
        msgAllBtn.Location = new Point(470, 56);
        msgAllBtn.Click += async (_, _) =>
        {
            var text = PromptText(this.T("Message all online players", "Nhắn cho tất cả người chơi"), string.Empty);
            if (!string.IsNullOrWhiteSpace(text))
            {
                await this._tray.PostJsonAsync("/api/control/host-window/message", new { message = TrayState.TruncateNotice(text) }).ConfigureAwait(true);
            }
        };

        var list = new FlowLayoutPanel
        {
            Location = new Point(20, 96),
            Size = new Size(600, 304),
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
        };

        void Populate()
        {
            list.Controls.Clear();
            var filter = searchBox.Text.Trim();
            foreach (var (name, season, map) in this._players)
            {
                if (filter.Length > 0 && !name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var row = new Panel { Width = 574, Height = 42, BackColor = BgCardInner, Margin = new Padding(0, 0, 0, 6), Padding = new Padding(10, 6, 10, 6) };
                var info = new Label { Location = new Point(10, 11), Size = new Size(340, 20), ForeColor = TextLight, Text = $"{name}  ·  {season.ToUpperInvariant()}  ·  {map}", UseMnemonic = false };
                var msgBtn = CreateActionButton(this.T("Message", "Nhắn"), BgButton, TextLight, BorderLine, 92, 30);
                msgBtn.Location = new Point(366, 6);
                msgBtn.Click += async (_, _) =>
                {
                    var txt = PromptText(this.T($"Message {name}", $"Nhắn cho {name}"), string.Empty);
                    if (!string.IsNullOrWhiteSpace(txt))
                    {
                        await this._tray.PostJsonAsync("/api/control/host-window/message", new { season, playerName = name, message = TrayState.TruncateNotice(txt) }).ConfigureAwait(true);
                    }
                };
                var kickBtn = CreateActionButton("✕ " + this.T("Kick", "Kick"), RedBadgeBg, RedAccent, NoticeBorder, 92, 30);
                kickBtn.Location = new Point(466, 6);
                kickBtn.Click += async (_, _) =>
                {
                    if (MessageBox.Show(dlg, this.T($"Kick {name}?", $"Kick {name}?"), "HNMO", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    {
                        await this._tray.PostJsonAsync("/api/control/host-window/kick", new { season, playerName = name }).ConfigureAwait(true);
                    }
                };
                row.Controls.AddRange([info, msgBtn, kickBtn]);
                list.Controls.Add(row);
            }

            if (list.Controls.Count == 0)
            {
                list.Controls.Add(new Label { AutoSize = true, ForeColor = TextMuted, Text = this.T("No players online.", "Không có người chơi trực tuyến."), UseMnemonic = false });
            }
        }

        searchBox.TextChanged += (_, _) => Populate();
        Populate();

        dlg.Controls.AddRange([searchBox, msgAllBtn, list]);
        dlg.ShowDialog(this);
    }

    private void ShowSettingsDialog()
    {
        using var dlg = CreateModalDialog(this.T("Host Settings", "Cài đặt máy chủ"), 460, 392);
        var openGame = new CheckBox { Location = new Point(20, 60), AutoSize = true, ForeColor = TextLight, Text = this.T("Open game when HNMO starts", "Mở game khi HNMO khởi động"), Checked = this._tray.Settings.OpenGameOnStart };
        var keepRunning = new CheckBox { Location = new Point(20, 90), AutoSize = true, ForeColor = TextLight, Text = this.T("Keep running when window closes", "Tiếp tục chạy khi đóng cửa sổ này"), Checked = this._tray.Settings.KeepRunningOnClose };
        var alertRealm = new CheckBox { Location = new Point(20, 120), AutoSize = true, ForeColor = TextLight, Text = this.T("Alert: realm stopped or restarted", "Thông báo: cụm máy chủ dừng/khởi động lại"), Checked = this._tray.Settings.AlertRealmStoppedOrRestarted };
        var alertBackup = new CheckBox { Location = new Point(20, 150), AutoSize = true, ForeColor = TextLight, Text = this.T("Alert: backup failed", "Thông báo: sao lưu thất bại"), Checked = this._tray.Settings.AlertBackupFailed };
        var alertDisk = new CheckBox { Location = new Point(20, 180), AutoSize = true, ForeColor = TextLight, Text = this.T("Alert: disk low", "Thông báo: ổ đĩa sắp đầy"), Checked = this._tray.Settings.AlertDiskLow };

        var langLabel = new Label { Location = new Point(20, 218), AutoSize = true, ForeColor = TextMuted, Text = this.T("Language", "Ngôn ngữ"), UseMnemonic = false };
        var langCombo = new ComboBox { Location = new Point(120, 214), Width = 180, DropDownStyle = ComboBoxStyle.DropDownList, BackColor = BgCardInner, ForeColor = TextLight };
        langCombo.Items.AddRange(["English (en)", "Tiếng Việt (vi)"]);
        langCombo.SelectedIndex = this.CurrentLanguage == "vi" ? 1 : 0;

        var hubStatusModal = new Label
        {
            Location = new Point(20, 260),
            Size = new Size(236, 28),
            ForeColor = TextMuted,
            Text = this._hubLinkStatusLabel.Text,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
            UseMnemonic = false,
        };
        var hubModalBtn = CreateActionButton(
            this._hubLinked ? this._hubUnlinkBtn.Text : this._hubLinkBtn.Text,
            this._hubLinked ? BgButton : GreenAccent,
            this._hubLinked ? TextLight : PrimaryBtnFore,
            this._hubLinked ? BorderLine : GreenAccent,
            168,
            32);
        hubModalBtn.Location = new Point(264, 256);
        hubModalBtn.Click += async (_, _) =>
        {
            if (this._hubLinked)
            {
                await this.UnlinkHubAsync().ConfigureAwait(true);
                hubStatusModal.Text = this._hubLinkStatusLabel.Text;
                hubModalBtn.Text = this._hubLinkBtn.Text;
            }
            else
            {
                this._tray.OpenAdminLoginPage();
            }
        };

        var saveBtn = CreateActionButton(this.T("Save", "Lưu"), GreenAccent, PrimaryBtnFore, GreenAccent, 96, 34);
        saveBtn.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        saveBtn.Location = new Point(344, 334);
        saveBtn.Click += (_, _) =>
        {
            this._tray.Settings.OpenGameOnStart = openGame.Checked;
            this._tray.Settings.KeepRunningOnClose = keepRunning.Checked;
            this._tray.Settings.AlertRealmStoppedOrRestarted = alertRealm.Checked;
            this._tray.Settings.AlertBackupFailed = alertBackup.Checked;
            this._tray.Settings.AlertDiskLow = alertDisk.Checked;
            this.SetLanguage(langCombo.SelectedIndex == 1 ? "vi" : "en");
            dlg.Close();
        };

        dlg.Controls.AddRange([openGame, keepRunning, alertRealm, alertBackup, alertDisk, langLabel, langCombo, hubStatusModal, hubModalBtn, saveBtn]);
        dlg.ShowDialog(this);
    }

    private async Task RefreshSummaryOnceAsync()
    {
        var summary = await this._tray.GetJsonAsync("/api/control/host-window/summary").ConfigureAwait(true);
        if (summary is { } s)
        {
            this.ApplySummary(s);
        }
    }

    private void OpenSaveFolder()
    {
        var saveDir = Path.Combine(this._tray.RootDir, "save");
        if (Directory.Exists(saveDir))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", saveDir) { UseShellExecute = true });
        }
    }

    private async Task UnlinkHubAsync()
    {
        this._hubUnlinkBtn.Enabled = false;
        try
        {
            _ = await this._tray.PostJsonForResultAsync("/api/control/hub-link/unlink", new { }).ConfigureAwait(true);
            this.ApplyHubLinkStatus(false, null);
        }
        finally
        {
            if (!this.IsDisposed)
            {
                this._hubUnlinkBtn.Enabled = true;
            }
        }
    }

    private static (Panel Card, Label Title, Label Value, Label Subtitle) BuildKpiCard(string title, string value, string subtitle)
    {
        var card = CreateRoundedCard(0, 116, BgCard, BorderLine);
        card.Dock = DockStyle.Fill;
        card.Padding = new Padding(14, 10, 14, 10);
        var titleLbl = new Label { Dock = DockStyle.Top, Height = 22, Font = new Font("Segoe UI", 9f, FontStyle.Bold), ForeColor = TextMuted, Text = title, AutoEllipsis = true, UseMnemonic = false };
        var valLbl = new Label { Dock = DockStyle.Top, Height = 38, Font = new Font("Segoe UI", 20f, FontStyle.Bold), ForeColor = TextLight, Text = value, UseMnemonic = false };
        var subLbl = new Label { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 8.5f), ForeColor = TextMuted, Text = subtitle, AutoEllipsis = true, UseMnemonic = false };
        card.Controls.Add(subLbl);
        card.Controls.Add(valLbl);
        card.Controls.Add(titleLbl);
        return (card, titleLbl, valLbl, subLbl);
    }

    private static Form CreateModalDialog(string title, int width, int height)
    {
        var dlg = new Form
        {
            Text = title,
            AutoScaleDimensions = new SizeF(96F, 96F),
            AutoScaleMode = AutoScaleMode.Dpi,
            AutoScroll = true,
            Size = new Size(width, height),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            BackColor = BgCard,
            ForeColor = TextLight,
            Font = new Font("Segoe UI", 9.5f),
        };
        dlg.Load += (_, _) =>
        {
            var wa = Screen.FromControl(dlg).WorkingArea;
            if (wa.Width > 0 && wa.Height > 0 && (dlg.Width > wa.Width || dlg.Height > wa.Height))
            {
                dlg.Size = new Size(Math.Min(dlg.Width, wa.Width), Math.Min(dlg.Height, wa.Height));
            }
        };
        var heading = new Label
        {
            Location = new Point(20, 16),
            Size = new Size(width - 40, 30),
            Font = new Font("Segoe UI", 13.5f, FontStyle.Bold),
            ForeColor = TextLight,
            Text = title,
            UseMnemonic = false,
        };
        dlg.Controls.Add(heading);
        return dlg;
    }

    private static Button CreateActionButton(string text, Color back, Color fore, Color border, int minWidth, int height)
    {
        var btn = new Button
        {
            Text = text,
            AutoSize = true,
            MinimumSize = new Size(minWidth, height),
            Height = height,
            BackColor = back,
            ForeColor = fore,
            FlatStyle = FlatStyle.Flat,
            Padding = new Padding(10, 0, 10, 0),
            UseMnemonic = false,
        };
        btn.FlatAppearance.BorderColor = border;
        btn.FlatAppearance.BorderSize = 1;
        return btn;
    }

    private static Label CreatePillLabel(Color back, Color fore)
    {
        var lbl = new Label
        {
            AutoSize = false,
            Size = new Size(136, 24),
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            BackColor = back,
            ForeColor = fore,
            UseMnemonic = false,
        };
        lbl.Resize += (_, _) => ApplyRoundedRegion(lbl, 11);
        return lbl;
    }

    private static void SetPill(Label lbl, string text, Color back, Color fore)
    {
        lbl.BackColor = back;
        lbl.ForeColor = fore;
        lbl.Text = "●  " + text;
        SizePill(lbl);
    }

    private static void SizePill(Label lbl)
    {
        var measured = TextRenderer.MeasureText(lbl.Text, lbl.Font);
        lbl.Size = new Size(Math.Max(92, measured.Width + 20), 24);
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

    private static Panel CreateRoundedCard(int width, int height, Color fill, Color border)
    {
        var card = new BufferedPanel
        {
            Size = new Size(width, height),
            BackColor = Color.Transparent,
        };
        card.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, Math.Max(1, card.Width - 1), Math.Max(1, card.Height - 1));
            using var path = CreateRoundedRectPath(rect, 12);
            using var fillBrush = new SolidBrush(fill);
            e.Graphics.FillPath(fillBrush, path);
            using var pen = new Pen(border, 1f);
            e.Graphics.DrawPath(pen, path);
        };
        return card;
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

    private static string? PromptText(string title, string initial)
    {
        using var dlg = CreateModalDialog(title, 420, 160);
        var tb = new TextBox { Left = 20, Top = 56, Width = 380, BackColor = BgCardInner, ForeColor = TextLight, Text = initial };
        var cancel = CreateActionButton("Cancel", BgButton, TextLight, BorderLine, 84, 32);
        cancel.Location = new Point(222, 98);
        cancel.DialogResult = DialogResult.Cancel;
        var ok = CreateActionButton("OK", GreenAccent, PrimaryBtnFore, GreenAccent, 84, 32);
        ok.Location = new Point(316, 98);
        ok.DialogResult = DialogResult.OK;
        dlg.Controls.AddRange([tb, cancel, ok]);
        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;
        return dlg.ShowDialog() == DialogResult.OK ? tb.Text : null;
    }

    private sealed class BufferedPanel : Panel
    {
        public BufferedPanel() => this.DoubleBuffered = true;
    }

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable()) { }
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        public override Color MenuItemSelected => BgButton;
        public override Color MenuItemBorder => BorderLine;
        public override Color MenuBorder => BorderLine;
        public override Color ToolStripDropDownBackground => BgCard;
        public override Color ImageMarginGradientBegin => BgCard;
        public override Color ImageMarginGradientMiddle => BgCard;
        public override Color ImageMarginGradientEnd => BgCard;
        public override Color SeparatorDark => BorderLine;
        public override Color SeparatorLight => BorderLine;
    }
}

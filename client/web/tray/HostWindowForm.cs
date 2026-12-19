// <copyright file="HostWindowForm.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tray;

using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows.Forms;

/// <summary>
/// R3 Host Window (mock-up v3): single control window with top status bar and 6 sections
/// (Overview, Players, Seasons, Connection, Events, Settings).
/// </summary>
internal sealed class HostWindowForm : Form
{
    private readonly TrayAppContext _tray;
    private readonly Panel _dotPanel;
    private readonly Label _statusBadgeLabel;
    private readonly Label _serverTitleLabel;
    private readonly Label _metaLabel;
    private readonly Button _adminBtn;
    private readonly Button _webGameBtn;
    private readonly Panel _navPanel;
    private readonly Panel _contentPanel;
    private readonly Label _developerCreditLabel;
    private readonly Button[] _navButtons = new Button[6];
    private readonly Panel[] _sections = new Panel[6];
    private readonly System.Windows.Forms.Timer _clockTimer;
    private readonly List<string> _recentLog = [];
    private TrayStatus _currentStatus = TrayStatus.Starting;
    private int _activeSection;
    private Color _dotColor = Color.FromArgb(241, 196, 15);
    private JsonElement? _lastSummary;
    private string _lastVersion = "—";
    private int? _lastUptime;
    private string? _lastServerTime;
    private string? _lastTimeZone;

    // Overview controls
    private Label _kpiOnline = null!;
    private Label _kpiPeak = null!;
    private Label _kpiNew = null!;
    private FlowLayoutPanel _overviewRealmsPanel = null!;
    private Label _overviewEventsLabel = null!;

    // Players controls
    private TextBox _playerSearchBox = null!;
    private Panel _playersChartPanel = null!;
    private FlowLayoutPanel _playersListPanel = null!;
    private readonly int[] _hourlySamples = new int[24];

    // Seasons controls
    private FlowLayoutPanel _seasonsCardsPanel = null!;
    private CheckBox _maintenanceCheck = null!;
    private CheckBox _weekendBoostCheck = null!;
    private Label _ratesLabel = null!;
    private Label _countdownStatusLabel = null!;

    // Connection controls
    private Label _lanUrlLabel = null!;
    private Label _internetUrlLabel = null!;
    private Label _tailscaleUrlLabel = null!;
    private Label _outsideTestLabel = null!;
    private Label _healthLabel = null!;

    // Events controls
    private Label _eventsListLabel = null!;

    // Settings controls
    private CheckBox _startWithWindowsCheck = null!;
    private CheckBox _openGameOnStartCheck = null!;
    private CheckBox _keepRunningCheck = null!;
    private CheckBox _alertRealmCheck = null!;
    private CheckBox _alertBackupCheck = null!;
    private CheckBox _alertDiskCheck = null!;
    private CheckBox _alertUpdateCheck = null!;
    private ComboBox _langCombo = null!;
    private Label _hubLinkStatusLabel = null!;
    private Button _hubLinkBtn = null!;
    private Button _hubUnlinkBtn = null!;

    public HostWindowForm(TrayAppContext tray)
    {
        this._tray = tray;
        this.Text = "HNMO";
        this.MinimumSize = new Size(960, 620);
        this.Size = new Size(1080, 680);
        this.StartPosition = FormStartPosition.CenterScreen;
        this.BackColor = Color.FromArgb(15, 23, 42);
        this.ForeColor = Color.FromArgb(226, 232, 240);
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

        // Top bar (always visible)
        var topBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 72,
            BackColor = Color.FromArgb(22, 32, 50),
            Padding = new Padding(16, 10, 16, 10),
        };
        this._dotPanel = new Panel { Location = new Point(16, 18), Size = new Size(14, 14) };
        this._dotPanel.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var b = new SolidBrush(this._dotColor);
            e.Graphics.FillEllipse(b, 1, 1, 12, 12);
        };
        this._serverTitleLabel = new Label
        {
            Location = new Point(38, 10),
            Size = new Size(240, 26),
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            ForeColor = Color.White,
            Text = "HNMO",
            UseMnemonic = false,
        };
        this._statusBadgeLabel = new Label
        {
            Location = new Point(284, 11),
            Size = new Size(164, 24),
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            BackColor = Color.FromArgb(120, 53, 15),
            ForeColor = Color.FromArgb(253, 230, 138),
            Text = TrayState.StatusBadgeText(TrayStatus.Starting, this._tray.Settings.Language),
            UseMnemonic = false,
        };
        ApplyRoundedRegion(this._statusBadgeLabel, 11);
        this._metaLabel = new Label
        {
            Location = new Point(38, 40),
            Size = new Size(540, 22),
            ForeColor = Color.FromArgb(148, 163, 184),
            Text = this.FormatMetaText(),
            UseMnemonic = false,
        };
        this._clockTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        this._clockTimer.Tick += (_, _) => this._metaLabel.Text = this.FormatMetaText();
        this._clockTimer.Start();

        var topActions = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Padding = new Padding(0, 8, 0, 0),
        };
        this._webGameBtn = new Button
        {
            Text = "▶  " + this.T("Web game", "Web game"),
            AutoSize = true,
            MinimumSize = new Size(134, 34),
            Padding = new Padding(10, 0, 10, 0),
            BackColor = Color.FromArgb(51, 65, 85),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(10, 0, 0, 0),
        };
        this._webGameBtn.FlatAppearance.BorderSize = 0;
        this._webGameBtn.Resize += (_, _) => ApplyRoundedRegion(this._webGameBtn, 8);
        ApplyRoundedRegion(this._webGameBtn, 8);
        this._webGameBtn.Click += (_, _) => this._tray.OpenGame();

        this._adminBtn = new Button
        {
            Text = "⚙  " + this.T("Admin panel", "Admin panel"),
            AutoSize = true,
            MinimumSize = new Size(150, 34),
            Padding = new Padding(10, 0, 10, 0),
            BackColor = Color.FromArgb(37, 99, 235),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(0),
        };
        this._adminBtn.FlatAppearance.BorderSize = 0;
        this._adminBtn.Resize += (_, _) => ApplyRoundedRegion(this._adminBtn, 8);
        ApplyRoundedRegion(this._adminBtn, 8);
        this._adminBtn.Click += (_, _) => this._tray.OpenAdminPanel();

        topActions.Controls.AddRange([this._webGameBtn, this._adminBtn]);
        topBar.Controls.AddRange([this._dotPanel, this._serverTitleLabel, this._statusBadgeLabel, this._metaLabel, topActions]);

        // Left navigation menu
        this._navPanel = new Panel
        {
            Dock = DockStyle.Left,
            Width = 200,
            BackColor = Color.FromArgb(17, 24, 39),
            Padding = new Padding(10, 14, 10, 14),
        };
        string[] navTitles =
        [
            "◉  " + this.T("Overview", "Tổng quan"),
            "☺  " + this.T("Players", "Người chơi"),
            "✦  " + this.T("Seasons", "Các Season"),
            "⇄  " + this.T("Connection", "Kết nối"),
            "◷  " + this.T("Events", "Sự kiện"),
            "⚙  " + this.T("Settings", "Cài đặt"),
        ];
        for (var i = 0; i < 6; i++)
        {
            var idx = i;
            var btn = new Button
            {
                Text = navTitles[i],
                Dock = DockStyle.Top,
                Height = 42,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(12, 0, 0, 0),
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.FromArgb(203, 213, 225),
                BackColor = Color.Transparent,
                Margin = new Padding(0, 0, 0, 4),
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.Resize += (_, _) => ApplyRoundedRegion(btn, 8);
            btn.Click += (_, _) => this.SelectSection(idx);
            this._navButtons[i] = btn;
        }

        for (var i = 5; i >= 0; i--)
        {
            this._navPanel.Controls.Add(this._navButtons[i]);
        }

        this._contentPanel = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(18),
            AutoScroll = true,
        };

        this._sections[0] = this.BuildOverviewSection();
        this._sections[1] = this.BuildPlayersSection();
        this._sections[2] = this.BuildSeasonsSection();
        this._sections[3] = this.BuildConnectionSection();
        this._sections[4] = this.BuildEventsSection();
        this._sections[5] = this.BuildSettingsSection();
        foreach (var sec in this._sections)
        {
            sec.Dock = DockStyle.Fill;
            sec.Visible = false;
            this._contentPanel.Controls.Add(sec);
        }

        this.Controls.Add(this._contentPanel);
        this.Controls.Add(this._navPanel);

        var footerBar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 28,
            BackColor = Color.FromArgb(17, 24, 39),
            Padding = new Padding(16, 4, 16, 4),
        };
        this._developerCreditLabel = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = Color.FromArgb(148, 163, 184),
            Font = new Font("Segoe UI", 8.5f),
            TextAlign = ContentAlignment.MiddleCenter,
            Text = TrayState.DeveloperCreditText(this._tray.Settings.Language),
            UseMnemonic = false,
        };
        footerBar.Controls.Add(this._developerCreditLabel);

        this.Controls.Add(footerBar);
        this.Controls.Add(topBar);
        this.SelectSection(0);
    }

    private string T(string en, string vi) => TrayState.L(en, vi, this._tray.Settings.Language);

    public void SelectSection(int index)
    {
        this._activeSection = index;
        for (var i = 0; i < 6; i++)
        {
            this._sections[i].Visible = i == index;
            this._navButtons[i].BackColor = i == index ? Color.FromArgb(37, 99, 235) : Color.Transparent;
            this._navButtons[i].ForeColor = i == index ? Color.White : Color.FromArgb(203, 213, 225);
        }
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

        (this._dotColor, var badgeBack, var badgeFore) = status switch
        {
            TrayStatus.Ready => (Color.FromArgb(34, 197, 94), Color.FromArgb(20, 83, 45), Color.FromArgb(134, 239, 172)),
            TrayStatus.Starting or TrayStatus.Stopping => (Color.FromArgb(245, 158, 11), Color.FromArgb(120, 53, 15), Color.FromArgb(253, 230, 138)),
            TrayStatus.Error => (Color.FromArgb(239, 68, 68), Color.FromArgb(127, 29, 29), Color.FromArgb(252, 165, 165)),
            _ => (Color.FromArgb(148, 163, 184), Color.FromArgb(51, 65, 85), Color.FromArgb(203, 213, 225)),
        };
        this._statusBadgeLabel.BackColor = badgeBack;
        this._statusBadgeLabel.ForeColor = badgeFore;
        this._statusBadgeLabel.Text = TrayState.StatusBadgeText(status, this._tray.Settings.Language);
        this._dotPanel.Invalidate();
    }

    private string FormatMetaText() =>
        $"v{TrayState.FormatOrDash(this._lastVersion)}  ·  {this.T("Uptime", "Hoạt động")}: {TrayState.FormatDuration(this._lastUptime)}  ·  {TrayState.FormatOrDash(this._lastServerTime)} ({TrayState.FormatOrDash(this._lastTimeZone)})  ·  ◷ {DateTime.Now:HH:mm:ss}";

    private void PushRecent(string message)
    {
        this._recentLog.Insert(0, TrayState.FormatRecentEntry(DateTime.Now, message));
        if (this._recentLog.Count > 6)
        {
            this._recentLog.RemoveRange(6, this._recentLog.Count - 6);
        }

        if (this._overviewEventsLabel is not null)
        {
            this._overviewEventsLabel.Text = string.Join(Environment.NewLine, this._recentLog.Take(4));
        }
    }

    public void ApplySummary(JsonElement summary)
    {
        this._lastSummary = summary.Clone();
        var gameName = summary.TryGetProperty("gameName", out var gn) ? gn.GetString() : "HNMO";
        var version = summary.TryGetProperty("version", out var v) ? v.GetString() : "—";
        this._serverTitleLabel.Text = string.IsNullOrWhiteSpace(gameName) ? "HNMO" : gameName;

        var totalOnline = 0;
        var hasOnline = false;
        int? uptime = null;
        string? serverTime = null;
        string? timeZone = null;
        var allPlayers = new List<(string Name, string Season, string Map)>();
        var maint = false;
        var boost = false;

        if (summary.TryGetProperty("snapshots", out var snaps) && snaps.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in snaps.EnumerateArray())
            {
                if (s.TryGetProperty("onlineCount", out var oc) && oc.TryGetInt32(out var cnt))
                {
                    totalOnline += cnt;
                    hasOnline = true;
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
                        allPlayers.Add((pName, pSeason, pMap));
                    }
                }
            }
        }

        this._lastVersion = version ?? "—";
        this._lastUptime = uptime;
        this._lastServerTime = serverTime;
        this._lastTimeZone = timeZone;
        this._metaLabel.Text = this.FormatMetaText();
        this._kpiOnline.Text = hasOnline ? totalOnline.ToString() : "—";
        this._kpiPeak.Text = summary.TryGetProperty("peakToday", out var pkEl) && pkEl.TryGetInt32(out var pk) ? pk.ToString() : totalOnline.ToString();
        this._kpiNew.Text = summary.TryGetProperty("newToday", out var nwEl) && nwEl.TryGetInt32(out var nw) ? nw.ToString() : "0";

        var hour = DateTime.Now.Hour;
        if (hasOnline && totalOnline > this._hourlySamples[hour])
        {
            this._hourlySamples[hour] = totalOnline;
            this._playersChartPanel.Invalidate();
        }

        // Realms status
        if (summary.TryGetProperty("realmStatuses", out var realms) && realms.ValueKind == JsonValueKind.Array)
        {
            this._overviewRealmsPanel.Controls.Clear();
            this._seasonsCardsPanel.Controls.Clear();
            foreach (var r in realms.EnumerateArray())
            {
                var season = r.TryGetProperty("season", out var sEl) ? sEl.GetString() ?? string.Empty : string.Empty;
                var name = r.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? season : season;
                var state = r.TryGetProperty("state", out var stEl) ? stEl.GetString() ?? "off" : "off";
                var elapsed = r.TryGetProperty("elapsedSeconds", out var elEl) && elEl.ValueKind == JsonValueKind.Number ? (int?)elEl.GetInt32() : null;
                var stateDisplay = TrayState.RealmStateLabel(state, elapsed, this._tray.Settings.Language);
                this._overviewRealmsPanel.Controls.Add(this.BuildOverviewRealmChip(season, name, state, stateDisplay));
                this._seasonsCardsPanel.Controls.Add(this.BuildSeasonCard(season, name, state, stateDisplay));
            }
        }

        if (summary.TryGetProperty("recentEvents", out var recEl) && recEl.ValueKind == JsonValueKind.Array)
        {
            var recLines = new List<string>();
            foreach (var ev in recEl.EnumerateArray().Take(4))
            {
                var ts = ev.TryGetProperty("time", out var tEl) ? tEl.GetString() : null;
                var msg = ev.TryGetProperty("message", out var mEl) ? mEl.GetString() : ev.ToString();
                if (!string.IsNullOrWhiteSpace(msg))
                {
                    recLines.Add(string.IsNullOrWhiteSpace(ts) ? msg! : $"[{ts}] {msg}");
                }
            }

            if (recLines.Count > 0)
            {
                this._overviewEventsLabel.Text = string.Join(Environment.NewLine, recLines);
            }
        }

        // Players list
        var filter = this._playerSearchBox.Text.Trim();
        this._playersListPanel.Controls.Clear();
        foreach (var (pName, pSeason, pMap) in allPlayers)
        {
            if (filter.Length > 0 && !pName.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            this._playersListPanel.Controls.Add(this.BuildPlayerRow(pName, pSeason, pMap));
        }

        if (this._playersListPanel.Controls.Count == 0)
        {
            this._playersListPanel.Controls.Add(new Label
            {
                Text = this.T("No players online.", "Không có người chơi trực tuyến."),
                AutoSize = true,
                ForeColor = Color.FromArgb(148, 163, 184),
                Padding = new Padding(4),
            });
        }

        this._maintenanceCheck.Checked = maint;
        this._weekendBoostCheck.Checked = boost;

        if (summary.TryGetProperty("scheduledRestart", out var sr) && sr.TryGetProperty("active", out var act) && act.ValueKind == JsonValueKind.True)
        {
            var rem = sr.TryGetProperty("remainingSeconds", out var remEl) && remEl.ValueKind == JsonValueKind.Number ? remEl.GetInt32() : 0;
            this._countdownStatusLabel.Text = $"{this.T("Restart scheduled in", "Hẹn khởi động lại sau")} {TrayState.FormatDuration(rem)}";
        }
        else
        {
            this._countdownStatusLabel.Text = string.Empty;
        }

        // Connection addresses & health
        if (summary.TryGetProperty("addresses", out var addr))
        {
            this._lanUrlLabel.Text = TrayState.FormatOrDash(addr.TryGetProperty("lanUrl", out var lan) ? lan.GetString() : null);
            this._internetUrlLabel.Text = TrayState.FormatOrDash(addr.TryGetProperty("internetUrl", out var inet) ? inet.GetString() : null);
            this._tailscaleUrlLabel.Text = TrayState.FormatOrDash(addr.TryGetProperty("tailscaleUrl", out var ts) ? ts.GetString() : null);
        }

        var dbOk = summary.TryGetProperty("database", out var dbEl) && dbEl.ValueKind == JsonValueKind.True;
        var webOk = summary.TryGetProperty("webGame", out var wEl) && wEl.ValueKind == JsonValueKind.True;
        var ramMb = summary.TryGetProperty("ramUsedMb", out var rEl) ? rEl.GetDouble().ToString("F1") + " MB" : "—";
        var freeGb = summary.TryGetProperty("disk", out var dEl) && dEl.TryGetProperty("freeDriveBytes", out var fEl)
            ? (fEl.GetInt64() / (1024.0 * 1024.0 * 1024.0)).ToString("F1") + " GB"
            : "—";
        this._healthLabel.Text = $"{this.T("Database", "Cơ sở dữ liệu")}: {(dbOk ? "OK" : "—")}  ·  {this.T("Web game", "Web game")}: {(webOk ? "OK" : "—")}  ·  RAM: {ramMb}  ·  {this.T("Disk free", "Ổ đĩa trống")}: {freeGb}  ·  {this.T("Errors (24h)", "Lỗi (24h)")}: —";
    }

    private Panel BuildOverviewSection()
    {
        var panel = new Panel { AutoScroll = true };
        var kpiRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 116, FlowDirection = FlowDirection.LeftToRight };
        (var c1, this._kpiOnline) = this.BuildKpiCard(this.T("Online now", "Đang online"), this.T("Live across realms", "Trực tuyến các cụm"), Color.FromArgb(56, 189, 248));
        (var c2, this._kpiPeak) = this.BuildKpiCard(this.T("Peak today", "Cao nhất hôm nay"), this.T("24h high", "Đỉnh 24 giờ"), Color.FromArgb(245, 158, 11));
        (var c3, this._kpiNew) = this.BuildKpiCard(this.T("New today", "Mới hôm nay"), this.T("Registrations", "Đăng ký mới"), Color.FromArgb(34, 197, 94));
        kpiRow.Controls.AddRange([c1, c2, c3]);

        var realmsCard = CreateRoundedCard(0, 134, Color.FromArgb(24, 34, 52), Color.FromArgb(51, 65, 85), Color.FromArgb(212, 166, 74));
        realmsCard.Dock = DockStyle.Top;
        realmsCard.Padding = new Padding(14, 12, 14, 10);
        var realmsTitle = new Label { Dock = DockStyle.Top, Height = 24, Text = "✦  " + this.T("Seasons & realms", "Các Season & cụm máy chủ"), Font = new Font(this.Font, FontStyle.Bold), ForeColor = Color.White, UseMnemonic = false };
        this._overviewRealmsPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0, 8, 0, 0) };
        this._overviewRealmsPanel.Controls.Add(this.BuildOverviewRealmChip("s6", "Season 6.3", "starting", this.T("Starting", "Đang khởi động")));
        realmsCard.Controls.Add(this._overviewRealmsPanel);
        realmsCard.Controls.Add(realmsTitle);

        var actionsRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 54, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0, 10, 0, 6) };
        var msgAllBtn = this.MakeBtn("✉  " + this.T("Message all", "Nhắn tất cả"), async () => await this.PromptMessageAllAsync().ConfigureAwait(true));
        var restartWarnBtn = this.MakeBtn("↻  " + this.T("Restart with warning", "Khởi động lại có báo trước"), () => this.SelectSection(2));
        var copyLinkBtn = this.MakeBtn("⧉  " + this.T("Copy player link", "Chép link người chơi"), () => this.CopyAddress("lanUrl"));
        var qrBtn = this.MakeBtn("▦  QR", () => this.SelectSection(3));
        actionsRow.Controls.AddRange([msgAllBtn, restartWarnBtn, copyLinkBtn, qrBtn]);

        var recentCard = CreateRoundedCard(0, 130, Color.FromArgb(24, 34, 52), Color.FromArgb(51, 65, 85));
        recentCard.Dock = DockStyle.Top;
        recentCard.Padding = new Padding(14, 10, 14, 10);
        var eventsTitle = new Label { Dock = DockStyle.Top, Height = 26, Text = "◷  " + this.T("Recent activity", "Hoạt động gần đây"), Font = new Font(this.Font, FontStyle.Bold), ForeColor = Color.White, UseMnemonic = false };
        this._overviewEventsLabel = new Label
        {
            Dock = DockStyle.Fill,
            Text = this._recentLog.Count > 0 ? string.Join(Environment.NewLine, this._recentLog.Take(4)) : "—",
            ForeColor = Color.FromArgb(148, 163, 184),
            UseMnemonic = false,
        };
        recentCard.Controls.Add(this._overviewEventsLabel);
        recentCard.Controls.Add(eventsTitle);

        panel.Controls.AddRange([recentCard, actionsRow, realmsCard, kpiRow]);
        return panel;
    }

    private (Panel Card, Label Value) BuildKpiCard(string title, string subtitle, Color accent)
    {
        var card = CreateRoundedCard(232, 104, Color.FromArgb(24, 34, 52), Color.FromArgb(51, 65, 85), accent);
        card.Margin = new Padding(0, 0, 12, 8);
        card.Padding = new Padding(14, 10, 14, 10);
        var lbl = new Label { Dock = DockStyle.Top, Height = 24, Text = title, ForeColor = Color.FromArgb(148, 163, 184), UseMnemonic = false };
        var val = new Label { Dock = DockStyle.Top, Height = 36, Text = "—", Font = new Font("Segoe UI", 16.5f, FontStyle.Bold), ForeColor = Color.White, UseMnemonic = false };
        var sub = new Label { Dock = DockStyle.Fill, Text = subtitle, Font = new Font("Segoe UI", 8.5f), ForeColor = Color.FromArgb(100, 116, 139), UseMnemonic = false };
        card.Controls.Add(sub);
        card.Controls.Add(val);
        card.Controls.Add(lbl);
        return (card, val);
    }

    private Panel BuildOverviewRealmChip(string season, string name, string state, string stateDisplay)
    {
        var accent = GetSeasonAccent(season);
        var (badgeBack, badgeFore) = GetRealmStateColors(state);
        var chip = CreateRoundedCard(220, 70, Color.FromArgb(30, 41, 59), accent, accent);
        chip.Margin = new Padding(0, 0, 10, 6);
        chip.Padding = new Padding(10, 8, 10, 8);
        var title = new Label { Location = new Point(10, 10), Size = new Size(200, 22), Text = name, Font = new Font(this.Font, FontStyle.Bold), ForeColor = Color.White, UseMnemonic = false };
        var pill = new Label
        {
            Location = new Point(10, 36),
            Size = new Size(196, 22),
            Text = stateDisplay,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 8f, FontStyle.Bold),
            BackColor = badgeBack,
            ForeColor = badgeFore,
            UseMnemonic = false,
        };
        ApplyRoundedRegion(pill, 8);
        chip.Controls.AddRange([title, pill]);
        return chip;
    }

    private Panel BuildPlayersSection()
    {
        var panel = new Panel { AutoScroll = true };
        var topRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, FlowDirection = FlowDirection.LeftToRight };
        this._playerSearchBox = new TextBox { Width = 260, PlaceholderText = this.T("Search player…", "Tìm người chơi…") };
        this._playerSearchBox.TextChanged += (_, _) => { if (this._lastSummary is { } s) { this.ApplySummary(s); } };
        var msgAll = this.MakeBtn(this.T("Message all", "Nhắn tất cả"), async () => await this.PromptMessageAllAsync().ConfigureAwait(true));
        topRow.Controls.AddRange([this._playerSearchBox, msgAll]);

        this._playersChartPanel = new Panel { Dock = DockStyle.Top, Height = 100, BackColor = Color.FromArgb(30, 41, 59) };
        this._playersChartPanel.Paint += (_, e) =>
        {
            var max = Math.Max(1, this._hourlySamples.Max());
            var w = Math.Max(1, (this._playersChartPanel.Width - 20) / 24);
            using var brush = new SolidBrush(Color.FromArgb(56, 189, 248));
            for (var i = 0; i < 24; i++)
            {
                var h = (int)((this._hourlySamples[i] / (double)max) * 70);
                e.Graphics.FillRectangle(brush, 10 + (i * w), 85 - h, Math.Max(2, w - 3), Math.Max(2, h));
            }
        };

        this._playersListPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        var note = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 28,
            ForeColor = Color.FromArgb(148, 163, 184),
            Text = this.T("Bans, items, and accounts stay in the admin panel.", "Khóa tài khoản, vật phẩm và tài khoản nằm trong admin panel."),
        };

        panel.Controls.AddRange([this._playersListPanel, note, this._playersChartPanel, topRow]);
        return panel;
    }

    private Panel BuildPlayerRow(string name, string season, string map)
    {
        var row = new Panel { Width = 760, Height = 42, BackColor = Color.FromArgb(30, 41, 59), Margin = new Padding(0, 0, 0, 6), Padding = new Padding(10, 6, 10, 6) };
        var info = new Label { Location = new Point(10, 11), Size = new Size(490, 22), Text = $"{name}  ·  {season.ToUpperInvariant()}  ·  {map}  ·  —", UseMnemonic = false };
        var msgBtn = new Button
        {
            Text = this.T("Message", "Nhắn"),
            Location = new Point(510, 5),
            Size = new Size(110, 32),
            BackColor = Color.FromArgb(51, 65, 85),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
        };
        msgBtn.FlatAppearance.BorderSize = 0;
        msgBtn.Click += async (_, _) =>
        {
            var text = PromptText(this.T($"Message {name}", $"Nhắn cho {name}"), string.Empty);
            if (!string.IsNullOrWhiteSpace(text))
            {
                await this._tray.PostJsonAsync("/api/control/host-window/message", new { season, playerName = name, message = TrayState.TruncateNotice(text) }).ConfigureAwait(true);
            }
        };

        var kickBtn = new Button
        {
            Text = "✕ " + this.T("Kick", "Kick"),
            Location = new Point(628, 5),
            Size = new Size(110, 32),
            BackColor = Color.FromArgb(220, 38, 38),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
        };
        kickBtn.FlatAppearance.BorderSize = 0;
        kickBtn.Click += async (_, _) =>
        {
            var confirm = MessageBox.Show(this.T($"Kick {name} from {season.ToUpperInvariant()}?", $"Kick {name} khỏi {season.ToUpperInvariant()}?"), "HNMO", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm == DialogResult.Yes)
            {
                await this._tray.PostJsonAsync("/api/control/host-window/kick", new { season, playerName = name }).ConfigureAwait(true);
            }
        };

        row.Controls.AddRange([info, msgBtn, kickBtn]);
        return row;
    }

    private Panel BuildSeasonsSection()
    {
        var panel = new Panel { AutoScroll = true };
        this._seasonsCardsPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            FlowDirection = FlowDirection.LeftToRight,
        };

        var controlsRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, FlowDirection = FlowDirection.LeftToRight };
        foreach (var min in new[] { 5, 10, 30 })
        {
            var m = min;
            controlsRow.Controls.Add(this.MakeBtn(this.T($"Restart all ({m}m)", $"Khởi động lại tất cả ({m}p)"), async () =>
            {
                await this._tray.PostJsonAsync("/api/control/host-window/restart-countdown", new { minutes = m }).ConfigureAwait(true);
            }));
        }

        this._countdownStatusLabel = new Label { AutoSize = true, ForeColor = Color.FromArgb(251, 191, 36), Padding = new Padding(8, 10, 0, 0), UseMnemonic = false };
        controlsRow.Controls.Add(this._countdownStatusLabel);

        var togglesRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, FlowDirection = FlowDirection.LeftToRight };
        this._maintenanceCheck = new CheckBox { Text = this.T("Maintenance mode (admins only)", "Chế độ bảo trì (chỉ admin)"), AutoSize = true, Padding = new Padding(0, 6, 16, 0) };
        this._maintenanceCheck.Click += async (_, _) => await this._tray.PostJsonAsync("/api/control/host-window/maintenance", new { enabled = this._maintenanceCheck.Checked }).ConfigureAwait(true);
        this._weekendBoostCheck = new CheckBox { Text = this.T("Weekend boost (2x EXP)", "Tăng EXP cuối tuần (x2)"), AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
        this._weekendBoostCheck.Click += async (_, _) => await this._tray.PostJsonAsync("/api/control/host-window/weekend-boost", new { enabled = this._weekendBoostCheck.Checked }).ConfigureAwait(true);
        togglesRow.Controls.AddRange([this._maintenanceCheck, this._weekendBoostCheck]);

        this._ratesLabel = new Label { Dock = DockStyle.Top, Height = 36, ForeColor = Color.FromArgb(148, 163, 184), Text = this.T("Rates: managed in the admin panel", "Tỉ lệ: chỉnh trong admin panel"), UseMnemonic = false };
        panel.Controls.AddRange([this._ratesLabel, togglesRow, controlsRow, this._seasonsCardsPanel]);
        return panel;
    }

    private Panel BuildSeasonCard(string season, string name, string state, string stateDisplay)
    {
        var accent = GetSeasonAccent(season);
        var (badgeBack, badgeFore) = GetRealmStateColors(state);
        var card = CreateRoundedCard(258, 148, Color.FromArgb(24, 34, 52), accent, accent);
        card.Margin = new Padding(0, 0, 8, 8);
        card.Padding = new Padding(10);
        var title = new Label { Location = new Point(10, 10), Size = new Size(238, 22), Text = name, Font = new Font(this.Font, FontStyle.Bold), ForeColor = Color.White, UseMnemonic = false };
        var sub = new Label
        {
            Location = new Point(10, 34),
            Size = new Size(184, 22),
            Text = stateDisplay,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 8f, FontStyle.Bold),
            BackColor = badgeBack,
            ForeColor = badgeFore,
            UseMnemonic = false,
        };
        ApplyRoundedRegion(sub, 8);
        var btnRow = new FlowLayoutPanel
        {
            Location = new Point(10, 66),
            Size = new Size(238, 34),
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        var btnRestart = this.MakeBtn("↻ " + this.T("Restart", "Khởi động lại"), async () => await this._tray.PostJsonAsync($"/api/control/realms/{season}/restart", new { }).ConfigureAwait(true));
        btnRestart.MinimumSize = new Size(106, 30);
        btnRestart.Height = 30;
        btnRestart.Padding = new Padding(4, 0, 4, 0);
        btnRestart.Margin = new Padding(0, 0, 6, 0);
        var btnToggle = this.MakeBtn(state == "stopped" || state == "off" ? this.T("Turn on", "Bật") : this.T("Stop", "Tắt"), async () =>
        {
            var action = state == "stopped" || state == "off" ? "start" : "stop";
            await this._tray.PostJsonAsync($"/api/control/realms/{season}/{action}", new { }).ConfigureAwait(true);
        });
        btnToggle.MinimumSize = new Size(64, 30);
        btnToggle.Height = 30;
        btnToggle.Padding = new Padding(4, 0, 4, 0);
        btnToggle.Margin = new Padding(0);
        btnRow.Controls.AddRange([btnRestart, btnToggle]);
        var btnLog = this.MakeBtn(this.T("Show log", "Xem nhật ký"), () => this._tray.OpenLog());
        btnLog.AutoSize = false;
        btnLog.Location = new Point(10, 104);
        btnLog.Size = new Size(238, 30);
        card.Controls.AddRange([title, sub, btnRow, btnLog]);
        return card;
    }

    private Panel BuildConnectionSection()
    {
        var panel = new Panel { AutoScroll = true };
        this._lanUrlLabel = new Label { Dock = DockStyle.Top, Height = 26, Text = "LAN: —", UseMnemonic = false };
        this._internetUrlLabel = new Label { Dock = DockStyle.Top, Height = 26, Text = "Internet: —", UseMnemonic = false };
        this._tailscaleUrlLabel = new Label { Dock = DockStyle.Top, Height = 26, Text = "Tailscale: —", UseMnemonic = false };

        var btnRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, FlowDirection = FlowDirection.LeftToRight };
        btnRow.Controls.Add(this.MakeBtn(this.T("Copy LAN", "Chép LAN"), () => this.CopyAddress("lanUrl")));
        btnRow.Controls.Add(this.MakeBtn(this.T("Copy Internet", "Chép Internet"), () => this.CopyAddress("internetUrl")));
        btnRow.Controls.Add(this.MakeBtn(this.T("Copy Tailscale", "Chép Tailscale"), () => this.CopyAddress("tailscaleUrl")));
        btnRow.Controls.Add(this.MakeBtn(this.T("Test from outside", "Kiểm tra từ bên ngoài"), async () =>
        {
            var res = await this._tray.PostJsonForResultAsync("/api/control/host-window/test-outside", new { }).ConfigureAwait(true);
            if (res is { } doc)
            {
                var key = this._tray.Settings.Language == "vi" ? "vi" : "en";
                this._outsideTestLabel.Text = doc.TryGetProperty(key, out var msg) ? msg.GetString() ?? "—" : "—";
            }
        }));

        this._outsideTestLabel = new Label { Dock = DockStyle.Top, Height = 54, ForeColor = Color.FromArgb(56, 189, 248), Text = string.Empty, UseMnemonic = false };
        this._healthLabel = new Label { Dock = DockStyle.Top, Height = 44, Text = "—", UseMnemonic = false };
        panel.Controls.AddRange([this._healthLabel, this._outsideTestLabel, btnRow, this._tailscaleUrlLabel, this._internetUrlLabel, this._lanUrlLabel]);
        return panel;
    }

    private Panel BuildEventsSection()
    {
        var panel = new Panel { AutoScroll = true };
        var title = new Label { Dock = DockStyle.Top, Height = 30, Font = new Font(this.Font, FontStyle.Bold), Text = this.T("Upcoming events", "Sự kiện sắp tới"), UseMnemonic = false };
        this._eventsListLabel = new Label
        {
            Dock = DockStyle.Top,
            Height = 140,
            Text = "• Blood Castle: —\n• Devil Square: —\n• Chaos Castle: —\n• Castle Siege: —",
            UseMnemonic = false,
        };
        var note = new Label { Dock = DockStyle.Top, Height = 30, ForeColor = Color.FromArgb(148, 163, 184), Text = this.T("The event timetable is edited in the admin panel.", "Lịch sự kiện được chỉnh trong admin panel."), UseMnemonic = false };
        panel.Controls.AddRange([note, this._eventsListLabel, title]);
        return panel;
    }

    private Panel BuildSettingsSection()
    {
        var panel = new Panel { AutoScroll = true };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };

        this._startWithWindowsCheck = new CheckBox { Text = this.T("Start with Windows", "Khởi động cùng Windows"), AutoSize = true };
        this._openGameOnStartCheck = new CheckBox { Text = this.T("Open the game when HNMO starts", "Mở game khi HNMO khởi động"), AutoSize = true, Checked = this._tray.Settings.OpenGameOnStart };
        this._keepRunningCheck = new CheckBox { Text = this.T("Keep running when this window closes", "Tiếp tục chạy khi đóng cửa sổ này"), AutoSize = true, Checked = this._tray.Settings.KeepRunningOnClose };
        this._alertRealmCheck = new CheckBox { Text = this.T("Alert: season stopped or restarted", "Thông báo: cụm máy chủ dừng hoặc khởi động lại"), AutoSize = true, Checked = this._tray.Settings.AlertRealmStoppedOrRestarted };
        this._alertBackupCheck = new CheckBox { Text = this.T("Alert: backup failed", "Thông báo: sao lưu thất bại"), AutoSize = true, Checked = this._tray.Settings.AlertBackupFailed };
        this._alertDiskCheck = new CheckBox { Text = this.T("Alert: disk low", "Thông báo: ổ đĩa sắp đầy"), AutoSize = true, Checked = this._tray.Settings.AlertDiskLow };
        this._alertUpdateCheck = new CheckBox { Text = this.T("Alert: update ready", "Thông báo: có bản cập nhật"), AutoSize = true, Checked = this._tray.Settings.AlertUpdateReady };

        void SavePrefs(object? _, EventArgs __)
        {
            this._tray.Settings.OpenGameOnStart = this._openGameOnStartCheck.Checked;
            this._tray.Settings.KeepRunningOnClose = this._keepRunningCheck.Checked;
            this._tray.Settings.AlertRealmStoppedOrRestarted = this._alertRealmCheck.Checked;
            this._tray.Settings.AlertBackupFailed = this._alertBackupCheck.Checked;
            this._tray.Settings.AlertDiskLow = this._alertDiskCheck.Checked;
            this._tray.Settings.AlertUpdateReady = this._alertUpdateCheck.Checked;
            this._tray.SaveSettings();
        }

        this._openGameOnStartCheck.CheckedChanged += SavePrefs;
        this._keepRunningCheck.CheckedChanged += SavePrefs;
        this._alertRealmCheck.CheckedChanged += SavePrefs;
        this._alertBackupCheck.CheckedChanged += SavePrefs;
        this._alertDiskCheck.CheckedChanged += SavePrefs;
        this._alertUpdateCheck.CheckedChanged += SavePrefs;
        this._startWithWindowsCheck.Click += async (_, _) =>
        {
            await this._tray.PostJsonAsync("/api/control/autostart", new { enabled = this._startWithWindowsCheck.Checked }).ConfigureAwait(true);
        };

        this._langCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
        this._langCombo.Items.AddRange(["English (en)", "Tiếng Việt (vi)"]);
        this._langCombo.SelectedIndex = this._tray.Settings.Language == "vi" ? 1 : 0;
        this._langCombo.SelectedIndexChanged += (_, _) =>
        {
            this._tray.Settings.Language = this._langCombo.SelectedIndex == 1 ? "vi" : "en";
            this._developerCreditLabel.Text = TrayState.DeveloperCreditText(this._tray.Settings.Language);
            this._tray.SaveSettings();
        };

        var hubRow = new FlowLayoutPanel { Width = 640, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = new Padding(0, 8, 0, 4) };
        this._hubLinkStatusLabel = new Label
        {
            Text = this.T("HNMO Hub (Google): Not linked", "HNMO Hub (Google): Chưa liên kết"),
            AutoSize = true,
            UseMnemonic = false,
            ForeColor = Color.FromArgb(203, 213, 225),
            Margin = new Padding(0, 6, 8, 4),
        };
        this._hubLinkBtn = this.MakeBtn(
            this.T("Sign in with Google (HNMO Hub)", "Đăng nhập Google (HNMO Hub)"),
            () => this._tray.OpenAdminLoginPage());
        this._hubUnlinkBtn = this.MakeBtn(
            this.T("Unlink HNMO Hub", "Hủy liên kết HNMO Hub"),
            async () => await this.UnlinkHubAsync().ConfigureAwait(true));
        this._hubUnlinkBtn.Visible = false;
        hubRow.Controls.AddRange([this._hubLinkStatusLabel, this._hubLinkBtn, this._hubUnlinkBtn]);

        var actions = new FlowLayoutPanel { Width = 640, Height = 44, FlowDirection = FlowDirection.LeftToRight };
        actions.Controls.Add(this.MakeBtn(this.T("Back up now", "Sao lưu ngay"), async () => await this._tray.PostJsonAsync("/api/control/backup", new { }).ConfigureAwait(true)));
        actions.Controls.Add(this.MakeBtn(this.T("Save folder", "Thư mục lưu"), () =>
        {
            var saveDir = Path.Combine(this._tray.RootDir, "save");
            if (Directory.Exists(saveDir))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", saveDir) { UseShellExecute = true });
            }
        }));
        actions.Controls.Add(this.MakeBtn(this.T("Show log", "Xem nhật ký"), () => this._tray.OpenLog()));
        var stopBtn = this.MakeBtn(this.T("Stop HNMO", "Tắt HNMO"), async () => await this._tray.ConfirmStopAsync().ConfigureAwait(true));
        stopBtn.BackColor = Color.FromArgb(220, 38, 38);
        actions.Controls.Add(stopBtn);

        flow.Controls.AddRange([this._startWithWindowsCheck, this._openGameOnStartCheck, this._keepRunningCheck, this._alertRealmCheck, this._alertBackupCheck, this._alertDiskCheck, this._alertUpdateCheck, this._langCombo, hubRow, actions]);
        panel.Controls.Add(flow);
        return panel;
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

    private Button MakeBtn(string text, Action onClick)
    {
        var btn = new Button
        {
            Text = text,
            AutoSize = true,
            MinimumSize = new Size(96, 32),
            BackColor = Color.FromArgb(51, 65, 85),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Margin = new Padding(0, 0, 8, 6),
        };
        btn.FlatAppearance.BorderSize = 0;
        btn.Resize += (_, _) => ApplyRoundedRegion(btn, 8);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static Color GetSeasonAccent(string season) => season.ToLowerInvariant() switch
    {
        "s9" => Color.FromArgb(56, 189, 248),
        "arena" => Color.FromArgb(248, 113, 113),
        _ => Color.FromArgb(212, 166, 74),
    };

    private static (Color Back, Color Fore) GetRealmStateColors(string state) => state switch
    {
        "ready" => (Color.FromArgb(20, 83, 45), Color.FromArgb(134, 239, 172)),
        "starting" or "restarting" => (Color.FromArgb(120, 53, 15), Color.FromArgb(253, 230, 138)),
        "stopped" => (Color.FromArgb(127, 29, 29), Color.FromArgb(252, 165, 165)),
        _ => (Color.FromArgb(51, 65, 85), Color.FromArgb(203, 213, 225)),
    };

    private static Panel CreateRoundedCard(int width, int height, Color fill, Color border, Color? topAccent = null)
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
            if (topAccent is { } accent)
            {
                using var clipRegion = new Region(path);
                var prev = e.Graphics.Clip;
                e.Graphics.SetClip(clipRegion, CombineMode.Replace);
                using var accentBrush = new SolidBrush(accent);
                e.Graphics.FillRectangle(accentBrush, 0, 0, card.Width, 3);
                e.Graphics.Clip = prev;
            }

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

    private sealed class BufferedPanel : Panel
    {
        public BufferedPanel() => this.DoubleBuffered = true;
    }

    private void CopyAddress(string key)
    {
        if (this._lastSummary is { } s && s.TryGetProperty("addresses", out var addr) && addr.TryGetProperty(key, out var val) && val.GetString() is { Length: > 0 } text)
        {
            Clipboard.SetText(text);
        }
    }

    private async Task PromptMessageAllAsync()
    {
        var text = PromptText(this.T("Message all online players", "Nhắn cho tất cả người chơi"), string.Empty);
        if (!string.IsNullOrWhiteSpace(text))
        {
            await this._tray.PostJsonAsync("/api/control/host-window/message", new { message = TrayState.TruncateNotice(text) }).ConfigureAwait(true);
        }
    }

    private static string? PromptText(string title, string initial)
    {
        using var dlg = new Form { Text = title, Width = 420, Height = 150, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false };
        var tb = new TextBox { Left = 14, Top = 16, Width = 376, Text = initial };
        var ok = new Button { Text = "OK", Left = 220, Top = 64, Width = 80, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", Left = 310, Top = 64, Width = 80, DialogResult = DialogResult.Cancel };
        dlg.Controls.AddRange([tb, ok, cancel]);
        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;
        return dlg.ShowDialog() == DialogResult.OK ? tb.Text : null;
    }
}

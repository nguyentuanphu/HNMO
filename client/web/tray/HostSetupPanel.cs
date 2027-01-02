// <copyright file="HostSetupPanel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tray;

using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

/// <summary>
/// Embedded Setup section inside <see cref="HostWindowForm"/> hosting the real AdminPanel onboarding pages
/// (<c>/create-host-account</c> then <c>/finish-setup</c>) inside WebView2, with loopback-only origin guard,
/// external browser handoff for Google Sign-In + one-time sign-in code, WebView2 missing/broken fallback,
/// Discord/Zalo links from <c>save/hub-community-links.json</c>, and EN/VI Quick Help.
/// </summary>
internal sealed class HostSetupPanel : Panel
{
    private static readonly Color BgDark = Color.FromArgb(17, 22, 19);
    private static readonly Color BgCard = Color.FromArgb(25, 31, 27);
    private static readonly Color BgButton = Color.FromArgb(55, 72, 60);
    private static readonly Color BorderLine = Color.FromArgb(48, 59, 50);
    private static readonly Color ButtonBorder = Color.FromArgb(133, 163, 141);
    private static readonly Color TextLight = Color.FromArgb(237, 241, 233);
    private static readonly Color TextMuted = Color.FromArgb(163, 177, 166);
    private static readonly Color AmberAccent = Color.FromArgb(241, 198, 126);

    private readonly Label _titleLabel;
    private readonly TableLayoutPanel _serverStatusBar;
    private readonly Label _serverStatusLabel;
    private readonly Button _stopServerBtn;
    private readonly Button _discordBtn;
    private readonly Button _zaloBtn;
    private readonly Button _helpBtn;
    private readonly Button _closeSetupBtn;
    private readonly Panel _helpCard;
    private readonly Label _helpHeadingLabel;
    private readonly Label _helpBodyLabel;
    private readonly Panel _contentHost;
    private readonly Panel _overlayCard;
    private readonly Label _overlayTitle;
    private readonly Label _overlayBody;
    private readonly Button _overlayOpenBrowserBtn;
    private readonly Button _overlayUsePasswordBtn;
    private readonly System.Windows.Forms.Timer _googlePollTimer;
    private readonly System.Windows.Forms.Timer _checklistPollTimer;

    private WebView2? _webView;
    private bool _webViewInitStarted;
    private bool _webViewAvailable = true;
    private bool _waitingForGoogle;
    private bool _hasAdminAccount;
    private bool _setupCompleted;
    private bool _openedFromSettings;
    private bool _isVietnamese;
    private string _adminBaseUrl = "http://127.0.0.1:8095";
    private string? _hostSetupToken;
    private string? _saveDirectory;
    private LauncherCommunityLinks _links = new(null, null);
    private SetupWizardStep _currentStep = SetupWizardStep.CreateAccount;
    private Uri? _pendingExternalUri;
    private string? _lastNavigatedUrl;
    internal static readonly TimeSpan CookieRetryCooldown = TimeSpan.FromSeconds(10);

    private bool _retriedHostCookie;
    private DateTimeOffset _lastCookieRetryAtUtc = DateTimeOffset.MinValue;

    /// <summary>Gets a value indicating whether the embedded WebView2 pane can run on this computer.</summary>
    public bool IsWebViewAvailable => this._webViewAvailable;

    /// <summary>Raised when WebView2 availability changes (e.g. falls back when missing/broken).</summary>
    public event EventHandler? WebViewAvailabilityChanged;

    /// <summary>Raised when the host clicks Stop from the setup status line.</summary>
    public event EventHandler? StopServerRequested;

    /// <summary>Raised when the user completes setup or closes an optional Settings-opened setup pass.</summary>
    public event EventHandler? SetupCompletedOrClosed;

    /// <summary>Raised when Google sign-in completes in the browser and the host account now exists.</summary>
    public event EventHandler? HostAccountDetected;

    public HostSetupPanel()
    {
        this.Dock = DockStyle.Fill;
        this.BackColor = BgDark;
        this.Visible = false;

        var topBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(0, 44),
            Padding = new Padding(12, 8, 12, 6),
            BackColor = BgCard,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = true,
        };

        this._titleLabel = new Label
        {
            AutoSize = true,
            ForeColor = TextLight,
            Font = new Font("Segoe UI", 11f, FontStyle.Bold),
            Margin = new Padding(0, 4, 14, 0),
        };

        this._discordBtn = MakeToolbarButton("Discord");
        this._discordBtn.Visible = false;
        this._discordBtn.Click += (_, _) => OpenExternal(this._links.DiscordUrl);

        this._zaloBtn = MakeToolbarButton("Zalo");
        this._zaloBtn.Visible = false;
        this._zaloBtn.Click += (_, _) => OpenExternal(this._links.ZaloUrl);

        this._helpBtn = MakeToolbarButton("Quick help");
        this._helpBtn.Click += (_, _) => this._helpCard!.Visible = !this._helpCard.Visible;

        this._closeSetupBtn = MakeToolbarButton("Later");
        this._closeSetupBtn.Visible = false;
        this._closeSetupBtn.Click += (_, _) =>
        {
            if (!this._setupCompleted && !this._openedFromSettings)
            {
                HostSetupFlow.MarkChecklistDismissed(this._saveDirectory);
            }

            this.SetupCompletedOrClosed?.Invoke(this, EventArgs.Empty);
        };

        topBar.Controls.AddRange([this._titleLabel, this._discordBtn, this._zaloBtn, this._helpBtn, this._closeSetupBtn]);

        this._helpCard = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(14, 10, 14, 10),
            BackColor = BgCard,
            Visible = false,
        };
        this._helpHeadingLabel = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ForeColor = AmberAccent,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
        };
        this._helpBodyLabel = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ForeColor = TextLight,
            Font = new Font("Segoe UI", 9f),
            Padding = new Padding(0, 4, 0, 0),
        };
        this._helpCard.Controls.Add(this._helpBodyLabel);
        this._helpCard.Controls.Add(this._helpHeadingLabel);

        this._serverStatusBar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(0, 44),
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(12, 6, 12, 6),
            BackColor = Color.FromArgb(20, 26, 22),
        };
        this._serverStatusBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        this._serverStatusBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        this._serverStatusBar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        this._stopServerBtn = MakeToolbarButton("Stop");
        this._stopServerBtn.AutoSize = true;
        this._stopServerBtn.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        this._stopServerBtn.MinimumSize = new Size(88, 30);
        this._stopServerBtn.Padding = new Padding(12, 4, 12, 4);
        this._stopServerBtn.Margin = new Padding(10, 2, 0, 2);
        this._stopServerBtn.Anchor = AnchorStyles.Right;
        this._stopServerBtn.Click += (_, _) => this.StopServerRequested?.Invoke(this, EventArgs.Empty);
        this._serverStatusLabel = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ForeColor = AmberAccent,
            Font = new Font("Segoe UI", 9f),
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(0, 4, 8, 2),
        };
        this._serverStatusBar.Controls.Add(this._serverStatusLabel, 0, 0);
        this._serverStatusBar.Controls.Add(this._stopServerBtn, 1, 0);

        this._contentHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = BgDark,
        };

        this._overlayCard = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(28),
            BackColor = BgDark,
            Visible = false,
        };
        var overlayInner = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = BgCard,
            Padding = new Padding(20),
        };
        this._overlayTitle = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(560, 0),
            ForeColor = TextLight,
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 8),
        };
        this._overlayBody = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(560, 0),
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 9.5f),
            Margin = new Padding(0, 0, 0, 14),
        };
        var btnRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true };
        this._overlayOpenBrowserBtn = MakeToolbarButton("Open in browser");
        this._overlayOpenBrowserBtn.Click += (_, _) =>
        {
            var url = this._pendingExternalUri?.ToString()
                ?? HostSetupFlow.BuildLocalAdminUri(this._adminBaseUrl, this._currentStep).ToString();
            OpenExternal(url);
        };
        this._overlayUsePasswordBtn = MakeToolbarButton("Use password here instead");
        this._overlayUsePasswordBtn.Click += (_, _) =>
        {
            this._waitingForGoogle = false;
            this._googlePollTimer!.Stop();
            this.NavigateToStep(SetupWizardStep.CreateAccount, forceReload: true);
        };
        btnRow.Controls.AddRange([this._overlayOpenBrowserBtn, this._overlayUsePasswordBtn]);
        overlayInner.Controls.AddRange([this._overlayTitle, this._overlayBody, btnRow]);
        this._overlayCard.Controls.Add(overlayInner);

        this._contentHost.Controls.Add(this._overlayCard);

        this.Controls.Add(this._contentHost);
        this.Controls.Add(this._helpCard);
        this.Controls.Add(this._serverStatusBar);
        this.Controls.Add(topBar);

        this._googlePollTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        this._googlePollTimer.Tick += async (_, _) => await this.PollGoogleAccountReadyAsync().ConfigureAwait(true);

        this._checklistPollTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        this._checklistPollTimer.Tick += (_, _) => this.PollChecklistCompletion();
        this._checklistPollTimer.Start();

        this.ApplyTexts();
    }

    private void PollChecklistCompletion()
    {
        if (!this.Visible || this._openedFromSettings || !this._hasAdminAccount || this._setupCompleted)
        {
            return;
        }

        if (HostSetupFlow.IsChecklistCompletedOrSkipped(this._saveDirectory, hasAdminAccount: true))
        {
            this._setupCompleted = true;
            this.SetupCompletedOrClosed?.Invoke(this, EventArgs.Empty);
        }
    }

    public void UpdateState(
        string adminBaseUrl,
        string? saveDirectory,
        string? hostSetupToken,
        bool hasAdminAccount,
        bool setupCompleted,
        bool isVietnamese,
        bool openedFromSettings)
    {
        this._adminBaseUrl = string.IsNullOrWhiteSpace(adminBaseUrl) ? "http://127.0.0.1:8095" : adminBaseUrl.TrimEnd('/');
        this._saveDirectory = saveDirectory;
        this._hostSetupToken = hostSetupToken;
        this._hasAdminAccount = hasAdminAccount;
        this._setupCompleted = setupCompleted;
        this._openedFromSettings = openedFromSettings;
        this._isVietnamese = isVietnamese;
        this._links = HostSetupFlow.ReadCommunityLinks(saveDirectory);

        this._discordBtn.Visible = this._links.DiscordUrl is not null;
        this._zaloBtn.Visible = this._links.ZaloUrl is not null;
        this._closeSetupBtn.Visible = hasAdminAccount || openedFromSettings;
        this.ApplyTexts();

        if (hasAdminAccount && this._waitingForGoogle)
        {
            this._waitingForGoogle = false;
            this._googlePollTimer!.Stop();
            _ = this.RedeemOneTimeCodeAndOpenFinishSetupAsync();
            return;
        }

        var step = HostSetupFlow.ResolveStep(hasAdminAccount, setupCompleted, this._waitingForGoogle, this._webViewAvailable);
        if (step == SetupWizardStep.None && openedFromSettings)
        {
            step = SetupWizardStep.FinishSetup;
        }

        this.NavigateToStep(step, forceReload: false);
    }

    private void ApplyTexts()
    {
        var vi = this._isVietnamese;
        this._titleLabel.Text = HostSetupFlow.Text.SetupTitle(vi);
        this._discordBtn.Text = HostSetupFlow.Text.DiscordButton(vi);
        this._zaloBtn.Text = HostSetupFlow.Text.ZaloButton(vi);
        this._helpBtn.Text = HostSetupFlow.Text.QuickHelpHeading(vi);
        this._closeSetupBtn.Text = (this._openedFromSettings || this._setupCompleted)
            ? HostSetupFlow.Text.BackToLauncherButton(vi)
            : HostSetupFlow.Text.LaterButton(vi);
        this._helpHeadingLabel.Text = HostSetupFlow.Text.QuickHelpHeading(vi);
        this._helpBodyLabel.Text = HostSetupFlow.Text.QuickHelpBody(vi);
        this._overlayOpenBrowserBtn.Text = HostSetupFlow.Text.OpenInBrowserButton(vi);
        this._overlayUsePasswordBtn.Text = HostSetupFlow.Text.CancelWaitButton(vi);
        this._stopServerBtn.Text = vi ? "Tắt HNMO" : "Stop";
    }

    private void NavigateToStep(SetupWizardStep step, bool forceReload)
    {
        this._currentStep = step;
        var vi = this._isVietnamese;

        if (step == SetupWizardStep.FallbackBrowser || !this._webViewAvailable)
        {
            this._overlayTitle.Text = HostSetupFlow.Text.WebViewMissingTitle(vi);
            this._overlayBody.Text = HostSetupFlow.Text.WebViewMissingBody(vi);
            this._overlayUsePasswordBtn.Visible = false;
            this._overlayCard.Visible = true;
            if (this._webView is not null)
            {
                this._webView.Visible = false;
            }

            return;
        }

        if (step == SetupWizardStep.WaitingGoogleBrowser)
        {
            this._overlayTitle.Text = HostSetupFlow.Text.WaitingGoogleTitle(vi);
            this._overlayBody.Text = HostSetupFlow.Text.WaitingGoogleBody(vi);
            this._overlayUsePasswordBtn.Visible = true;
            this._overlayCard.Visible = true;
            if (this._webView is not null)
            {
                this._webView.Visible = false;
            }

            return;
        }

        this._overlayCard.Visible = false;
        this.EnsureWebViewInitialized();
        if (this._webView is null)
        {
            return;
        }

        this._webView.Visible = true;
        var target = HostSetupFlow.BuildLocalAdminUri(this._adminBaseUrl, step, embedded: true, isVietnamese: this._isVietnamese).ToString();
        if (forceReload || !string.Equals(this._lastNavigatedUrl, target, StringComparison.OrdinalIgnoreCase))
        {
            this._lastNavigatedUrl = target;
            if (this._webView.CoreWebView2 is not null)
            {
                this._webView.CoreWebView2.Navigate(target);
            }
        }
    }

    private void EnsureWebViewInitialized()
    {
        if (this._webViewInitStarted)
        {
            return;
        }

        this._webViewInitStarted = true;
        try
        {
            this._webView = new WebView2 { Dock = DockStyle.Fill };
            this._contentHost.Controls.Add(this._webView);
            this._webView.BringToFront();
            _ = this.InitializeCoreWebView2Async();
        }
        catch (Exception)
        {
            this.SwitchToWebViewFallback();
        }
    }

    private async Task InitializeCoreWebView2Async()
    {
        if (this._webView is null)
        {
            return;
        }

        try
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var userDataFolder = !string.IsNullOrWhiteSpace(localAppData)
                ? Path.Combine(localAppData, "HNMO", "webview2-setup")
                : Path.Combine(Path.GetTempPath(), "hnmo-webview2-setup");
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: userDataFolder).ConfigureAwait(true);
            await this._webView.EnsureCoreWebView2Async(env).ConfigureAwait(true);
            if (this._webView.CoreWebView2 is null)
            {
                this.SwitchToWebViewFallback();
                return;
            }

            var settings = this._webView.CoreWebView2.Settings;
            settings.AreHostObjectsAllowed = false;
            settings.AreDefaultContextMenusEnabled = false;
            settings.AreDevToolsEnabled = false;

            this._webView.CoreWebView2.NavigationStarting += this.OnCoreNavigationStarting;
            this._webView.CoreWebView2.NavigationCompleted += async (_, args) =>
            {
                if (!args.IsSuccess || this._retriedHostCookie || this._webView?.CoreWebView2 is null)
                {
                    return;
                }

                await this.RefreshHostCookieIfUnverifiedAsync().ConfigureAwait(true);
            };
            this._webView.CoreWebView2.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
                OpenExternal(args.Uri);
            };

            await this.EnsureHostCookieInWebViewAsync().ConfigureAwait(true);

            if (!string.IsNullOrWhiteSpace(this._lastNavigatedUrl))
            {
                this._webView.CoreWebView2.Navigate(this._lastNavigatedUrl);
            }
        }
        catch (Exception)
        {
            this.SwitchToWebViewFallback();
        }
    }

    private void SwitchToWebViewFallback()
    {
        this._webViewAvailable = false;
        this.WebViewAvailabilityChanged?.Invoke(this, EventArgs.Empty);
        this.NavigateToStep(SetupWizardStep.FallbackBrowser, forceReload: false);
    }

    /// <summary>
    /// Claims the <c>hnmo_admin_host_token</c> HttpOnly cookie via <c>POST /api/host-setup/claim</c> using the
    /// <c>X-HNMO-Host-Token</c> header so the launcher secret never appears in a URL, history, log, or message.
    /// </summary>
    internal static async Task<string?> ClaimHostCookieFromServerAsync(string adminBaseUrl, string? hostSetupToken, HttpMessageHandler? handler = null)
    {
        if (string.IsNullOrWhiteSpace(adminBaseUrl) || string.IsNullOrWhiteSpace(hostSetupToken))
        {
            return null;
        }

        try
        {
            using var http = handler is null
                ? new HttpClient { Timeout = TimeSpan.FromSeconds(5) }
                : new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(5) };
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{adminBaseUrl.TrimEnd('/')}{HostSetupFlow.BrowserClaimPath}");
            req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", hostSetupToken.Trim());
            using var resp = await http.SendAsync(req).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode || !resp.Headers.TryGetValues("Set-Cookie", out var setCookies))
            {
                return null;
            }

            const string prefix = "hnmo_admin_host_token=";
            foreach (var header in setCookies)
            {
                var firstPart = header.Split(';', 2)[0].Trim();
                if (firstPart.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    var value = firstPart[prefix.Length..].Trim();
                    if (value.Length > 0)
                    {
                        return value;
                    }
                }
            }
        }
        catch (Exception)
        {
            // Never log the token or header contents; caller falls back cleanly.
        }

        return null;
    }

    private async Task<bool> EnsureHostCookieInWebViewAsync()
    {
        if (this._webView?.CoreWebView2 is null || !Uri.TryCreate(this._adminBaseUrl, UriKind.Absolute, out var adminUri))
        {
            return false;
        }

        var token = this._hostSetupToken;
        if (string.IsNullOrWhiteSpace(token) && !string.IsNullOrWhiteSpace(this._saveDirectory))
        {
            var rootDir = Directory.GetParent(this._saveDirectory)?.FullName;
            if (!string.IsNullOrWhiteSpace(rootDir))
            {
                token = TrayState.ReadHostToken(rootDir);
            }
        }

        var cookieValue = await ClaimHostCookieFromServerAsync(this._adminBaseUrl, token).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(cookieValue))
        {
            return false;
        }

        try
        {
            var manager = this._webView.CoreWebView2.CookieManager;
            var cookie = manager.CreateCookie("hnmo_admin_host_token", cookieValue, adminUri.Host, "/");
            cookie.IsHttpOnly = true;
            cookie.SameSite = CoreWebView2CookieSameSiteKind.Strict;
            manager.AddOrUpdateCookie(cookie);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Updates the single status line and Stop button shown in the setup bar while setup fills the window.</summary>
    public void UpdateServerStatus(string? statusText, bool isError, bool isVietnamese, bool showStopButton)
    {
        this._isVietnamese = isVietnamese;
        this.ApplyTexts();
        var hasText = !string.IsNullOrWhiteSpace(statusText);
        this._serverStatusLabel.Text = statusText ?? string.Empty;
        this._serverStatusLabel.ForeColor = isError ? Color.FromArgb(245, 138, 125) : AmberAccent;
        this._stopServerBtn.Enabled = showStopButton;
        this._stopServerBtn.Visible = showStopButton;
        this._serverStatusBar.Visible = hasText || showStopButton;
    }

    internal bool ShouldRetryHostCookie(bool pageIsUnverified, DateTimeOffset nowUtc)
    {
        if (!pageIsUnverified)
        {
            this._retriedHostCookie = false;
            return false;
        }

        if (this._retriedHostCookie && (nowUtc - this._lastCookieRetryAtUtc) < CookieRetryCooldown)
        {
            return false;
        }

        this._retriedHostCookie = true;
        this._lastCookieRetryAtUtc = nowUtc;
        return true;
    }

    private async Task RefreshHostCookieIfUnverifiedAsync()
    {
        if (this._webView?.CoreWebView2 is null)
        {
            return;
        }

        try
        {
            var url = this._webView.CoreWebView2.Source;
            if (string.IsNullOrWhiteSpace(url) || !url.Contains("/create-host-account", StringComparison.OrdinalIgnoreCase))
            {
                this._retriedHostCookie = false;
                return;
            }

            var html = await this._webView.CoreWebView2.ExecuteScriptAsync("document.body ? document.body.innerText : ''").ConfigureAwait(true);
            var isUnverified = html.Contains("Host verification required", StringComparison.OrdinalIgnoreCase)
                || html.Contains("xác minh chủ server", StringComparison.OrdinalIgnoreCase);
            if (!this.ShouldRetryHostCookie(isUnverified, DateTimeOffset.UtcNow))
            {
                return;
            }

            if (await this.EnsureHostCookieInWebViewAsync().ConfigureAwait(true))
            {
                this._webView.CoreWebView2.Reload();
            }
        }
        catch (Exception)
        {
        }
    }

    private void OnCoreNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri))
        {
            e.Cancel = true;
            return;
        }

        var adminPort = Uri.TryCreate(this._adminBaseUrl, UriKind.Absolute, out var adminUri) ? adminUri.Port : 8095;
        var target = HostSetupFlow.ClassifyNavigation(uri, adminPort);
        if (target == SetupNavigationTarget.AllowedEmbedded)
        {
            return;
        }

        e.Cancel = true;
        OpenExternal(uri.ToString());
        if (target == SetupNavigationTarget.GoogleOAuthExternal)
        {
            this._pendingExternalUri = uri;
            this._waitingForGoogle = true;
            this._googlePollTimer.Start();
            this.NavigateToStep(SetupWizardStep.WaitingGoogleBrowser, forceReload: false);
        }
    }

    private async Task PollGoogleAccountReadyAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{this._adminBaseUrl}/api/host-setup/browser-status");
            if (!string.IsNullOrWhiteSpace(this._hostSetupToken))
            {
                req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", this._hostSetupToken);
            }

            using var resp = await http.SendAsync(req).ConfigureAwait(true);
            if (!resp.IsSuccessStatusCode)
            {
                return;
            }

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(true));
            if (doc.RootElement.TryGetProperty("hostAccountReady", out var ready) && ready.ValueKind == JsonValueKind.True)
            {
                this._googlePollTimer!.Stop();
                this._waitingForGoogle = false;
                this.HostAccountDetected?.Invoke(this, EventArgs.Empty);
                await this.RedeemOneTimeCodeAndOpenFinishSetupAsync().ConfigureAwait(true);
            }
        }
        catch (Exception)
        {
        }
    }

    private async Task RedeemOneTimeCodeAndOpenFinishSetupAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{this._adminBaseUrl}{HostSetupFlow.EmbeddedCodeIssuePath}");
            if (!string.IsNullOrWhiteSpace(this._hostSetupToken))
            {
                req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", this._hostSetupToken);
            }

            using var resp = await http.SendAsync(req).ConfigureAwait(true);
            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(true);
                if (body.Contains("requiresTwoFactor", StringComparison.OrdinalIgnoreCase) && this._webView?.CoreWebView2 is not null)
                {
                    this._overlayCard.Visible = false;
                    this._webView.Visible = true;
                    this._webView.CoreWebView2.Navigate($"{this._adminBaseUrl}/login?next={Uri.EscapeDataString(HostSetupFlow.FinishSetupPath)}");
                    return;
                }

                this.NavigateToStep(SetupWizardStep.FinishSetup, forceReload: true);
                return;
            }

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync().ConfigureAwait(true));
            var code = doc.RootElement.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
            if (string.IsNullOrWhiteSpace(code) || this._webView?.CoreWebView2 is null)
            {
                this.NavigateToStep(SetupWizardStep.FinishSetup, forceReload: true);
                return;
            }

            var nextFinish = $"{HostSetupFlow.FinishSetupPath}?embedded=1&lang={(this._isVietnamese ? "vi" : "en")}";
            var redeemUrl = $"{this._adminBaseUrl}{HostSetupFlow.EmbeddedCodeRedeemPath}?code={Uri.EscapeDataString(code)}&next={Uri.EscapeDataString(nextFinish)}";
            this._overlayCard.Visible = false;
            this._webView.Visible = true;
            this._webView.CoreWebView2.Navigate(redeemUrl);
        }
        catch (Exception)
        {
            this.NavigateToStep(SetupWizardStep.FinishSetup, forceReload: true);
        }
    }

    private static Button MakeToolbarButton(string text)
    {
        var btn = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(0, 28),
            FlatStyle = FlatStyle.Flat,
            BackColor = BgButton,
            ForeColor = TextLight,
            Font = new Font("Segoe UI", 9f),
            Padding = new Padding(10, 4, 10, 4),
            Margin = new Padding(0, 2, 8, 4),
        };
        btn.FlatAppearance.BorderColor = ButtonBorder;
        btn.FlatAppearance.BorderSize = 1;
        return btn;
    }

    private static void OpenExternal(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception)
        {
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            this._googlePollTimer!.Stop();
            this._googlePollTimer.Dispose();
            this._checklistPollTimer!.Stop();
            this._checklistPollTimer.Dispose();
            this._webView?.Dispose();
        }

        base.Dispose(disposing);
    }
}

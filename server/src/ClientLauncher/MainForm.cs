// <copyright file="MainForm.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable CA1416
namespace HNMO.ClientLauncher;

using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

/// <summary>
/// The main window of the HNMO desktop launcher (Mock-up V2 aligned).
/// </summary>
public partial class MainForm : Form
{
    private static readonly Color BgWindow = Color.FromArgb(17, 22, 19);
    private static readonly Color BgCard = Color.FromArgb(25, 31, 27);
    private static readonly Color BgInner = Color.FromArgb(29, 37, 31);
    private static readonly Color BgButton = Color.FromArgb(35, 44, 37);
    private static readonly Color BgChipSelected = Color.FromArgb(40, 48, 41);
    private static readonly Color BorderMuted = Color.FromArgb(48, 59, 50);
    private static readonly Color Gold = Color.FromArgb(241, 198, 126);
    private static readonly Color DarkInk = Color.FromArgb(27, 23, 16);
    private static readonly Color TextLight = Color.FromArgb(237, 241, 233);
    private static readonly Color TextMuted = Color.FromArgb(163, 177, 166);
    private static readonly Color PlayButtonDisabledBackColor = Color.FromArgb(44, 52, 46);
    private static readonly Color PlayButtonDisabledForeColor = Color.FromArgb(196, 208, 199);
    private static readonly Color StatusGreen = Color.FromArgb(158, 214, 174);
    private static readonly Color StatusAmber = Color.FromArgb(241, 198, 126);
    private static readonly Color StatusRed = Color.FromArgb(245, 166, 143);

    private readonly DpapiCredentialStore _credentialStore = new();
    private readonly HttpClient _httpClient;
    private readonly HttpClient _downloadHttpClient;
    private readonly bool _ownsHttpClient;
    private readonly ServerLogoLoader _logoLoader;
    private readonly bool _ownsLogoLoader;
    private readonly List<SavedServerEntry> _servers = new();
    private readonly List<SavedServerEntry> _lanServers = new();
    private readonly HostProfileResult _hostProfile;
    private readonly CancellationTokenSource _lifetimeCts = new();
    private string _clientDir;
    private CancellationTokenSource? _activeLogoCts;
    private SavedServerEntry? _boundLogoServer;
    private string? _boundLogoUrl;
    private int _logoRequestGeneration;
    private int _serverRefreshGeneration;
    private bool _isRelayoutingShell;
    private bool _isRelayoutingServerCards;
    private bool _isPlayButtonHovered;
    private bool _isPlayButtonPressed;
    private volatile bool _isClosingOrDisposed;
    private Icon? _ownedLauncherIcon;
    private IntPtr _launcherIconHandle;
    private SavedServerEntry? _selectedServer;
    private string _language = "en";
    private string? _pendingTicketUser;
    private string? _pendingTicket;
    private CancellationTokenSource? _updateCts;
    private bool _isUpdating;
    private bool _recoveryRequired;
    private string? _recoveryErrorMessage;
    private bool _isCachedNewsBadgeShown;
    private bool _isResumeButtonShown;

    /// <summary>
    /// Initializes a new instance of the <see cref="MainForm"/> class.
    /// </summary>
    /// <param name="joinRequest">Optional <c>hnmo://join?...</c> link from command line.</param>
    public MainForm(JoinRequest? joinRequest = null)
        : this(joinRequest, new ServerLogoLoader(), null, null, null, null, ownsLogoLoader: true)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MainForm"/> class with injected logo loader and portal HTTP client.
    /// </summary>
    /// <param name="joinRequest">Optional <c>hnmo://join?...</c> link from command line.</param>
    /// <param name="logoLoader">Logo loader instance used for server branding images.</param>
    /// <param name="httpClient">Optional HTTP client used for portal API requests.</param>
    public MainForm(JoinRequest? joinRequest, ServerLogoLoader logoLoader, HttpClient? httpClient = null)
        : this(joinRequest, logoLoader, httpClient, null, null, null, ownsLogoLoader: false)
    {
        ArgumentNullException.ThrowIfNull(logoLoader);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MainForm"/> class with an optional HTTP client and directory for testing.
    /// </summary>
    /// <param name="joinRequest">Optional <c>hnmo://join?...</c> link from command line.</param>
    /// <param name="httpClient">Optional externally owned HTTP client.</param>
    /// <param name="clientDirOverride">Optional client folder override for tests.</param>
    internal MainForm(JoinRequest? joinRequest, HttpClient? httpClient, string? clientDirOverride = null)
        : this(joinRequest, httpClient, clientDirOverride, null, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MainForm"/> class with optional test and update-relaunch context.
    /// </summary>
    /// <param name="joinRequest">Optional <c>hnmo://join?...</c> link from command line.</param>
    /// <param name="httpClient">Optional externally owned HTTP client.</param>
    /// <param name="clientDirOverride">Optional client folder override for tests.</param>
    /// <param name="relaunchServerKey">Optional non-secret server key restored after update runner relaunch.</param>
    /// <param name="relaunchSeason">Optional non-secret season id restored after update runner relaunch.</param>
    internal MainForm(
        JoinRequest? joinRequest,
        HttpClient? httpClient,
        string? clientDirOverride,
        string? relaunchServerKey,
        string? relaunchSeason)
        : this(
            joinRequest,
            httpClient is null ? new ServerLogoLoader() : new ServerLogoLoader(httpClient),
            httpClient,
            clientDirOverride,
            relaunchServerKey,
            relaunchSeason,
            ownsLogoLoader: true)
    {
    }

    private MainForm(
        JoinRequest? joinRequest,
        ServerLogoLoader logoLoader,
        HttpClient? httpClient,
        string? clientDirOverride,
        string? relaunchServerKey,
        string? relaunchSeason,
        bool ownsLogoLoader)
    {
        ArgumentNullException.ThrowIfNull(logoLoader);
        this.InitializeComponent();
        this._logoLoader = logoLoader;
        this._ownsLogoLoader = ownsLogoLoader;
        this._ownsHttpClient = httpClient is null;
        this._httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        this._downloadHttpClient = httpClient ?? ClientHostUpdater.CreateDownloadHttpClient();
        this._clientDir = string.IsNullOrWhiteSpace(clientDirOverride) ? HostProfileLoader.LauncherDirectory : clientDirOverride;
        var recovery = ClientUpdateTransactionStore.RecoverOnStartup(this._clientDir);
        this._recoveryRequired = recovery.RecoveryRequired;
        this._recoveryErrorMessage = recovery.Message;
        this.TryLoadLauncherIcon();
        this._hostProfile = HostProfileLoader.Load(this._clientDir);
        this._servers.AddRange(ServerCatalog.Load());

        if (this._hostProfile.Profile is not null)
        {
            ServerCatalog.UpsertFromHostProfile(this._servers, this._hostProfile.Profile);
        }

        SavedServerEntry? selected = null;
        if (joinRequest is not null)
        {
            selected = this.StageJoinRequest(joinRequest);
        }
        else
        {
            var restoreServerKey = !string.IsNullOrWhiteSpace(relaunchServerKey)
                ? relaunchServerKey
                : recovery.RelaunchServerKey;
            var restoreSeason = !string.IsNullOrWhiteSpace(relaunchSeason)
                ? relaunchSeason
                : recovery.RelaunchSeason;
            if (!string.IsNullOrWhiteSpace(restoreServerKey))
            {
                selected = this._servers.FirstOrDefault(x =>
                    string.Equals(x.Key, restoreServerKey, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(x.ServerId, restoreServerKey, StringComparison.OrdinalIgnoreCase));
                if (selected is not null && !string.IsNullOrWhiteSpace(restoreSeason))
                {
                    selected.SelectedSeason = restoreSeason;
                }
            }
        }

        this._bodyScrollHost.SizeChanged += (_, _) => this.RelayoutShellContent();
        this._heroPanel.SizeChanged += (_, _) => this.LayoutHeroActionsRow();
        this._heroActionsPanel.SizeChanged += (_, _) => this.LayoutHeroActionsRow();
        this._newsPreviewCard.SizeChanged += (_, _) => this.LayoutNewsHeaderRow();
        this._serverCardsPanel.SizeChanged += (_, _) => this.RelayoutServerCards();
        this._playButton.MouseEnter += (_, _) =>
        {
            this._isPlayButtonHovered = true;
            this._playButton.Invalidate();
        };
        this._playButton.MouseLeave += (_, _) =>
        {
            this._isPlayButtonHovered = false;
            this._isPlayButtonPressed = false;
            this._playButton.Invalidate();
        };
        this._playButton.MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                this._isPlayButtonPressed = true;
                this._playButton.Invalidate();
            }
        };
        this._playButton.MouseUp += (_, _) =>
        {
            this._isPlayButtonPressed = false;
            this._playButton.Invalidate();
        };
        this._playButton.GotFocus += (_, _) => this._playButton.Invalidate();
        this._playButton.LostFocus += (_, _) =>
        {
            this._isPlayButtonPressed = false;
            this._playButton.Invalidate();
        };
        this._playButton.EnabledChanged += (_, _) =>
        {
            if (!this._playButton.Enabled)
            {
                this._isPlayButtonHovered = false;
                this._isPlayButtonPressed = false;
            }

            this._playButton.Invalidate();
        };
        this.RefreshServerList(selected ?? this._servers.FirstOrDefault());
        this.ApplyLocalization();
        this.RelayoutShellContent();
        this.LayoutHeroActionsRow();
        this.LayoutNewsHeaderRow();
    }

    /// <summary>Gets a value indicating whether the password fallback row is currently expanded.</summary>
    public bool IsPasswordRowVisible => this._passwordRowPanel.Visible;

    /// <summary>Gets a value indicating whether the primary Play/Update/Retry button is enabled.</summary>
    public bool IsPlayButtonEnabled => this._playButton.Enabled;

    /// <summary>Gets the effective foreground color used when painting the Play button in its current state.</summary>
    public Color PlayButtonEffectiveForeColor => this._playButton.Enabled ? this._playButton.ForeColor : PlayButtonDisabledForeColor;

    /// <summary>Gets the current text shown in the transient status/progress label.</summary>
    public string ProgressLabelText => this._progressLabel.Text;

    /// <summary>Gets the localized developer credit shown in the launcher footer.</summary>
    public string DeveloperCreditText => this._developerCreditLabel.Text;

    /// <summary>Gets the configured client sizes of the primary and secondary action buttons for layout verification.</summary>
    public (Size PlaySize, Size SignInSize, Size RepairSize, Size ReportSize) ActionButtonSizes =>
        (this._playButton.Size, this._signInWebsiteButton.Size, this._repairButton.Size, this._reportProblemButton.Size);

    /// <summary>Gets the resolved V2 primary CTA mode for the currently selected server.</summary>
    public PrimaryCtaAction CurrentPrimaryCta => this.ResolveSelectedPrimaryCta(this._selectedServer);

    /// <summary>Gets the current text displayed on the unified primary CTA button.</summary>
    public string PrimaryButtonText => this._playButton.Text;

    /// <summary>Gets the current text displayed on the primary CTA button.</summary>
    public string PlayButtonText => this._playButton.Text;

    /// <summary>Gets the image currently displayed in the server logo box.</summary>
    public Image? CurrentServerLogoImage => this._serverLogoBox.Image;

    /// <summary>Gets a value indicating whether the offline cached-news badge is currently visible.</summary>
    public bool IsCachedNewsBadgeVisible => this._isCachedNewsBadgeShown;

    /// <summary>Gets a value indicating whether the hero quick-resume button is currently visible.</summary>
    public bool IsResumeButtonVisible => this._isResumeButtonShown;

    /// <summary>Gets the current resume button label text.</summary>
    public string ResumeButtonText => this._resumeButton.Text;

    /// <summary>Gets the currently rendered top news headline.</summary>
    public string VisibleNewsTitle => this._newsPreviewTitleLabel.Text;

    /// <summary>Gets the currently rendered hero status pill text.</summary>
    public string HeroBadgeText => this._heroBadgeLabel.Text;

    /// <summary>Gets or sets a value indicating whether modal MessageBox popups are suppressed during tests.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool SuppressMessageBoxesForTests { get; set; }

    /// <summary>Gets or sets a value indicating whether catalog refreshes skip writing user AppData during tests.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool SkipCatalogSaveForTests { get; set; }

    /// <summary>Gets or sets a value indicating whether update confirmation prompts auto-accept during tests.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool SkipConfirmUpdateForTests { get; set; }

    /// <summary>Gets or sets an optional test confirmation callback overriding <see cref="ConfirmClientUpdate"/>.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<SavedServerEntry, bool>? ConfirmUpdateOverrideForTests { get; set; }

    /// <summary>Gets or sets an optional test hook intercepting browser/website URL opens instead of launching a shell browser.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Action<string>? OpenUrlHookForTests { get; set; }

    /// <summary>Gets or sets an optional test hook intercepting actual game process launch after launch gates pass.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<SavedServerEntry, string?, string?, bool>? LaunchHookForTests { get; set; }

    /// <summary>Gets the count of launch attempts rejected by the central update/recovery launch gate (for tests).</summary>
    internal int LaunchBlockedCountForTests { get; private set; }

    /// <summary>Gets a value indicating whether an interrupted update rollback requires manual recovery.</summary>
    internal bool IsRecoveryRequired => this._recoveryRequired;

    /// <summary>Gets the last dialog message captured when <see cref="SuppressMessageBoxesForTests"/> is true.</summary>
    internal string? LastDialogMessageForTests { get; private set; }

    /// <summary>Gets or sets optional hub <c>latest.json</c> URL override for tests.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal string? HubLatestUrl { get; set; } = PakRepairAndUpdater.DefaultHubLatestUrl;

    /// <summary>Gets or sets optional trusted Ed25519 public key PEMs for tests.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal IReadOnlyList<byte[]>? TrustedPublicKeysPem { get; set; }

    /// <summary>Gets the number of decoded server logo bitmaps currently cached (for tests).</summary>
    internal int LogoCacheCountForTests => this._logoLoader.CachedCount;

    /// <summary>Gets the count of in-flight logo bitmaps disposed safely because the form closed during load (for tests).</summary>
    internal int DiscardedBitmapsAfterDisposeForTests { get; private set; }

    /// <summary>Gets the currently selected server entry, if any.</summary>
    internal SavedServerEntry? SelectedServer => this._selectedServer;

    /// <summary>Gets the combined list of saved and deduplicated LAN-discovered servers.</summary>
    internal IReadOnlyList<SavedServerEntry> DisplayedServers
    {
        get
        {
            var combined = new List<SavedServerEntry>(this._servers.Count + this._lanServers.Count);
            combined.AddRange(this._servers);
            foreach (var lan in this._lanServers)
            {
                if (!this._servers.Any(s => AreSameServer(s, lan)))
                {
                    combined.Add(lan);
                }
            }

            return combined;
        }
    }

    /// <summary>Gets a value indicating whether the permanent credit &amp; disclaimer footer is visible.</summary>
    public bool IsCreditFooterVisible =>
        this._creditFooterPanel.Visible && this._developerCreditLabel.Visible && this._creditFooterLabel.Visible && this._creditFooterPanel.Height > 0;

    /// <summary>Gets the current localized credit &amp; disclaimer footer text.</summary>
    public string CreditFooterText => $"{this._developerCreditLabel.Text}{this._creditFooterLabel.Text}";

    /// <summary>Gets the realm button labels currently displayed for the selected server.</summary>
    public IReadOnlyList<string> RealmChipTextsForTests =>
        this._realmChipsPanel.Controls.OfType<Button>().Select(b => b.Text).ToArray();

    /// <summary>Applies a host server brand entry directly for launcher tests.</summary>
    /// <param name="server">The host server entry to select and display.</param>
    public void ApplyHostServerBrandForTests(SavedServerEntry server)
    {
        ArgumentNullException.ThrowIfNull(server);
        this._servers.Clear();
        this._servers.Add(server);
        this.RefreshServerList(server);
    }
    /// <summary>Selects the language (<c>en</c> or <c>vi</c>) and updates all labels.</summary>
    /// <param name="language">Language code (<c>en</c> or <c>vi</c>).</param>
    public void SetLanguage(string language)
    {
        this._language = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase) ? "vi" : "en";
        this.ClearTransientProgress();
        this.ApplyLocalization();
    }

    /// <summary>Displays a transient status message in the progress label.</summary>
    /// <param name="message">Status text to show while an operation is active.</param>
    public void SetTransientProgress(string message)
    {
        this._progressLabel.Text = message;
        this._progressLabel.Visible = !string.IsNullOrEmpty(message);
    }

    /// <summary>Clears any transient progress text and hides the progress bar.</summary>
    public void ClearTransientProgress()
    {
        this._updateProgressBar.Visible = false;
        this._updateProgressBar.Value = 0;
        this._progressLabel.Text = string.Empty;
        this._progressLabel.Visible = false;
    }

    /// <summary>Applies an <c>hnmo://join?...</c> request forwarded from another launcher invocation.</summary>
    /// <param name="joinRequest">The parsed join request.</param>
    public void ReceiveExternalJoinRequest(JoinRequest joinRequest)
    {
        var selected = this.StageJoinRequest(joinRequest);
        this.RefreshServerList(selected);
        if (this.WindowState == FormWindowState.Minimized)
        {
            this.WindowState = FormWindowState.Normal;
        }

        this.Activate();
        _ = this.HandleJoinedServerAsync(selected);
    }

    /// <summary>Builds the default offline season list including Classic 0.97d when live metadata is unavailable.</summary>
    /// <param name="basePort">Primary connect server port.</param>
    /// <returns>The ordered list of fallback realms (<c>s6</c>, <c>s9</c>, <c>classic</c>).</returns>
    internal static IReadOnlyList<ServerSeasonOption> BuildOfflineFallbackSeasons(int basePort = 44406)
    {
        var effectiveBase = basePort is >= 1 and <= 65535 ? basePort : 44406;
        var s9Port = effectiveBase + 100 <= 65535 ? effectiveBase + 100 : 44506;
        var classicPort = effectiveBase + 300 <= 65535 ? effectiveBase + 300 : 44706;
        return new List<ServerSeasonOption>
        {
            new() { Id = "s6", Name = "Season 6.3", Port = effectiveBase, Online = true },
            new() { Id = "s9", Name = "Season 9", Port = s9Port, Online = true },
            new() { Id = "classic", Name = "Classic 0.97d", Port = classicPort, Online = true },
        };
    }

    /// <summary>Builds the Play-in-Browser target URL carrying the selected season query parameter.</summary>
    /// <param name="websiteUrl">Server portal base URL.</param>
    /// <param name="selectedSeason">Currently selected season id.</param>
    /// <returns>Target portal URL ending with <c>#play</c>.</returns>
    internal static string BuildPlayInBrowserUrl(string websiteUrl, string? selectedSeason)
    {
        var season = string.IsNullOrWhiteSpace(selectedSeason) ? "s6" : selectedSeason.Trim();
        return $"{websiteUrl.TrimEnd('/')}/account.html?from=launcher&season={Uri.EscapeDataString(season)}#play";
    }

    /// <summary>Selects a server entry and refreshes bindings (used by tests and card clicks).</summary>
    /// <param name="entry">The server to select.</param>
    internal void SelectServer(SavedServerEntry entry) =>
        this.SelectServer(entry, refreshDetails: !this.SuppressMessageBoxesForTests);

    /// <summary>Selects a server entry, updates bindings, and optionally refreshes metadata from <c>launcher-info</c>.</summary>
    /// <param name="entry">The server to select.</param>
    /// <param name="refreshDetails">Whether to trigger an asynchronous <c>launcher-info</c> refresh.</param>
    internal void SelectServer(SavedServerEntry entry, bool refreshDetails)
    {
        if (this._isUpdating)
        {
            return;
        }

        this._serverRefreshGeneration++;
        this.ClearTransientProgress();
        this._selectedServer = entry;
        this.RebuildServerCards();
        this.BindSelectedServer();
        this.LayoutNewsHeaderRow();
        this.LayoutHeroActionsRow();
        if (this._selectedServer is { LogoUrl.Length: > 0 } sel
            && !this._logoLoader.TryGetCached(sel.LogoUrl!, out _))
        {
            _ = this.LoadServerLogoAsync(sel);
        }

        if (refreshDetails && (!string.IsNullOrWhiteSpace(entry.WebsiteUrl) || entry.IsLanDiscovered))
        {
            _ = this.RefreshServerDetailsAsync(entry);
        }
    }

    /// <summary>Replaces the in-memory server list and selects an entry (for tests without persisting AppData).</summary>
    /// <param name="servers">Entries to load into the list.</param>
    /// <param name="selectedIndex">Index to select.</param>
    public void SetServersForTest(IEnumerable<SavedServerEntry> servers, int selectedIndex = 0)
    {
        this._servers.Clear();
        this._servers.AddRange(servers);
        var selected = selectedIndex >= 0 && selectedIndex < this._servers.Count ? this._servers[selectedIndex] : null;
        this.RefreshServerList(selected);
    }

    /// <summary>Overrides the client installation folder inspected for local version checks (for tests).</summary>
    /// <param name="clientDirectory">Directory containing local client version files.</param>
    public void SetClientDirectoryForTest(string clientDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientDirectory);
        this._clientDir = Path.GetFullPath(clientDirectory);
        this.RefreshRecoveryStateFromDisk();
        this.BindSelectedServer();
    }

    /// <summary>Refreshes a server entry without writing user AppData (for tests).</summary>
    /// <param name="entry">Entry to refresh.</param>
    /// <returns>Completion task for portal metadata refresh (logo load runs in background).</returns>
    public Task RefreshServerDetailsInMemoryAsync(SavedServerEntry entry) =>
        this.RefreshServerDetailsAsync(entry, saveCatalog: false);

    /// <summary>Adds or updates server entries in memory for tests without touching persistent disk catalog.</summary>
    internal void SetTestServers(IEnumerable<SavedServerEntry> savedServers, IEnumerable<SavedServerEntry>? lanServers = null)
    {
        this._servers.Clear();
        this._servers.AddRange(savedServers);
        this._lanServers.Clear();
        if (lanServers is not null)
        {
            this._lanServers.AddRange(lanServers);
        }

        this.RefreshServerList(this.DisplayedServers.FirstOrDefault());
    }

    /// <summary>Executes client update flow directly for integration tests.</summary>
    internal Task<bool> RunClientUpdateForTestsAsync(SavedServerEntry entry) => this.RunClientUpdateAsync(entry);

    /// <summary>Executes primary CTA flow directly for integration tests.</summary>
    internal Task ExecutePrimaryCtaForTestsAsync(SavedServerEntry entry) => this.ExecutePrimaryCtaAsync(entry);

    /// <summary>Executes the joined-server / one-click / IPC flow directly for integration tests.</summary>
    internal Task HandleJoinedServerForTestsAsync(SavedServerEntry entry) => this.HandleJoinedServerAsync(entry);

    /// <summary>Executes server card click handler directly for navigation lock tests.</summary>
    internal void OnServerCardClickedForTests(SavedServerEntry entry) => this.OnServerCardClicked(entry);

    /// <summary>Cancels any in-flight update or repair transaction for cancellation tests.</summary>
    internal void CancelActiveUpdateForTests()
    {
        try
        {
            this._updateCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>Executes repair flow directly for integration tests.</summary>
    internal Task RepairForTestsAsync() => this.RepairAsync();

    /// <summary>Executes server logo fetch directly for lifecycle race tests.</summary>
    internal Task LoadServerLogoForTestsAsync(SavedServerEntry entry) => this.LoadServerLogoAsync(entry);

    /// <summary>Clamps window MinimumSize and Size to stay inside the target working area while keeping scrollable body access.</summary>
    internal void ApplyResponsiveBounds(Rectangle workingArea, bool clampPosition = false)
    {
        if (workingArea.Width <= 0 || workingArea.Height <= 0)
        {
            return;
        }

        var scale = Math.Max(1F, this.DeviceDpi / 96F);
        var baseMinW = (int)Math.Round(760F * scale);
        var baseMinH = (int)Math.Round(420F * scale);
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

        this.RelayoutShellContent();
        this.LayoutNewsHeaderRow();
    }

    /// <summary>Clamps bounds cleanly to the active screen working area on initial load.</summary>
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        this.ApplyResponsiveBounds(Screen.FromControl(this).WorkingArea, clampPosition: this.StartPosition != FormStartPosition.Manual);
    }

    /// <summary>Re-clamps responsive bounds when moving to a display with a different DPI scale factor.</summary>
    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        this.ApplyResponsiveBounds(Screen.FromControl(this).WorkingArea, clampPosition: false);
    }

    /// <summary>Builds the Mock-up V2 Support modal content without blocking tests.</summary>
    internal Form CreateSupportDialog()
    {
        var dialog = this.ConfigureResponsiveModalDialog(new Form
        {
            Width = 460,
            Height = 420,
            BackColor = BgWindow,
            ForeColor = TextLight,
            Font = new Font("Segoe UI", 9.5F),
            Text = LauncherLocalization.Get("ClientSupportTitle", this._language),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
        });

        var scrollHost = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = BgWindow,
        };
        var stack = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Padding = new Padding(18, 16, 18, 16),
            Margin = Padding.Empty,
            BackColor = BgWindow,
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        stack.Controls.Add(this.BuildModalActionCard(
            LauncherLocalization.Get("RepairFiles", this._language),
            LauncherLocalization.Get("RepairFilesDetail", this._language),
            () =>
            {
                dialog.Close();
                this.RepairButtonClick(this, EventArgs.Empty);
            }));

        stack.Controls.Add(this.BuildModalActionCard(
            LauncherLocalization.Get("ReportProblem", this._language),
            LauncherLocalization.Get("ReportProblemDetail", this._language),
            () =>
            {
                dialog.Close();
                this.ReportProblemButtonClick(this, EventArgs.Empty);
            }));

        var s = this._selectedServer;
        if (s is not null)
        {
            var links = new List<(string Label, string Url)>();
            if (!string.IsNullOrWhiteSpace(s.Support.WebsiteUrl))
            {
                links.Add(("Website", s.Support.WebsiteUrl));
            }

            if (!string.IsNullOrWhiteSpace(s.Support.DiscordUrl))
            {
                links.Add(("Discord", s.Support.DiscordUrl));
            }

            if (!string.IsNullOrWhiteSpace(s.Support.ZaloUrl))
            {
                links.Add(("Zalo", s.Support.ZaloUrl));
            }

            if (!string.IsNullOrWhiteSpace(s.Support.FacebookUrl))
            {
                links.Add(("Facebook", s.Support.FacebookUrl));
            }

            if (links.Count > 0)
            {
                var linksHeader = new Label
                {
                    Dock = DockStyle.Fill,
                    AutoSize = true,
                    Margin = new Padding(0, 8, 0, 4),
                    ForeColor = TextMuted,
                    Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                    Text = LauncherLocalization.Get("CommunitySupportLinks", this._language),
                    UseMnemonic = false,
                };
                stack.Controls.Add(linksHeader);

                var linkFlow = new FlowLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    WrapContents = true,
                    BackColor = BgWindow,
                    Margin = new Padding(0, 0, 0, 8),
                };

                foreach (var (label, url) in links)
                {
                    var linkBtn = new Button
                    {
                        AutoSize = true,
                        AutoSizeMode = AutoSizeMode.GrowAndShrink,
                        MinimumSize = new Size(0, 30),
                        Padding = new Padding(10, 4, 10, 4),
                        Margin = new Padding(0, 0, 8, 6),
                        FlatStyle = FlatStyle.Flat,
                        BackColor = BgButton,
                        ForeColor = TextLight,
                        Text = $"{label} ›",
                        UseMnemonic = false,
                        UseVisualStyleBackColor = false,
                        Cursor = Cursors.Hand,
                    };
                    linkBtn.FlatAppearance.BorderColor = BorderMuted;
                    linkBtn.FlatAppearance.BorderSize = 1;
                    linkBtn.Click += (_, _) => OpenUrlSafely(url);
                    linkFlow.Controls.Add(linkBtn);
                }

                stack.Controls.Add(linkFlow);
            }
        }

        // Collapsible advanced password fallback backed by DPAPI
        var pwdToggleBtn = new Button
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            Height = 34,
            Margin = new Padding(0, 4, 0, 4),
            FlatStyle = FlatStyle.Flat,
            BackColor = BgCard,
            ForeColor = TextMuted,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(10, 0, 10, 0),
            Text = LauncherLocalization.Get(this._passwordRowPanel.Visible ? "HidePasswordLogin" : "UsePasswordInstead", this._language),
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
        };
        pwdToggleBtn.FlatAppearance.BorderColor = BorderMuted;
        pwdToggleBtn.FlatAppearance.BorderSize = 1;

        var pwdPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 3,
            BackColor = BgInner,
            Padding = new Padding(10),
            Visible = this._passwordRowPanel.Visible,
            Margin = new Padding(0, 0, 0, 8),
        };
        pwdPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pwdPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        var userLbl = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 8, 4), ForeColor = TextMuted, Text = LauncherLocalization.Get("Username", this._language) };
        var userBox = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 6), BackColor = BgWindow, ForeColor = TextLight, Text = this._usernameTextBox.Text };
        var passLbl = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 8, 4), ForeColor = TextMuted, Text = LauncherLocalization.Get("Password", this._language) };
        var passBox = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 6), BackColor = BgWindow, ForeColor = TextLight, UseSystemPasswordChar = true, Text = this._passwordTextBox.Text };
        var remCheck = new CheckBox { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 2, 0, 0), ForeColor = TextLight, Text = LauncherLocalization.Get("RememberMe", this._language), Checked = this._rememberMeCheckBox.Checked };

        userBox.TextChanged += (_, _) => this._usernameTextBox.Text = userBox.Text;
        passBox.TextChanged += (_, _) => this._passwordTextBox.Text = passBox.Text;
        remCheck.CheckedChanged += (_, _) => this._rememberMeCheckBox.Checked = remCheck.Checked;

        pwdPanel.Controls.Add(userLbl, 0, 0);
        pwdPanel.Controls.Add(userBox, 1, 0);
        pwdPanel.Controls.Add(passLbl, 0, 1);
        pwdPanel.Controls.Add(passBox, 1, 1);
        pwdPanel.Controls.Add(remCheck, 1, 2);
        pwdToggleBtn.Click += (_, _) =>
        {
            this._passwordRowPanel.Visible = !this._passwordRowPanel.Visible;
            pwdPanel.Visible = this._passwordRowPanel.Visible;
            pwdToggleBtn.Text = LauncherLocalization.Get(
                this._passwordRowPanel.Visible ? "HidePasswordLogin" : "UsePasswordInstead",
                this._language);
        };

        stack.Controls.Add(pwdToggleBtn);
        stack.Controls.Add(pwdPanel);

        var closeBtn = new Button
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(100, 32),
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 8, 0, 0),
            Padding = new Padding(12, 4, 12, 4),
            FlatStyle = FlatStyle.Flat,
            BackColor = BgButton,
            ForeColor = TextLight,
            Text = LauncherLocalization.Get("Close", this._language),
            DialogResult = DialogResult.OK,
            UseVisualStyleBackColor = false,
        };
        closeBtn.FlatAppearance.BorderColor = BorderMuted;
        closeBtn.FlatAppearance.BorderSize = 1;
        stack.Controls.Add(closeBtn);

        scrollHost.Controls.Add(stack);
        dialog.Controls.Add(scrollHost);
        dialog.CancelButton = closeBtn;
        return dialog;
    }

    /// <summary>Builds the Mock-up V2 <c>⋯</c> Server List Actions modal without blocking tests.</summary>
    internal Form CreateServerMenuDialog()
    {
        var dialog = this.ConfigureResponsiveModalDialog(new Form
        {
            Width = 420,
            Height = 276,
            BackColor = BgWindow,
            ForeColor = TextLight,
            Font = new Font("Segoe UI", 9.5F),
            Text = LauncherLocalization.Get("ServerListActionsTitle", this._language),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
        });

        var scrollHost = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = BgWindow,
        };
        var stack = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Padding = new Padding(18, 16, 18, 16),
            Margin = Padding.Empty,
            BackColor = BgWindow,
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        stack.Controls.Add(this.BuildModalActionCard(
            LauncherLocalization.Get("AddServerShort", this._language),
            LauncherLocalization.Get("AddServerDetail", this._language),
            () =>
            {
                dialog.Close();
                this.ShowAddServerPrompt();
            }));

        stack.Controls.Add(this.BuildModalActionCard(
            LauncherLocalization.Get("ScanLan", this._language),
            LauncherLocalization.Get("ScanLanDetail", this._language),
            () =>
            {
                dialog.Close();
                _ = this.DiscoverLanServersAsync();
            }));

        var closeBtn = new Button
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(100, 32),
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 8, 0, 0),
            Padding = new Padding(12, 4, 12, 4),
            FlatStyle = FlatStyle.Flat,
            BackColor = BgButton,
            ForeColor = TextLight,
            Text = LauncherLocalization.Get("Close", this._language),
            DialogResult = DialogResult.Cancel,
            UseVisualStyleBackColor = false,
        };
        closeBtn.FlatAppearance.BorderColor = BorderMuted;
        closeBtn.FlatAppearance.BorderSize = 1;
        stack.Controls.Add(closeBtn);

        scrollHost.Controls.Add(stack);
        dialog.Controls.Add(scrollHost);
        dialog.CancelButton = closeBtn;
        return dialog;
    }

    /// <summary>Builds the Mock-up V2 full News feed modal without blocking tests.</summary>
    internal Form CreateNewsModal(SavedServerEntry s)
    {
        var dialog = this.ConfigureResponsiveModalDialog(new Form
        {
            Width = 540,
            Height = 460,
            BackColor = BgWindow,
            ForeColor = TextLight,
            Font = new Font("Segoe UI", 9.5F),
            Text = $"{s.Name} — {LauncherLocalization.Get("ServerNews", this._language)}",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
        });

        var scrollHost = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = BgWindow,
        };
        var stack = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Padding = new Padding(18, 16, 18, 16),
            Margin = Padding.Empty,
            BackColor = BgWindow,
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        var notices = s.GetEffectiveNotices();
        if (string.Equals(s.Status, "offline", StringComparison.OrdinalIgnoreCase) && notices.Count > 0)
        {
            var offlineBanner = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                BackColor = Color.FromArgb(42, 36, 22),
                ForeColor = Gold,
                Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(10, 6, 10, 6),
                Margin = new Padding(0, 0, 0, 10),
                Text = LauncherLocalization.Get("SavedFromLastConnection", this._language),
                UseMnemonic = false,
            };
            stack.Controls.Add(offlineBanner);
        }

        if (notices.Count == 0)
        {
            stack.Controls.Add(new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                Padding = new Padding(0, 6, 0, 6),
                ForeColor = TextMuted,
                Text = LauncherLocalization.Get("NoNews", this._language),
                UseMnemonic = false,
            });
        }
        else
        {
            foreach (var notice in notices)
            {
                var card = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    ColumnCount = 1,
                    RowCount = 3,
                    BackColor = BgCard,
                    Padding = new Padding(14, 10, 14, 12),
                    Margin = new Padding(0, 0, 0, 10),
                };
                card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                card.Paint += this.CardBorderPaint;
                card.SizeChanged += (_, _) => card.Invalidate();

                var headerRow = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    ColumnCount = 2,
                    RowCount = 1,
                    Margin = new Padding(0, 0, 0, 6),
                    Padding = Padding.Empty,
                    BackColor = BgCard,
                };
                headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

                var kindLbl = new Label
                {
                    AutoSize = true,
                    Anchor = AnchorStyles.Left,
                    Margin = new Padding(0, 0, 8, 0),
                    Padding = new Padding(6, 2, 6, 2),
                    BackColor = BgInner,
                    ForeColor = Gold,
                    Font = new Font("Segoe UI", 7.5F, FontStyle.Bold),
                    Text = notice.GetKind(this._language),
                    UseMnemonic = false,
                };

                var timeLbl = new Label
                {
                    Dock = DockStyle.Fill,
                    AutoSize = true,
                    Margin = Padding.Empty,
                    ForeColor = TextMuted,
                    Font = new Font("Segoe UI", 8F),
                    TextAlign = ContentAlignment.MiddleRight,
                    Text = FormatNoticeTime(notice.PublishedAt),
                    UseMnemonic = false,
                };
                headerRow.Controls.Add(kindLbl, 0, 0);
                headerRow.Controls.Add(timeLbl, 1, 0);

                var titleLbl = new Label
                {
                    Dock = DockStyle.Fill,
                    AutoSize = true,
                    Margin = new Padding(0, 0, 0, 4),
                    ForeColor = TextLight,
                    Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                    Text = notice.GetTitle(this._language),
                    UseMnemonic = false,
                };

                var summaryText = notice.GetSummary(this._language);
                card.Controls.Add(headerRow, 0, 0);
                card.Controls.Add(titleLbl, 0, 1);
                if (!string.IsNullOrWhiteSpace(summaryText))
                {
                    var summaryLbl = new Label
                    {
                        Dock = DockStyle.Fill,
                        AutoSize = true,
                        Margin = Padding.Empty,
                        ForeColor = TextMuted,
                        Font = new Font("Segoe UI", 8.5F),
                        Text = summaryText,
                        UseMnemonic = false,
                    };
                    card.Controls.Add(summaryLbl, 0, 2);
                }

                stack.Controls.Add(card);
            }
        }

        var closeBtn = new Button
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(100, 32),
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 8, 0, 0),
            Padding = new Padding(12, 4, 12, 4),
            FlatStyle = FlatStyle.Flat,
            BackColor = BgButton,
            ForeColor = TextLight,
            Text = LauncherLocalization.Get("Close", this._language),
            DialogResult = DialogResult.Cancel,
            UseVisualStyleBackColor = false,
        };
        closeBtn.FlatAppearance.BorderColor = BorderMuted;
        closeBtn.FlatAppearance.BorderSize = 1;
        stack.Controls.Add(closeBtn);

        scrollHost.Controls.Add(stack);
        dialog.Controls.Add(scrollHost);
        dialog.CancelButton = closeBtn;
        return dialog;
    }

    /// <inheritdoc />
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        this.RelayoutShellContent();
        if (this._hostProfile.Status == HostProfileStatus.Invalid)
        {
            this.ShowMessageBoxOrCapture(
                $"The server profile can't be used:{Environment.NewLine}{this._hostProfile.Error}",
                "Invalid server profile",
                MessageBoxIcon.Error);
        }

        if (this._recoveryRequired)
        {
            this.ShowMessageBoxOrCapture(
                this._recoveryErrorMessage ?? LauncherLocalization.Get("RecoveryRequiredMsg", this._language),
                LauncherLocalization.Get("UpdateConfirmTitle", this._language),
                MessageBoxIcon.Warning);
        }

        if (this._pendingTicket is not null && this._selectedServer is { } joined)
        {
            _ = this.HandleJoinedServerAsync(joined);
        }

        _ = this.RefreshSelectedAndDiscoverLanAsync();
    }

    /// <inheritdoc />
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        this.CleanupNativeAndAsyncResources(disposing: true);
        base.OnFormClosed(e);
    }

    private void CleanupNativeAndAsyncResources(bool disposing)
    {
        this._isClosingOrDisposed = true;
        if (this._launcherIconHandle != IntPtr.Zero)
        {
            DestroyIcon(this._launcherIconHandle);
            this._launcherIconHandle = IntPtr.Zero;
        }

        if (!disposing)
        {
            return;
        }

        try
        {
            this._updateCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        this.CancelActiveLogoLoad();
        try
        {
            this._lifetimeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            this._lifetimeCts.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }

        this._pendingTicket = null;
        this._pendingTicketUser = null;
        if (this._serverLogoBox is not null && !this._serverLogoBox.IsDisposed)
        {
            var activeImage = this._serverLogoBox.Image;
            this._serverLogoBox.Image = null;
            if (activeImage is not null && !this._logoLoader.ContainsBitmap(activeImage))
            {
                activeImage.Dispose();
            }
        }

        if (this._ownsLogoLoader)
        {
            this._logoLoader.Dispose();
        }

        this._ownedLauncherIcon?.Dispose();
        this._ownedLauncherIcon = null;

        if (this._ownsHttpClient)
        {
            this._httpClient.Dispose();
            this._downloadHttpClient.Dispose();
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static bool AreSameServer(SavedServerEntry a, SavedServerEntry b)
    {
        if (!string.IsNullOrWhiteSpace(a.ServerId) && !string.IsNullOrWhiteSpace(b.ServerId))
        {
            return string.Equals(a.ServerId, b.ServerId, StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase) && a.Port == b.Port;
    }

    private static string FormatNoticeTime(string? publishedAt)
    {
        if (string.IsNullOrWhiteSpace(publishedAt))
        {
            return string.Empty;
        }

        return DateTimeOffset.TryParse(publishedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed.ToLocalTime().ToString("MMM d, HH:mm", CultureInfo.InvariantCulture)
            : publishedAt.Trim();
    }

    private static void OpenUrlSafely(string target)
    {
        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // Ignore in headless environments.
        }
    }

    private static Bitmap BuildMonogramLogo(string serverName)
    {
        var bmp = new Bitmap(46, 46);
        using var g = Graphics.FromImage(bmp);
        g.Clear(BgInner);
        using var brush = new SolidBrush(Gold);
        g.FillRectangle(brush, 2, 2, 42, 42);

        var words = serverName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var initials = words.Length >= 2
            ? $"{char.ToUpperInvariant(words[0][0])}{char.ToUpperInvariant(words[1][0])}"
            : serverName.Length >= 2
                ? serverName[..2].ToUpperInvariant()
                : serverName.Length == 1
                    ? serverName.ToUpperInvariant()
                    : "HN";

        using var font = new Font("Segoe UI", 14F, FontStyle.Bold);
        using var textBrush = new SolidBrush(DarkInk);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(initials, font, textBrush, new RectangleF(0, 0, 46, 46), sf);
        return bmp;
    }

    private Control BuildModalActionCard(string title, string detail, Action onClick)
    {
        var card = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = BgCard,
            Padding = new Padding(14, 10, 14, 10),
            Margin = new Padding(0, 0, 0, 10),
            Cursor = Cursors.Hand,
        };
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        card.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        card.Paint += this.CardBorderPaint;
        card.SizeChanged += (_, _) => card.Invalidate();

        var titleLbl = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            Margin = new Padding(0, 0, 8, 2),
            ForeColor = TextLight,
            Font = new Font("Segoe UI", 10F, FontStyle.Bold),
            Text = title,
            UseMnemonic = false,
            Cursor = Cursors.Hand,
        };
        var detailLbl = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            Margin = new Padding(0, 0, 8, 0),
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 8.5F),
            Text = detail,
            UseMnemonic = false,
            Cursor = Cursors.Hand,
        };
        var chevronLbl = new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Margin = Padding.Empty,
            ForeColor = TextMuted,
            Font = new Font("Segoe UI", 12F, FontStyle.Bold),
            Text = "›",
            UseMnemonic = false,
            Cursor = Cursors.Hand,
        };

        void HandleClick(object? _, EventArgs __) => onClick();
        card.Click += HandleClick;
        titleLbl.Click += HandleClick;
        detailLbl.Click += HandleClick;
        chevronLbl.Click += HandleClick;

        card.Controls.Add(titleLbl, 0, 0);
        card.Controls.Add(detailLbl, 0, 1);
        card.Controls.Add(chevronLbl, 1, 0);
        card.SetRowSpan(chevronLbl, 2);
        return card;
    }

    private SavedServerEntry StageJoinRequest(JoinRequest joinRequest)
    {
        var sanitized = joinRequest with { Ticket = null, Username = null };
        var selected = ServerCatalog.UpsertFromJoin(this._servers, sanitized);
        ServerCatalog.Save(this._servers);
        if (!string.IsNullOrWhiteSpace(joinRequest.Ticket) && !string.IsNullOrWhiteSpace(joinRequest.Username))
        {
            this._pendingTicketUser = joinRequest.Username;
            this._pendingTicket = joinRequest.Ticket;
        }

        return selected;
    }

    private async Task HandleJoinedServerAsync(SavedServerEntry entry)
    {
        await this.RefreshServerDetailsAsync(entry).ConfigureAwait(true);
        if (this.IsDisposed || this._isClosingOrDisposed)
        {
            return;
        }

        if (this._pendingTicket is { Length: > 0 } ticket && this._pendingTicketUser is { Length: > 0 } user)
        {
            if (!await this.EnsureUpdateClearedBeforeLaunchAsync(entry).ConfigureAwait(true))
            {
                return;
            }

            this._pendingTicket = null;
            this._pendingTicketUser = null;
            var launchTicket = ticket;
            if (!string.IsNullOrWhiteSpace(entry.WebsiteUrl))
            {
                var (ok, gameTicket, errorMsg) = await this.RedeemDesktopTicketAsync(entry, user, ticket).ConfigureAwait(true);
                if (!ok || string.IsNullOrWhiteSpace(gameTicket))
                {
                    this.ShowMessageBoxOrCapture(
                        errorMsg ?? "Sign-in ticket rejected.",
                        LauncherLocalization.Get("AppTitle", this._language),
                        MessageBoxIcon.Warning);
                    return;
                }

                launchTicket = gameTicket;
            }

            this.LaunchGameForServer(entry, user, launchTicket);
        }
    }

    private async Task<(bool Ok, string? GameTicket, string? ErrorMessage)> RedeemDesktopTicketAsync(
        SavedServerEntry entry,
        string loginName,
        string ticket)
    {
        try
        {
            var redeemUri = new Uri(new Uri(entry.WebsiteUrl!.TrimEnd('/') + "/"), "portal/desktop-ticket/redeem");
            var payload = System.Text.Json.JsonSerializer.Serialize(new
            {
                loginName,
                ticket,
                serverId = string.IsNullOrWhiteSpace(entry.ServerId) ? "default" : entry.ServerId,
                season = string.IsNullOrWhiteSpace(entry.SelectedSeason) ? "s6" : entry.SelectedSeason,
            });
            using var content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json");
            using var response = await this._httpClient.PostAsync(redeemUri, content).ConfigureAwait(true);
            var body = await response.Content.ReadAsStringAsync().ConfigureAwait(true);
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (response.IsSuccessStatusCode && root.TryGetProperty("gameTicket", out var gt) && !string.IsNullOrWhiteSpace(gt.GetString()))
            {
                return (true, gt.GetString(), null);
            }

            var msgProp = string.Equals(this._language, "vi", StringComparison.OrdinalIgnoreCase) ? "messageVi" : "messageEn";
            var msg = root.TryGetProperty(msgProp, out var m) ? m.GetString() : null;
            return (false, null, msg);
        }
        catch (Exception)
        {
            return (false, null, null);
        }
    }

    private void TryLoadLauncherIcon()
    {
        try
        {
            var icoPath = Path.Combine(HostProfileLoader.LauncherDirectory, "HNMO.ico");
            if (File.Exists(icoPath))
            {
                this.Icon = new Icon(icoPath);
                return;
            }

            var pngPath = Path.Combine(HostProfileLoader.LauncherDirectory, "HNMOIcon.png");
            if (File.Exists(pngPath))
            {
                using var bmp = new Bitmap(pngPath);
                this._launcherIconHandle = bmp.GetHicon();
                this._ownedLauncherIcon = Icon.FromHandle(this._launcherIconHandle);
                this.Icon = this._ownedLauncherIcon;
            }
        }
        catch (Exception)
        {
            // Keep default icon if file is missing or unreadable.
        }
    }

    private async Task RefreshSelectedAndDiscoverLanAsync()
    {
        var lanTask = this.DiscoverLanServersAsync();
        if (this._selectedServer is { } current)
        {
            await this.RefreshServerDetailsAsync(current).ConfigureAwait(true);
        }

        await lanTask.ConfigureAwait(true);
    }

    private async Task DiscoverLanServersAsync()
    {
        try
        {
            var found = await LanServerDiscovery.DiscoverAsync().ConfigureAwait(true);
            this._lanServers.Clear();
            this._lanServers.AddRange(found);
            this.RebuildServerCards();
            this.BindSelectedServer();
        }
        catch (Exception)
        {
            // Ignore LAN discovery errors when socket is unavailable.
        }
    }

    internal Task RefreshServerDetailsAsync(SavedServerEntry entry) =>
        this.RefreshServerDetailsAsync(entry, saveCatalog: true);

    private async Task RefreshServerDetailsAsync(SavedServerEntry entry, bool saveCatalog)
    {
        if (this._isClosingOrDisposed || this.IsDisposed || this.Disposing)
        {
            return;
        }

        CancellationToken ct;
        try
        {
            ct = this._lifetimeCts.Token;
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        var generation = ++this._serverRefreshGeneration;
        bool IsCurrentRefresh() =>
            !this._isClosingOrDisposed
            && !this.IsDisposed
            && !this.Disposing
            && !ct.IsCancellationRequested
            && generation == this._serverRefreshGeneration
            && ReferenceEquals(this._selectedServer, entry);

        ServerCatalog.SynchronizeSelectedSeasonPort(entry);
        var initialPort = entry.Port;
        var pingTask = ServerCatalog.MeasurePingAsync(entry.Host, entry.Port, ct);
        SavedServerEntry? live = null;
        var fetchedLive = false;
        if (!string.IsNullOrWhiteSpace(entry.WebsiteUrl))
        {
            try
            {
                live = await ServerCatalog.FetchLauncherInfoAsync(this._httpClient, entry.WebsiteUrl!, ct).ConfigureAwait(true);
                fetchedLive = live is not null;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                fetchedLive = false;
            }
        }

        int? pingMs = null;
        try
        {
            pingMs = await pingTask.ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }

        if (!IsCurrentRefresh())
        {
            return;
        }

        entry.PingMs = pingMs;
        if (fetchedLive && live is not null)
        {
            ServerCatalog.ApplyLauncherInfo(entry, live);
        }
        else if (string.IsNullOrWhiteSpace(entry.WebsiteUrl))
        {
            entry.Status = entry.PingMs.HasValue ? "online" : "offline";
        }
        else if (!entry.PingMs.HasValue)
        {
            // Preserve cached news/notices while transitioning unreachable HTTP/TCP servers to offline.
            entry.Status = "offline";
        }

        if (entry.Port != initialPort)
        {
            try
            {
                var updatedPing = await ServerCatalog.MeasurePingAsync(entry.Host, entry.Port, ct).ConfigureAwait(true);
                if (!IsCurrentRefresh())
                {
                    return;
                }

                entry.PingMs = updatedPing;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
        }

        if (saveCatalog && !this.SkipCatalogSaveForTests)
        {
            ServerCatalog.Save(this._servers);
        }

        this.RebuildServerCards();
        this.BindSelectedServer();
        this.LayoutNewsHeaderRow();
        this.LayoutHeroActionsRow();
        if (!string.IsNullOrWhiteSpace(entry.LogoUrl))
        {
            _ = this.LoadServerLogoAsync(entry);
        }
    }

    private async Task RefreshServerPingAsync(SavedServerEntry entry)
    {
        var measuredPort = entry.Port;
        var pingMs = await ServerCatalog.MeasurePingAsync(entry.Host, measuredPort).ConfigureAwait(true);
        if (this._isClosingOrDisposed || this.IsDisposed || this.Disposing || entry.Port != measuredPort)
        {
            return;
        }

        entry.PingMs = pingMs;
        ServerCatalog.Save(this._servers);
        if (ReferenceEquals(this.SelectedServer, entry))
        {
            this.BindSelectedServer();
        }
    }

    private async Task LoadServerLogoAsync(SavedServerEntry entry)
    {
        if (this._isClosingOrDisposed || this.IsDisposed || this.Disposing)
        {
            return;
        }

        var logoUrl = entry.LogoUrl;
        if (string.IsNullOrWhiteSpace(logoUrl))
        {
            return;
        }

        if (this._logoLoader.TryGetCached(logoUrl, out var cached) && cached is not null)
        {
            if (ReferenceEquals(this._selectedServer, entry)
                && !this._isClosingOrDisposed
                && !this.IsDisposed
                && !this.Disposing
                && !this._serverLogoBox.IsDisposed)
            {
                this.SetLogoImage(cached);
            }

            return;
        }

        if (!ReferenceEquals(this._selectedServer, entry))
        {
            return;
        }

        this.CancelActiveLogoLoad();
        var generation = ++this._logoRequestGeneration;
        CancellationTokenSource cts;
        try
        {
            cts = CancellationTokenSource.CreateLinkedTokenSource(this._lifetimeCts.Token);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        this._activeLogoCts = cts;
        var ct = cts.Token;
        try
        {
            var bitmap = await this._logoLoader.FetchAndDecodeAsync(logoUrl, ct).ConfigureAwait(true);
            if (bitmap is null)
            {
                return;
            }

            if (this._isClosingOrDisposed || this.IsDisposed || this.Disposing || ct.IsCancellationRequested || this._serverLogoBox.IsDisposed)
            {
                bitmap.Dispose();
                this.DiscardedBitmapsAfterDisposeForTests++;
                return;
            }

            if (generation != this._logoRequestGeneration
                || !ReferenceEquals(this._selectedServer, entry)
                || !string.Equals(entry.LogoUrl, logoUrl, StringComparison.Ordinal))
            {
                bitmap.Dispose();
                return;
            }

            this._logoLoader.StoreInCache(logoUrl, bitmap, img => ReferenceEquals(this._serverLogoBox.Image, img));
            this.SetLogoImage(bitmap);
        }
        catch (Exception)
        {
            // Keep monogram fallback on cancellation, disposal, or unreachable/invalid logo.
        }
        finally
        {
            if (ReferenceEquals(this._activeLogoCts, cts))
            {
                this._activeLogoCts = null;
            }

            cts.Dispose();
        }
    }

    private void CancelActiveLogoLoad()
    {
        var current = this._activeLogoCts;
        this._activeLogoCts = null;
        if (current is not null)
        {
            try
            {
                current.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private void SetLogoImage(Image nextImage)
    {
        var previous = this._serverLogoBox.Image;
        this._serverLogoBox.Image = nextImage;
        if (previous is not null
            && !ReferenceEquals(previous, nextImage)
            && !this._logoLoader.ContainsBitmap(previous))
        {
            previous.Dispose();
        }
    }

    private void RefreshServerList(SavedServerEntry? selectTarget)
    {
        if (selectTarget is not null)
        {
            this._selectedServer = selectTarget;
        }
        else if (this._selectedServer is null || !this.DisplayedServers.Contains(this._selectedServer))
        {
            this._selectedServer = this.DisplayedServers.FirstOrDefault();
        }

        this.RebuildServerCards();
        this.BindSelectedServer();
        this.LayoutNewsHeaderRow();
        this.LayoutHeroActionsRow();
        if (this._selectedServer is { LogoUrl.Length: > 0 } sel
            && !this._logoLoader.TryGetCached(sel.LogoUrl!, out _))
        {
            _ = this.LoadServerLogoAsync(sel);
        }
    }

    private void ClearAndDisposeControls(Control container)
    {
        if (container.Controls.Count == 0)
        {
            return;
        }

        var detached = new List<Control>(container.Controls.Count);
        while (container.Controls.Count > 0)
        {
            var ctrl = container.Controls[0];
            container.Controls.RemoveAt(0);
            detached.Add(ctrl);
        }

        if (this.IsHandleCreated && !this.IsDisposed && !this.Disposing)
        {
            try
            {
                this.BeginInvoke((Action)(() =>
                {
                    foreach (var ctrl in detached)
                    {
                        try
                        {
                            ctrl.Dispose();
                        }
                        catch (ObjectDisposedException)
                        {
                        }
                    }
                }));
                return;
            }
            catch (InvalidOperationException)
            {
                // Handle may be tearing down concurrently; dispose synchronously below.
            }
        }

        foreach (var ctrl in detached)
        {
            try
            {
                ctrl.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private void RebuildServerCards()
    {
        this._serverCardsPanel.SuspendLayout();
        this.ClearAndDisposeControls(this._serverCardsPanel);

        var scale = Math.Max(1F, this.DeviceDpi / 96F);
        var list = this.DisplayedServers;
        var cardWidth = this.ComputeServerCardWidth();
        if (list.Count == 0)
        {
            var emptyLbl = new Label
            {
                Width = cardWidth,
                AutoSize = true,
                MaximumSize = new Size(cardWidth, 0),
                ForeColor = TextMuted,
                Font = new Font("Segoe UI", 8.5F),
                Text = LauncherLocalization.Get("NoServersYet", this._language),
                UseMnemonic = false,
            };
            this._serverCardsPanel.Controls.Add(emptyLbl);
            this._serverCardsPanel.ResumeLayout(true);
            return;
        }

        if (this._selectedServer is null || !list.Contains(this._selectedServer))
        {
            this._selectedServer = list[0];
        }

        var padX = (int)Math.Round(10F * scale);
        var padY = (int)Math.Round(8F * scale);
        var minCardH = (int)Math.Round(56F * scale);
        var cardGap = (int)Math.Round(8F * scale);

        foreach (var s in list)
        {
            var isSelected = ReferenceEquals(s, this._selectedServer) || AreSameServer(s, this._selectedServer);
            var isLan = !this._servers.Contains(s) && s.IsLanDiscovered;

            var card = new TableLayoutPanel
            {
                Width = cardWidth,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(cardWidth, minCardH),
                MaximumSize = new Size(cardWidth, 0),
                ColumnCount = 3,
                RowCount = 2,
                Padding = new Padding(padX, padY, padX, padY),
                Margin = new Padding(0, 0, 0, cardGap),
                BackColor = isSelected ? BgChipSelected : BgInner,
                Cursor = Cursors.Hand,
                Tag = isSelected,
            };
            card.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            card.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            card.Paint += this.ServerCardPaint;
            card.SizeChanged += (_, _) => card.Invalidate();

            var statusColor = s.Status switch
            {
                "online" => StatusGreen,
                "maintenance" => StatusAmber,
                _ => StatusRed,
            };
            var dotLbl = new Label
            {
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, (int)Math.Round(6F * scale), 0),
                ForeColor = statusColor,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Text = "●",
                UseMnemonic = false,
                Cursor = Cursors.Hand,
            };

            var badgeText = !string.IsNullOrWhiteSpace(s.ServerVersion)
                ? s.ServerVersion!
                : (isLan ? "LAN" : s.SelectedSeason.ToUpperInvariant());
            var badgeLbl = new Label
            {
                AutoSize = true,
                Anchor = AnchorStyles.Right,
                Margin = new Padding((int)Math.Round(8F * scale), 0, 0, 0),
                ForeColor = isSelected ? Gold : TextMuted,
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleRight,
                Text = badgeText,
                UseMnemonic = false,
                Cursor = Cursors.Hand,
            };

            var nameLbl = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, (int)Math.Round(2F * scale)),
                ForeColor = TextLight,
                Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
                Text = string.IsNullOrWhiteSpace(s.Name) ? s.Host : s.Name,
                AutoEllipsis = true,
                UseMnemonic = false,
                Cursor = Cursors.Hand,
            };

            var originTag = LauncherLocalization.Get(isLan ? "LanServerDetail" : "SavedServerDetail", this._language);
            var statusWord = s.Status switch
            {
                "online" => $"{s.PlayersOnline} {LauncherLocalization.Get("PlayersShort", this._language)}",
                "maintenance" => LauncherLocalization.Get("Maintenance", this._language),
                _ => LauncherLocalization.Get("Offline", this._language),
            };
            var pingPart = s.PingMs.HasValue ? $" · {s.PingMs.Value} ms" : string.Empty;
            var subLbl = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                Margin = Padding.Empty,
                ForeColor = TextMuted,
                Font = new Font("Segoe UI", 8F),
                Text = $"{originTag} · {statusWord}{pingPart}",
                AutoEllipsis = true,
                UseMnemonic = false,
                Cursor = Cursors.Hand,
            };

            var captured = s;
            void ClickCard(object? _, EventArgs __) => this.OnServerCardClicked(captured);
            card.Click += ClickCard;
            dotLbl.Click += ClickCard;
            nameLbl.Click += ClickCard;
            badgeLbl.Click += ClickCard;
            subLbl.Click += ClickCard;

            card.Controls.Add(dotLbl, 0, 0);
            card.Controls.Add(nameLbl, 1, 0);
            card.Controls.Add(badgeLbl, 2, 0);
            card.Controls.Add(subLbl, 1, 1);
            card.SetColumnSpan(subLbl, 2);
            this._serverCardsPanel.Controls.Add(card);
        }

        this._serverCardsPanel.ResumeLayout(true);
        this.RelayoutServerCards();
    }

    private void OnServerCardClicked(SavedServerEntry clicked)
    {
        if (this._isUpdating)
        {
            return;
        }

        this.SelectServer(clicked);
    }

    private int ComputeServerCardWidth()
    {
        var w = this._serverCardsPanel.ClientSize.Width - 4;
        return Math.Max(160, w);
    }

    private void RelayoutServerCards()
    {
        if (this._isRelayoutingServerCards || this._serverCardsPanel is null || this._serverCardsPanel.Controls.Count == 0)
        {
            return;
        }

        this._isRelayoutingServerCards = true;
        try
        {
            var scale = Math.Max(1F, this.DeviceDpi / 96F);
            var minCardH = (int)Math.Round(56F * scale);
            var cardWidth = this.ComputeServerCardWidth();
            this._serverCardsPanel.SuspendLayout();
            foreach (Control ctrl in this._serverCardsPanel.Controls)
            {
                if (ctrl is TableLayoutPanel card)
                {
                    card.MinimumSize = new Size(cardWidth, minCardH);
                    card.MaximumSize = new Size(cardWidth, 0);
                    card.Width = cardWidth;
                    card.PerformLayout();
                }
                else if (ctrl is Label lbl)
                {
                    lbl.MaximumSize = new Size(cardWidth, 0);
                    lbl.Width = cardWidth;
                }
            }

            this._serverCardsPanel.ResumeLayout(true);
            if (this._serverCardsPanel.HorizontalScroll.Visible)
            {
                var scrollY = -this._serverCardsPanel.AutoScrollPosition.Y;
                this._serverCardsPanel.HorizontalScroll.Maximum = 0;
                this._serverCardsPanel.HorizontalScroll.Visible = false;
                this._serverCardsPanel.AutoScroll = false;
                this._serverCardsPanel.AutoScroll = true;
                this._serverCardsPanel.PerformLayout();
                if (scrollY > 0)
                {
                    this._serverCardsPanel.AutoScrollPosition = new Point(0, scrollY);
                }
            }
        }
        finally
        {
            this._isRelayoutingServerCards = false;
        }
    }

    private void BindSelectedServer()
    {
        var s = this._selectedServer;
        if (!ReferenceEquals(s, this._boundLogoServer)
            || !string.Equals(s?.LogoUrl, this._boundLogoUrl, StringComparison.Ordinal))
        {
            this._boundLogoServer = s;
            this._boundLogoUrl = s?.LogoUrl;
            this._logoRequestGeneration++;
            this.CancelActiveLogoLoad();
        }

        var defaultHostName = this._hostProfile.Profile?.DisplayName is { Length: > 0 } pn
            ? pn
            : LauncherLocalization.Get("AppTitle", this._language);
        if (s is null)
        {
            this._brandTitleLabel.Text = defaultHostName;
            this._brandLogoGlyphLabel.Text = BuildBrandInitial(defaultHostName);
            this.Text = defaultHostName;
            this._serverNameLabel.Text = defaultHostName;
            this.SetLogoImage(BuildMonogramLogo(defaultHostName));
            this._serverMetaLabel.Text = string.Empty;
            this._serverDescriptionLabel.Text = LauncherLocalization.Get("NoServersYet", this._language);
            this._cachedNewsBadgeLabel.Visible = false;
            this.BindNewsPreview(null);
            this.BindHeroBanner(null, false);
            this.RebuildRealmChips(null);
            this.ApplyPrimaryCtaState(null, false);
            this._signInWebsiteButton.Enabled = false;
            this._playInBrowserButton.Enabled = false;
            return;
        }

        var brandName = string.IsNullOrWhiteSpace(s.Name) ? defaultHostName : s.Name.Trim();
        this._brandTitleLabel.Text = brandName;
        this._brandLogoGlyphLabel.Text = BuildBrandInitial(brandName);
        this.Text = brandName;
        this._serverNameLabel.Text = brandName;
        if (!string.IsNullOrWhiteSpace(s.LogoUrl) && this._logoLoader.TryGetCached(s.LogoUrl!, out var cachedLogo) && cachedLogo is not null)
        {
            this.SetLogoImage(cachedLogo);
        }
        else
        {
            this.SetLogoImage(BuildMonogramLogo(brandName));
        }

        var localInfo = ClientHostUpdater.ReadLocalVersionInfo(this._clientDir);
        var needsUpdate = localInfo.HasConflict || PakRepairAndUpdater.NeedsUpdateForServer(localInfo.Version, s.ServerVersion);

        var statusLabel = s.Status switch
        {
            "maintenance" when !string.IsNullOrWhiteSpace(s.MaintenanceNote) =>
                $"{LauncherLocalization.Get("Maintenance", this._language)} ({s.MaintenanceNote})",
            "maintenance" => LauncherLocalization.Get("Maintenance", this._language),
            "online" => LauncherLocalization.Get("Online", this._language),
            _ => LauncherLocalization.Get("Offline", this._language),
        };
        var pingText = s.PingMs.HasValue
            ? $"{s.PingMs.Value.ToString(CultureInfo.InvariantCulture)} ms"
            : "--";
        var onlineCountText = string.Format(
            CultureInfo.CurrentCulture,
            LauncherLocalization.Get("PlayersOnlineCount", this._language),
            s.PlayersOnline);
        var verPart = string.IsNullOrWhiteSpace(s.ServerVersion) ? string.Empty : $"  ·  v{s.ServerVersion}";
        this._serverMetaLabel.Text = $"{statusLabel}  ·  {onlineCountText}  ·  {pingText}{verPart}";
        this._serverDescriptionLabel.Text = s.Description;

        this.BindHeroBanner(s, needsUpdate);
        this.BindNewsPreview(s);
        this.RebuildRealmChips(s);

        if (this._credentialStore.TryLoad(s.Key, out var user, out var pass))
        {
            this._rememberMeCheckBox.Checked = true;
            this._usernameTextBox.Text = user;
            this._passwordTextBox.Text = pass;
        }
        else
        {
            this._rememberMeCheckBox.Checked = false;
            this._usernameTextBox.Text = string.Empty;
            this._passwordTextBox.Text = string.Empty;
        }

        this.ApplyPrimaryCtaState(s, needsUpdate);

        var isOnlineOrMaint = !string.Equals(s.Status, "offline", StringComparison.OrdinalIgnoreCase);
        var hasSite = !string.IsNullOrWhiteSpace(s.WebsiteUrl);
        this._signInWebsiteButton.Enabled = hasSite && isOnlineOrMaint;
        this._playInBrowserButton.Enabled = hasSite && isOnlineOrMaint;
    }

    private void BindHeroBanner(SavedServerEntry? s, bool needsUpdate)
    {
        if (s is null)
        {
            this._heroBadgeLabel.Text = $"● {LauncherLocalization.Get("Offline", this._language)}";
            this._heroBadgeLabel.BackColor = Color.FromArgb(40, 29, 28);
            this._heroBadgeLabel.ForeColor = StatusRed;
            this._viewServerNewsButton.Enabled = false;
            this._viewServerNewsButton.Text = string.Format(
                CultureInfo.CurrentCulture,
                LauncherLocalization.Get("ViewServerNews", this._language),
                "HNMO");
        }
        else if (string.Equals(s.Status, "offline", StringComparison.OrdinalIgnoreCase))
        {
            this._heroBadgeLabel.Text = $"● {LauncherLocalization.Get("ServerOffline", this._language)}";
            this._heroBadgeLabel.BackColor = Color.FromArgb(46, 28, 26);
            this._heroBadgeLabel.ForeColor = StatusRed;
            this._viewServerNewsButton.Enabled = true;
            this._viewServerNewsButton.Text = string.Format(
                CultureInfo.CurrentCulture,
                LauncherLocalization.Get("ViewServerNews", this._language),
                s.Name);
        }
        else if (string.Equals(s.Status, "maintenance", StringComparison.OrdinalIgnoreCase))
        {
            this._heroBadgeLabel.Text = string.IsNullOrWhiteSpace(s.MaintenanceNote)
                ? $"● {LauncherLocalization.Get("Maintenance", this._language)}"
                : $"● {LauncherLocalization.Get("Maintenance", this._language)} · {s.MaintenanceNote}";
            this._heroBadgeLabel.BackColor = Color.FromArgb(44, 36, 22);
            this._heroBadgeLabel.ForeColor = Gold;
            this._viewServerNewsButton.Enabled = true;
            this._viewServerNewsButton.Text = string.Format(
                CultureInfo.CurrentCulture,
                LauncherLocalization.Get("ViewServerNews", this._language),
                s.Name);
        }
        else if (needsUpdate)
        {
            this._heroBadgeLabel.Text = string.IsNullOrWhiteSpace(s.ServerVersion)
                ? $"● {LauncherLocalization.Get("UpdateAvailable", this._language)}"
                : $"● {LauncherLocalization.Get("UpdateAvailable", this._language)} ({s.ServerVersion})";
            this._heroBadgeLabel.BackColor = Color.FromArgb(44, 36, 22);
            this._heroBadgeLabel.ForeColor = Gold;
            this._viewServerNewsButton.Enabled = true;
            this._viewServerNewsButton.Text = string.Format(
                CultureInfo.CurrentCulture,
                LauncherLocalization.Get("ViewServerNews", this._language),
                s.Name);
        }
        else
        {
            this._heroBadgeLabel.Text = $"● {LauncherLocalization.Get("ReadyToPlay", this._language)}";
            this._heroBadgeLabel.BackColor = Color.FromArgb(24, 42, 31);
            this._heroBadgeLabel.ForeColor = StatusGreen;
            this._viewServerNewsButton.Enabled = true;
            this._viewServerNewsButton.Text = string.Format(
                CultureInfo.CurrentCulture,
                LauncherLocalization.Get("ViewServerNews", this._language),
                s.Name);
        }

        // Determine Resume CTA target (current server if last-played, otherwise most recently played server)
        var resumeTarget = s is not null && s.LastPlayedUtc.HasValue
            ? s
            : this._servers.Where(x => x.LastPlayedUtc.HasValue)
                .OrderByDescending(x => x.LastPlayedUtc)
                .FirstOrDefault();
        if (resumeTarget is not null)
        {
            var seasonId = string.IsNullOrWhiteSpace(resumeTarget.LastPlayedSeason)
                ? resumeTarget.SelectedSeason
                : resumeTarget.LastPlayedSeason!;
            var seasonName = resumeTarget.Seasons
                .FirstOrDefault(x => string.Equals(x.Id, seasonId, StringComparison.OrdinalIgnoreCase))?.Name
                ?? seasonId;
            this._isResumeButtonShown = true;
            this._resumeButton.Visible = true;
            this._resumeButton.Tag = resumeTarget;
            this._resumeButton.Text = string.Format(
                CultureInfo.CurrentCulture,
                LauncherLocalization.Get("ResumeSeason", this._language),
                seasonName);
        }
        else
        {
            this._isResumeButtonShown = false;
            this._resumeButton.Visible = false;
            this._resumeButton.Tag = null;
        }
    }

    private void BindNewsPreview(SavedServerEntry? s)
    {
        var notices = s?.GetEffectiveNotices() ?? Array.Empty<ServerNoticeItem>();
        var isOfflineWithCache = s is not null
            && string.Equals(s.Status, "offline", StringComparison.OrdinalIgnoreCase)
            && notices.Count > 0;
        this._isCachedNewsBadgeShown = isOfflineWithCache;
        this._cachedNewsBadgeLabel.Visible = isOfflineWithCache;
        this._viewAllNewsButton.Enabled = s is not null;

        if (notices.Count == 0)
        {
            this._newsPreviewKindLabel.Text = LauncherLocalization.Get("News", this._language);
            this._newsPreviewTimeLabel.Text = string.Empty;
            this._newsPreviewTitleLabel.ForeColor = TextMuted;
            this._newsPreviewTitleLabel.Text = LauncherLocalization.Get("NoNews", this._language);
            this._newsPreviewSummaryLabel.Text = string.Empty;
            return;
        }

        var top = notices[0];
        this._newsPreviewKindLabel.Text = top.GetKind(this._language);
        this._newsPreviewTimeLabel.Text = FormatNoticeTime(top.PublishedAt);
        this._newsPreviewTitleLabel.ForeColor = TextLight;
        this._newsPreviewTitleLabel.Text = top.GetTitle(this._language);
        this._newsPreviewSummaryLabel.Text = top.GetSummary(this._language);
        this.LayoutNewsHeaderRow();
    }

    private void ApplyPrimaryCtaState(SavedServerEntry? s, bool needsUpdate)
    {
        var cta = this.ResolveSelectedPrimaryCta(s);
        _ = needsUpdate; // Kept aligned with ResolveSelectedPrimaryCta

        switch (cta)
        {
            case PrimaryCtaAction.Updating:
                this._playButton.Enabled = false;
                this._playButton.BackColor = PlayButtonDisabledBackColor;
                this._playButton.ForeColor = PlayButtonDisabledForeColor;
                this._playButton.FlatAppearance.BorderColor = BorderMuted;
                this._playButton.Text = LauncherLocalization.Get("UpdatingCta", this._language);
                this._offlineHintLabel.Visible = false;
                break;

            case PrimaryCtaAction.RetryConnection:
                this._playButton.Enabled = s is not null;
                this._playButton.BackColor = s is not null ? BgButton : PlayButtonDisabledBackColor;
                this._playButton.ForeColor = s is not null ? TextLight : PlayButtonDisabledForeColor;
                this._playButton.FlatAppearance.BorderColor = BorderMuted;
                this._playButton.Text = LauncherLocalization.Get("RetryConnectionCta", this._language);
                this._offlineHintLabel.Visible = s is not null;
                this._offlineHintLabel.Text = LauncherLocalization.Get("ServerUnreachableHint", this._language);
                break;

            case PrimaryCtaAction.UpdateAndPlay:
                this._playButton.Enabled = true;
                this._playButton.BackColor = Gold;
                this._playButton.ForeColor = DarkInk;
                this._playButton.FlatAppearance.BorderColor = Gold;
                this._playButton.Text = LauncherLocalization.Get("UpdateAndPlayCta", this._language);
                this._offlineHintLabel.Visible = false;
                break;

            default:
                this._playButton.Enabled = true;
                this._playButton.BackColor = Gold;
                this._playButton.ForeColor = DarkInk;
                this._playButton.FlatAppearance.BorderColor = Gold;
                this._playButton.Text = LauncherLocalization.Get("PlayCta", this._language);
                this._offlineHintLabel.Visible = false;
                break;
        }

        this._playButton.Invalidate();
    }

    private PrimaryCtaAction ResolveSelectedPrimaryCta(SavedServerEntry? s)
    {
        var localInfo = ClientHostUpdater.ReadLocalVersionInfo(this._clientDir);
        var cta = PakRepairAndUpdater.ResolvePrimaryCta(s, localInfo.Version, this._isUpdating);
        if (cta == PrimaryCtaAction.Play && localInfo.HasConflict)
        {
            return PrimaryCtaAction.UpdateAndPlay;
        }

        return cta;
    }

    private void TopBarBottomBorderPaint(object? sender, PaintEventArgs e)
    {
        using var pen = new Pen(BorderMuted, 1);
        e.Graphics.DrawLine(pen, 0, this._topBarPanel.Height - 1, this._topBarPanel.Width, this._topBarPanel.Height - 1);
    }

    private void CardBorderPaint(object? sender, PaintEventArgs e)
    {
        if (sender is not Control ctrl)
        {
            return;
        }

        using var pen = new Pen(BorderMuted, 1);
        e.Graphics.DrawRectangle(pen, 0, 0, ctrl.Width - 1, ctrl.Height - 1);
    }

    private void ServerCardPaint(object? sender, PaintEventArgs e)
    {
        if (sender is not Control card)
        {
            return;
        }

        var isSelected = card.Tag is true;
        using var pen = new Pen(isSelected ? Gold : BorderMuted, isSelected ? 1.5F : 1F);
        e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
    }

    private void HeroPanelPaint(object? sender, PaintEventArgs e)
    {
        var bounds = this._heroPanel.ClientRectangle;
        HeroBannerRenderer.Paint(e.Graphics, bounds, BorderMuted);
    }

    private void PlayButtonPaint(object? sender, PaintEventArgs e)
    {
        var bounds = this._playButton.ClientRectangle;
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        Color backColor;
        Color foreColor;
        Color borderColor;
        if (!this._playButton.Enabled)
        {
            backColor = PlayButtonDisabledBackColor;
            foreColor = PlayButtonDisabledForeColor;
            borderColor = BorderMuted;
        }
        else
        {
            var baseBack = this._playButton.BackColor;
            if (this._isPlayButtonPressed)
            {
                backColor = this._playButton.FlatAppearance.MouseDownBackColor != Color.Empty
                    ? this._playButton.FlatAppearance.MouseDownBackColor
                    : ControlPaint.Dark(baseBack, 0.12F);
            }
            else if (this._isPlayButtonHovered)
            {
                backColor = this._playButton.FlatAppearance.MouseOverBackColor != Color.Empty
                    ? this._playButton.FlatAppearance.MouseOverBackColor
                    : ControlPaint.Light(baseBack, 0.14F);
            }
            else
            {
                backColor = baseBack;
            }

            foreColor = this._playButton.ForeColor;
            borderColor = this._playButton.FlatAppearance.BorderColor;
        }

        using var bgBrush = new SolidBrush(backColor);
        e.Graphics.FillRectangle(bgBrush, bounds);
        ControlPaint.DrawBorder(e.Graphics, bounds, borderColor, ButtonBorderStyle.Solid);

        if (this._playButton.Enabled && this._playButton.Focused && this.ShowFocusCues)
        {
            ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(bounds, -4, -4), foreColor, backColor);
        }

        var textBounds = Rectangle.Inflate(bounds, -6, -2);
        TextRenderer.DrawText(
            e.Graphics,
            this._playButton.Text,
            this._playButton.Font,
            textBounds,
            foreColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    }

    private void RebuildRealmChips(SavedServerEntry? s)
    {
        var scale = Math.Max(1F, this.DeviceDpi / 96F);
        var minChipH = (int)Math.Round(30F * scale);
        var chipPadX = (int)Math.Round(10F * scale);
        var chipPadY = (int)Math.Round(3F * scale);
        var chipGapX = (int)Math.Round(6F * scale);
        var chipGapY = (int)Math.Round(3F * scale);

        this._realmChipsPanel.SuspendLayout();
        this.ClearAndDisposeControls(this._realmChipsPanel);
        var seasons = s is { Seasons.Count: > 0 }
            ? s.Seasons
            : BuildOfflineFallbackSeasons(s?.Port ?? 44406);

        var selectedId = s is not null ? ServerCatalog.ResolvePreferredSeason(s).SeasonId : seasons[0].Id;
        foreach (var season in seasons)
        {
            var isSelected = string.Equals(season.Id, selectedId, StringComparison.OrdinalIgnoreCase);
            var chipText = !string.IsNullOrWhiteSpace(season.Badge) && !season.Name.Contains(season.Badge, StringComparison.OrdinalIgnoreCase)
                ? $"{season.Name} [{season.Badge}]"
                : season.Name;
            var chip = new Button
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(0, minChipH),
                Padding = new Padding(chipPadX, chipPadY, chipPadX, chipPadY),
                Margin = new Padding(0, chipGapY, chipGapX, chipGapY),
                FlatStyle = FlatStyle.Flat,
                BackColor = isSelected ? BgChipSelected : BgInner,
                ForeColor = isSelected ? Gold : TextLight,
                Font = new Font("Segoe UI", 9F, isSelected ? FontStyle.Bold : FontStyle.Regular),
                Text = isSelected ? $"★ {chipText}" : chipText,
                Tag = season,
                UseMnemonic = false,
                UseVisualStyleBackColor = false,
                Cursor = Cursors.Hand,
            };
            var desc = string.Equals(this._language, "vi", StringComparison.OrdinalIgnoreCase)
                ? (string.IsNullOrWhiteSpace(season.DescriptionVi) ? season.DescriptionEn : season.DescriptionVi)
                : season.DescriptionEn;
            if (!string.IsNullOrWhiteSpace(desc))
            {
                chip.AccessibleDescription = desc;
            }
            chip.FlatAppearance.BorderColor = isSelected ? Gold : BorderMuted;
            chip.FlatAppearance.BorderSize = 1;
            chip.Click += this.RealmChipClick;
            this._realmChipsPanel.Controls.Add(chip);
        }

        this._realmChipsPanel.ResumeLayout(true);
        this._playBoxTable?.PerformLayout();
    }

    private void RealmChipClick(object? sender, EventArgs e)
    {
        if (this._isUpdating || this._selectedServer is not { } s || sender is not Button { Tag: ServerSeasonOption season })
        {
            return;
        }

        s.SelectedSeason = season.Id;
        var portChanged = ServerCatalog.SynchronizeSelectedSeasonPort(s);
        ServerCatalog.Save(this._servers);
        this.RebuildRealmChips(s);
        if (portChanged)
        {
            _ = this.RefreshServerPingAsync(s);
        }
    }

    private void ApplyLocalization()
    {
        this.Text = this.SelectedServer?.Name is { Length: > 0 } selectedName
            ? selectedName.Trim()
            : LauncherLocalization.Get("AppTitle", this._language);
        this._brandTitleLabel.Text = this.Text;
        this._settingsButton.Text = LauncherLocalization.Get("Settings", this._language);
        this._supportButton.Text = LauncherLocalization.Get("Support", this._language);
        this._heroHeadlineLabel.Text = LauncherLocalization.Get("HeroHeadline", this._language);
        this._heroSubtitleLabel.Text = LauncherLocalization.Get("HeroSubtitle", this._language);
        this._selectedServerEyebrowLabel.Text = LauncherLocalization.Get("SelectedServer", this._language);
        this._newsHeaderLabel.Text = LauncherLocalization.Get("ServerNews", this._language);
        this._cachedNewsBadgeLabel.Text = LauncherLocalization.Get("SavedFromLastConnection", this._language);
        this._viewAllNewsButton.Text = LauncherLocalization.Get("ViewAll", this._language);
        this._serversHeaderLabel.Text = LauncherLocalization.Get("Servers", this._language);
        this._seasonLabel.Text = LauncherLocalization.Get("ChooseSeason", this._language);
        this._signInWebsiteButton.Text = LauncherLocalization.Get("SignInWebShort", this._language);
        this._playInBrowserButton.Text = LauncherLocalization.Get("PlayOnWebShort", this._language);
        this._repairButton.Text = LauncherLocalization.Get("RepairFiles", this._language);
        this._reportProblemButton.Text = LauncherLocalization.Get("ReportProblem", this._language);
        this._developerCreditLabel.Text = LauncherLocalization.Get("DeveloperCredit", this._language);
        this._creditFooterLabel.Text = LauncherLocalization.Get("HostDisclaimerSuffix", this._language);
        this._creditFooterPanel.Visible = true;
        this._developerCreditLabel.Visible = true;
        this._creditFooterLabel.Visible = true;
        this.RebuildServerCards();
        this.BindSelectedServer();
        this.LayoutNewsHeaderRow();
        this.LayoutHeroActionsRow();
        if (this._selectedServer is { LogoUrl.Length: > 0 } sel
            && !this._logoLoader.TryGetCached(sel.LogoUrl!, out _))
        {
            _ = this.LoadServerLogoAsync(sel);
        }
    }

    private static string BuildBrandInitial(string name)
    {
        foreach (var ch in name)
        {
            if (char.IsLetterOrDigit(ch))
            {
                return char.ToUpperInvariant(ch).ToString();
            }
        }

        return "H";
    }

    private void RelayoutShellContent()
    {
        if (this._isRelayoutingShell || this._bodyScrollHost is null || this._shellTable is null)
        {
            return;
        }

        this._isRelayoutingShell = true;
        try
        {
            var scale = Math.Max(1F, this.DeviceDpi / 96F);
            var minContentHeight = (int)Math.Round(560F * scale);
            for (var pass = 0; pass < 2; pass++)
            {
                var viewW = Math.Max(0, this._bodyScrollHost.ClientSize.Width);
                var viewH = Math.Max(0, this._bodyScrollHost.ClientSize.Height);
                var targetH = viewH >= minContentHeight ? viewH : minContentHeight;
                if (this._shellTable.Location != Point.Empty)
                {
                    this._shellTable.Location = Point.Empty;
                }

                if (this._shellTable.Width != viewW || this._shellTable.Height != targetH)
                {
                    this._shellTable.Size = new Size(viewW, targetH);
                }

                this._shellTable.PerformLayout();
                this._bodyScrollHost.PerformLayout();
                if (this._shellTable.Width == this._bodyScrollHost.ClientSize.Width)
                {
                    break;
                }
            }

            this.RelayoutServerCards();
        }
        finally
        {
            this._isRelayoutingShell = false;
        }
    }

    private void LayoutHeroActionsRow()
    {
        if (this._heroPanel is null || this._heroActionsPanel is null)
        {
            return;
        }

        var scale = Math.Max(1F, this.DeviceDpi / 96F);
        var sidePad = (int)Math.Round(24F * scale);
        var bottomPad = (int)Math.Round(22F * scale);
        var maxWidth = Math.Max(180, this._heroPanel.ClientSize.Width - (sidePad * 2));
        this._heroActionsPanel.MaximumSize = new Size(maxWidth, 120);
        this._heroActionsPanel.Location = new Point(
            sidePad,
            Math.Max(164, this._heroPanel.ClientSize.Height - bottomPad - this._heroActionsPanel.Height));
    }

    private void LayoutNewsHeaderRow()
    {
        if (this._newsHeaderLabel is null || this._cachedNewsBadgeLabel is null || this._viewAllNewsButton is null)
        {
            return;
        }

        var gap = (int)Math.Round(8F * Math.Max(1F, this.DeviceDpi / 96F));
        this._cachedNewsBadgeLabel.Left = this._newsHeaderLabel.Right + gap;
        this._cachedNewsBadgeLabel.Top = this._newsHeaderLabel.Top;
        var maxBadgeWidth = Math.Max(48, this._viewAllNewsButton.Left - this._cachedNewsBadgeLabel.Left - gap);
        this._cachedNewsBadgeLabel.MaximumSize = new Size(maxBadgeWidth, Math.Max(22, this._newsHeaderLabel.Height + 6));
    }

    private Form ConfigureResponsiveModalDialog(Form dialog)
    {
        dialog.AutoScaleDimensions = new SizeF(96F, 96F);
        dialog.AutoScaleMode = AutoScaleMode.Dpi;
        dialog.AutoScroll = true;
        dialog.Load += (_, _) =>
        {
            var wa = Screen.FromControl(this).WorkingArea;
            if (wa.Width <= 0 || wa.Height <= 0)
            {
                return;
            }

            if (dialog.Width > wa.Width || dialog.Height > wa.Height)
            {
                dialog.Size = new Size(Math.Min(dialog.Width, wa.Width), Math.Min(dialog.Height, wa.Height));
            }
        };
        return dialog;
    }

    private void SupportButtonClick(object? sender, EventArgs e)
    {
        using var dialog = this.CreateSupportDialog();
        dialog.ShowDialog(this);
    }

    private void ServerMenuButtonClick(object? sender, EventArgs e)
    {
        using var dialog = this.CreateServerMenuDialog();
        dialog.ShowDialog(this);
    }

    private void ViewNewsButtonClick(object? sender, EventArgs e)
    {
        if (this._selectedServer is not { } s)
        {
            return;
        }

        using var dialog = this.CreateNewsModal(s);
        dialog.ShowDialog(this);
    }

    private void ResumeButtonClick(object? sender, EventArgs e)
    {
        if (this._isUpdating || this._resumeButton.Tag is not SavedServerEntry target)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(target.LastPlayedSeason))
        {
            target.SelectedSeason = target.LastPlayedSeason!;
        }

        this.SelectServer(target);
        _ = this.ExecutePrimaryCtaAsync(target);
    }

    private void ShowAddServerPrompt()
    {
        using var prompt = this.ConfigureResponsiveModalDialog(new Form
        {
            Width = 440,
            Height = 164,
            BackColor = BgWindow,
            ForeColor = TextLight,
            Text = LauncherLocalization.Get("AddServerShort", this._language),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
        });
        var label = new Label { Left = 14, Top = 14, Width = 400, Height = 34, ForeColor = TextLight, Text = LauncherLocalization.Get("EnterServerUrl", this._language) };
        var box = new TextBox { Left = 14, Top = 52, Width = 400, BackColor = BgCard, ForeColor = TextLight, Text = "http://localhost:8080" };
        var ok = new Button { Text = "OK", Left = 334, Width = 80, Top = 88, BackColor = Gold, ForeColor = DarkInk, FlatStyle = FlatStyle.Flat, DialogResult = DialogResult.OK, UseVisualStyleBackColor = false };
        prompt.Controls.AddRange(new Control[] { label, box, ok });
        prompt.AcceptButton = ok;

        if (prompt.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(box.Text))
        {
            return;
        }

        _ = this.AddServerByUrlAsync(box.Text.Trim());
    }

    private async Task AddServerByUrlAsync(string url)
    {
        SavedServerEntry? added = null;
        try
        {
            added = await ServerCatalog.FetchLauncherInfoAsync(this._httpClient, url).ConfigureAwait(true);
        }
        catch (Exception)
        {
            added = null;
        }

        if (added is null && Uri.TryCreate(url.Contains("://", StringComparison.Ordinal) ? url : "http://" + url, UriKind.Absolute, out var fallbackUri))
        {
            added = new SavedServerEntry
            {
                Name = fallbackUri.Host,
                Host = fallbackUri.Host,
                Port = 44406,
                WebsiteUrl = fallbackUri.GetLeftPart(UriPartial.Authority),
            };
        }

        if (added is null)
        {
            return;
        }

        var existing = this._servers.FirstOrDefault(x => AreSameServer(x, added));
        if (existing is not null)
        {
            this.RefreshServerList(existing);
            await this.RefreshServerDetailsAsync(existing).ConfigureAwait(true);
            return;
        }

        this._servers.Add(added);
        ServerCatalog.Save(this._servers);
        this.RefreshServerList(added);
        await this.RefreshServerDetailsAsync(added).ConfigureAwait(true);
    }

    private void SettingsButtonClick(object? sender, EventArgs e)
    {
        using var dialog = new ClientSettingsDialog(this._language);
        dialog.ShowDialog(this);
    }

    private void LangToggleButtonClick(object? sender, EventArgs e)
    {
        this.SetLanguage(this._language == "en" ? "vi" : "en");
    }

    private void RememberMeCheckedChanged(object? sender, EventArgs e)
    {
        if (this._selectedServer is not { } s)
        {
            return;
        }

        if (!this._rememberMeCheckBox.Checked)
        {
            this._credentialStore.Clear(s.Key);
        }
    }

    private void PlayButtonClick(object? sender, EventArgs e)
    {
        if (this._isUpdating || this._selectedServer is not { } s)
        {
            return;
        }

        _ = this.ExecutePrimaryCtaAsync(s);
    }

    private async Task ExecutePrimaryCtaAsync(SavedServerEntry s)
    {
        var cta = this.CurrentPrimaryCta;
        if (cta == PrimaryCtaAction.Updating || this._isUpdating)
        {
            this.LaunchBlockedCountForTests++;
            return;
        }

        if (cta == PrimaryCtaAction.RetryConnection)
        {
            await this.RefreshServerDetailsAsync(s).ConfigureAwait(true);
            return;
        }

        if (!await this.EnsureUpdateClearedBeforeLaunchAsync(s).ConfigureAwait(true))
        {
            return;
        }

        if (this._passwordRowPanel.Visible && this._rememberMeCheckBox.Checked)
        {
            this._credentialStore.Save(s.Key, this._usernameTextBox.Text, this._passwordTextBox.Text);
        }
        else if (!this._rememberMeCheckBox.Checked)
        {
            this._credentialStore.Clear(s.Key);
        }

        this.LaunchGameForServer(s, null, null);
    }

    /// <summary>
    /// Verifies packaged game files before starting the client so loose-file installs without <c>Data\hnmo.pak</c>
    /// are routed to Repair instead of booting stale loose assets.
    /// </summary>
    /// <param name="clientDir">The client installation root directory.</param>
    /// <param name="resolveExe">Delegate returning the resolved game executable path.</param>
    /// <param name="launchAction">Delegate that starts the game process once verified.</param>
    /// <param name="showMissingExe">Delegate invoked if the executable itself cannot be found.</param>
    /// <param name="verifyLocalFiles">Delegate verifying <c>Data\hnmo.pak</c> integrity.</param>
    /// <param name="promptRunRepair">Delegate prompting the player to run Repair files.</param>
    /// <param name="runRepair">Delegate executing Repair when confirmed.</param>
    /// <returns><c>true</c> if verification passed and the client launched; otherwise <c>false</c>.</returns>
    public static bool TryPrepareClientLaunch(
        string clientDir,
        Func<string?> resolveExe,
        Action launchAction,
        Action showMissingExe,
        Func<string, PakVerifyResult> verifyLocalFiles,
        Func<PakVerifyResult, bool> promptRunRepair,
        Action runRepair)
    {
        ArgumentNullException.ThrowIfNull(resolveExe);
        ArgumentNullException.ThrowIfNull(launchAction);
        ArgumentNullException.ThrowIfNull(showMissingExe);
        ArgumentNullException.ThrowIfNull(verifyLocalFiles);
        ArgumentNullException.ThrowIfNull(promptRunRepair);
        ArgumentNullException.ThrowIfNull(runRepair);

        var verify = verifyLocalFiles(clientDir);
        if (!verify.IsValid)
        {
            if (promptRunRepair(verify))
            {
                runRepair();
            }

            return false;
        }

        var exePath = resolveExe();
        if (exePath is null)
        {
            showMissingExe();
            return false;
        }

        launchAction();
        return true;
    }

    private async Task<bool> EnsureUpdateClearedBeforeLaunchAsync(SavedServerEntry s)
    {
        if (this._isUpdating)
        {
            this.LaunchBlockedCountForTests++;
            return false;
        }

        this.RefreshRecoveryStateFromDisk();
        if (this._recoveryRequired)
        {
            this.LaunchBlockedCountForTests++;
            this.ShowMessageBoxOrCapture(
                this._recoveryErrorMessage ?? LauncherLocalization.Get("RecoveryRequiredMsg", this._language),
                LauncherLocalization.Get("UpdateConfirmTitle", this._language),
                MessageBoxIcon.Warning);
            return false;
        }

        var localInfo = ClientHostUpdater.ReadLocalVersionInfo(this._clientDir);
        var serverNeedsUpdate = localInfo.HasConflict
            || PakRepairAndUpdater.NeedsUpdateForServer(localInfo.Version, s.ServerVersion);

        var manifestCheck = (MandatoryRequired: false, TargetVersion: (string?)null);
        var hasCustomHub = !string.IsNullOrWhiteSpace(this.HubLatestUrl)
            && !string.Equals(this.HubLatestUrl, PakRepairAndUpdater.DefaultHubLatestUrl, StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(s.WebsiteUrl) || hasCustomHub)
        {
            try
            {
                using var checkCts = CancellationTokenSource.CreateLinkedTokenSource(this._lifetimeCts.Token);
                if (this._ownsHttpClient)
                {
                    checkCts.CancelAfter(TimeSpan.FromSeconds(3));
                }

                manifestCheck = await PakRepairAndUpdater.CheckMandatoryManifestUpdateAsync(
                    this._httpClient,
                    s.WebsiteUrl,
                    this.HubLatestUrl,
                    this._clientDir,
                    this.TrustedPublicKeysPem,
                    checkCts.Token).ConfigureAwait(true);
            }
            catch (OperationCanceledException) when (this._lifetimeCts.IsCancellationRequested)
            {
                this.LaunchBlockedCountForTests++;
                return false;
            }
            catch (OperationCanceledException)
            {
                // Pre-launch manifest check timeout falls back to server-advertised version gate.
            }
        }

        if (!serverNeedsUpdate && !manifestCheck.MandatoryRequired)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(s.WebsiteUrl) && string.IsNullOrWhiteSpace(this.HubLatestUrl))
        {
            this.LaunchBlockedCountForTests++;
            this.ShowMessageBoxOrCapture(
                LauncherLocalization.Get("UpdateNoSource", this._language),
                LauncherLocalization.Get("UpdateConfirmTitle", this._language),
                MessageBoxIcon.Warning);
            return false;
        }

        if (!this.ConfirmClientUpdate(s))
        {
            this.LaunchBlockedCountForTests++;
            return false;
        }

        var updated = await this.RunClientUpdateAsync(s).ConfigureAwait(true);
        if (!updated)
        {
            this.LaunchBlockedCountForTests++;
            return false;
        }

        return !this._recoveryRequired && !this._isUpdating;
    }

    private void RefreshRecoveryStateFromDisk()
    {
        var recovery = ClientUpdateTransactionStore.RecoverOnStartup(this._clientDir);
        this._recoveryRequired = recovery.RecoveryRequired;
        if (recovery.RecoveryRequired && !string.IsNullOrWhiteSpace(recovery.Message))
        {
            this._recoveryErrorMessage = recovery.Message;
        }
        else if (!recovery.RecoveryRequired)
        {
            this._recoveryErrorMessage = null;
        }
    }

    private bool ConfirmClientUpdate(SavedServerEntry s)
    {
        if (this.ConfirmUpdateOverrideForTests is not null)
        {
            return this.ConfirmUpdateOverrideForTests(s);
        }

        if (this.SkipConfirmUpdateForTests)
        {
            return true;
        }

        if (this.SuppressMessageBoxesForTests)
        {
            this.LastDialogMessageForTests = LauncherLocalization.Get("MandatoryUpdateRequired", this._language);
            return false;
        }

        var localVersion = ClientHostUpdater.ReadLocalVersion(this._clientDir);
        var targetVersion = string.IsNullOrWhiteSpace(s.ServerVersion) ? "latest" : s.ServerVersion!;

        using var confirm = this.ConfigureResponsiveModalDialog(new Form
        {
            Width = 440,
            Height = 190,
            BackColor = BgWindow,
            ForeColor = TextLight,
            Font = new Font("Segoe UI", 9.5F),
            Text = LauncherLocalization.Get("UpdateConfirmTitle", this._language),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
        });

        var bodyLbl = new Label
        {
            Location = new Point(18, 18),
            Size = new Size(390, 74),
            ForeColor = TextLight,
            Text = string.Format(
                CultureInfo.CurrentCulture,
                LauncherLocalization.Get("UpdateConfirmBody", this._language),
                targetVersion,
                localVersion),
        };
        var cancelBtn = new Button
        {
            Location = new Point(208, 108),
            Size = new Size(90, 34),
            FlatStyle = FlatStyle.Flat,
            BackColor = BgButton,
            ForeColor = TextLight,
            Text = LauncherLocalization.Get("Cancel", this._language),
            DialogResult = DialogResult.Cancel,
            UseVisualStyleBackColor = false,
        };
        cancelBtn.FlatAppearance.BorderColor = BorderMuted;
        cancelBtn.FlatAppearance.BorderSize = 1;

        var okBtn = new Button
        {
            Location = new Point(306, 108),
            Size = new Size(106, 34),
            FlatStyle = FlatStyle.Flat,
            BackColor = Gold,
            ForeColor = DarkInk,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Text = LauncherLocalization.Get("UpdateConfirmCta", this._language),
            DialogResult = DialogResult.OK,
            UseVisualStyleBackColor = false,
        };
        okBtn.FlatAppearance.BorderColor = Gold;
        okBtn.FlatAppearance.BorderSize = 1;

        confirm.Controls.AddRange(new Control[] { bodyLbl, cancelBtn, okBtn });
        confirm.AcceptButton = okBtn;
        confirm.CancelButton = cancelBtn;
        return confirm.ShowDialog(this) == DialogResult.OK;
    }

    private async Task<bool> RunClientUpdateAsync(SavedServerEntry s)
    {
        this._isUpdating = true;
        this._repairButton.Enabled = false;
        this._resumeButton.Enabled = false;
        this._updateProgressBar.Visible = true;
        this._updateProgressBar.Value = 5;
        this.ApplyPrimaryCtaState(s, true);

        using var updateCts = CancellationTokenSource.CreateLinkedTokenSource(this._lifetimeCts.Token);
        this._updateCts = updateCts;
        var restartingForHandoff = false;

        try
        {
            var progress = this.CreateUpdateProgressReporter();
            var relaunchSeason = string.IsNullOrWhiteSpace(s.SelectedSeason) ? "s6" : s.SelectedSeason;
            var result = await PakRepairAndUpdater.ExecuteUpdateAsync(
                this._downloadHttpClient,
                s.WebsiteUrl,
                this.HubLatestUrl,
                this._clientDir,
                this._language,
                progress,
                allowRunnerHandoff: true,
                relaunchArgs: null,
                relaunchServerKey: s.Key,
                relaunchSeason: relaunchSeason,
                trustedPublicKeysPem: this.TrustedPublicKeysPem,
                cancellationToken: updateCts.Token).ConfigureAwait(true);

            if (result.RestartRequired)
            {
                restartingForHandoff = true;
                this.SetTransientProgress(LauncherLocalization.Get("RestartingToFinishUpdate", this._language));
                Application.Exit();
                return false;
            }

            this.RefreshRecoveryStateFromDisk();

            if (result.Outcome is ClientUpdateOutcome.Updated or ClientUpdateOutcome.UpToDate)
            {
                return true;
            }

            this.ShowMessageBoxOrCapture(
                result.Message,
                LauncherLocalization.Get("UpdateConfirmTitle", this._language),
                MessageBoxIcon.Warning);
            return false;
        }
        finally
        {
            this._updateCts = null;
            this._isUpdating = false;
            if (!restartingForHandoff)
            {
                this.RefreshRecoveryStateFromDisk();
            }

            if (!this.IsDisposed && !restartingForHandoff)
            {
                this._repairButton.Enabled = true;
                this._resumeButton.Enabled = true;
                this.ClearTransientProgress();
                this.BindSelectedServer();
            }
        }
    }

    private void LaunchGameForServer(SavedServerEntry s, string? ticketUser, string? ticket)
    {
        if (this._isUpdating)
        {
            this.LaunchBlockedCountForTests++;
            return;
        }

        var journal = ClientUpdateTransactionStore.TryReadJournal(this._clientDir);
        if (journal?.State == ClientUpdateState.RecoveryRequired)
        {
            this._recoveryRequired = true;
            this._recoveryErrorMessage = journal.LastError;
        }

        if (this._recoveryRequired)
        {
            this.LaunchBlockedCountForTests++;
            this.ShowMessageBoxOrCapture(
                this._recoveryErrorMessage ?? LauncherLocalization.Get("RecoveryRequiredMsg", this._language),
                LauncherLocalization.Get("UpdateConfirmTitle", this._language),
                MessageBoxIcon.Warning);
            return;
        }

        var localInfo = ClientHostUpdater.ReadLocalVersionInfo(this._clientDir);
        if (localInfo.HasConflict || PakRepairAndUpdater.NeedsUpdateForServer(localInfo.Version, s.ServerVersion))
        {
            this.LaunchBlockedCountForTests++;
            this.ShowMessageBoxOrCapture(
                LauncherLocalization.Get("MandatoryUpdateRequired", this._language),
                LauncherLocalization.Get("UpdateConfirmTitle", this._language),
                MessageBoxIcon.Warning);
            return;
        }

        if (PakRepairAndUpdater.IsPackagedBuild || PakRepairAndUpdater.HasSignatureArtifacts(this._clientDir))
        {
            var verify = PakRepairAndUpdater.VerifyLocalFiles(this._clientDir, this.TrustedPublicKeysPem);
            if (!verify.IsValid)
            {
                this.LaunchBlockedCountForTests++;
                var msg = string.Equals(this._language, "vi", StringComparison.OrdinalIgnoreCase)
                    ? $"Không thể xác minh tính toàn vẹn client ({verify.Message}). Vui lòng chạy Repair files hoặc tải lại client chính thức."
                    : $"Client integrity verification failed ({verify.Message}). Run Repair files or re-download the official client.";
                this.ShowMessageBoxOrCapture(msg, "HNMO", MessageBoxIcon.Error);
                return;
            }
        }

        if (this.LaunchHookForTests is not null)
        {
            if (!this.LaunchHookForTests(s, ticketUser, ticket))
            {
                this.LaunchBlockedCountForTests++;
            }

            return;
        }

        string? exePath = null;
        TryPrepareClientLaunch(
            this._clientDir,
            resolveExe: () =>
            {
                exePath = GameExeLocator.Resolve(null, this._clientDir);
                return exePath;
            },
            launchAction: () =>
            {
                ServerCatalog.SynchronizeSelectedSeasonPort(s);
                var port = s.Port;
                var availableSeasons = s.Seasons.Count > 0
                    ? s.Seasons
                    : BuildOfflineFallbackSeasons(s.Port);
                var matched = availableSeasons.FirstOrDefault(x => string.Equals(x.Id, s.SelectedSeason, StringComparison.OrdinalIgnoreCase));
                if (matched is not null)
                {
                    port = matched.Port;
                }

                if (!this._servers.Contains(s))
                {
                    this._servers.Add(s);
                }

                s.LastPlayedUtc = DateTimeOffset.UtcNow;
                s.LastPlayedSeason = string.IsNullOrWhiteSpace(s.SelectedSeason) ? "s6" : s.SelectedSeason;
                ServerCatalog.Save(this._servers);

                var launcher = new Launcher
                {
                    HostAddress = s.Host,
                    HostPort = port,
                    MainExePath = exePath!,
                    IsRegistryOptional = true,
                    LoginUsername = ticketUser,
                    LoginTicket = ticket,
                    HostName = s.Name,
                };
                launcher.LaunchClient();
                this.RebuildServerCards();
                this.BindSelectedServer();
                this.LayoutNewsHeaderRow();
                this.LayoutHeroActionsRow();
                if (this._selectedServer is { LogoUrl.Length: > 0 } sel
                    && !this._logoLoader.TryGetCached(sel.LogoUrl!, out _))
                {
                    _ = this.LoadServerLogoAsync(sel);
                }
            },
            showMissingExe: () => this.ShowMessageBoxOrCapture(
                $"Could not find {GameExeLocator.DefaultFileName}. Run Repair files from Support.",
                "HNMO",
                MessageBoxIcon.Error),
            verifyLocalFiles: dir => PakRepairAndUpdater.VerifyLocalFiles(dir, this.TrustedPublicKeysPem),
            promptRunRepair: verify =>
            {
                var message = string.Format(
                    CultureInfo.CurrentCulture,
                    LauncherLocalization.Get("RepairBeforePlayPrompt", this._language),
                    verify.Message);
                if (this.SuppressMessageBoxesForTests)
                {
                    this.LastDialogMessageForTests = message;
                    return false;
                }

                return MessageBox.Show(
                    this,
                    message,
                    LauncherLocalization.Get("RepairFiles", this._language),
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning) == DialogResult.Yes;
            },
            runRepair: () => this.RepairButtonClick(this, EventArgs.Empty));
    }

    private void SignInWebsiteButtonClick(object? sender, EventArgs e)
    {
        if (this._selectedServer?.WebsiteUrl is not { Length: > 0 } url)
        {
            return;
        }

        var season = ServerCatalog.ResolvePreferredSeason(this._selectedServer).SeasonId;
        var target = $"{url.TrimEnd('/')}/account.html?from=launcher&season={Uri.EscapeDataString(season)}";
        this.OpenUrlForUser(target);
    }

    private void PlayInBrowserButtonClick(object? sender, EventArgs e)
    {
        if (this._selectedServer?.WebsiteUrl is not { Length: > 0 } url)
        {
            return;
        }

        var target = BuildPlayInBrowserUrl(url, this._selectedServer.SelectedSeason);
        this.OpenUrlForUser(target);
    }

    private void OpenUrlForUser(string target)
    {
        if (this.OpenUrlHookForTests is not null)
        {
            this.OpenUrlHookForTests(target);
            return;
        }

        OpenUrlSafely(target);
    }

    private void RepairButtonClick(object? sender, EventArgs e)
    {
        if (this._isUpdating)
        {
            return;
        }

        _ = this.RepairAsync();
    }

    private async Task RepairAsync()
    {
        this._isUpdating = true;
        this._repairButton.Enabled = false;
        this._resumeButton.Enabled = false;
        this._updateProgressBar.Visible = true;
        this._updateProgressBar.Value = 5;
        this.SetTransientProgress(LauncherLocalization.Get("RepairingDownloading", this._language));
        this.BindSelectedServer();

        using var updateCts = CancellationTokenSource.CreateLinkedTokenSource(this._lifetimeCts.Token);
        this._updateCts = updateCts;
        var restartingForHandoff = false;

        try
        {
            var progress = this.CreateUpdateProgressReporter();
            var result = await PakRepairAndUpdater.RepairAndVerifyAsync(
                this._downloadHttpClient,
                this._selectedServer?.WebsiteUrl,
                this.HubLatestUrl,
                this._clientDir,
                this._language,
                progress,
                allowRunnerHandoff: true,
                trustedPublicKeysPem: this.TrustedPublicKeysPem,
                cancellationToken: updateCts.Token).ConfigureAwait(true);

            if (result.RestartRequired)
            {
                restartingForHandoff = true;
                this.SetTransientProgress(LauncherLocalization.Get("RestartingToFinishUpdate", this._language));
                Application.Exit();
                return;
            }

            this.RefreshRecoveryStateFromDisk();

            this._updateProgressBar.Value = 100;
            this.SetTransientProgress(result.Message);
            this.ShowMessageBoxOrCapture(
                result.Message,
                LauncherLocalization.Get("RepairFiles", this._language),
                result.IsValid ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }
        finally
        {
            this._updateCts = null;
            this._isUpdating = false;
            if (!restartingForHandoff)
            {
                this.RefreshRecoveryStateFromDisk();
            }

            if (!this.IsDisposed && !restartingForHandoff)
            {
                this._repairButton.Enabled = true;
                this._resumeButton.Enabled = true;
                this.ClearTransientProgress();
                this.BindSelectedServer();
            }
        }
    }

    private Progress<ClientUpdateProgress> CreateUpdateProgressReporter() =>
        new(p =>
        {
            if (this.IsDisposed)
            {
                return;
            }

            var pct = p.TotalFiles > 0
                ? Math.Clamp((int)Math.Round((p.CompletedFiles * 100.0) / p.TotalFiles), 5, 100)
                : 100;
            this._updateProgressBar.Value = pct;
            this.SetTransientProgress(string.Format(
                CultureInfo.CurrentCulture,
                LauncherLocalization.Get("DownloadingFiles", this._language),
                p.CompletedFiles,
                Math.Max(1, p.TotalFiles),
                p.CurrentFile));
        });

    private void ShowMessageBoxOrCapture(string text, string caption, MessageBoxIcon icon)
    {
        this.LastDialogMessageForTests = text;
        if (this.SuppressMessageBoxesForTests)
        {
            return;
        }

        MessageBox.Show(this, text, caption, MessageBoxButtons.OK, icon);
    }

    private void ReportProblemButtonClick(object? sender, EventArgs e)
    {
        try
        {
            var result = ProblemReporter.CreateReport(this._clientDir);
            this.SetTransientProgress(result.ZipPath);
            var summary = ProblemReporter.FormatReportSummary(result, this._language);
            this.ShowMessageBoxOrCapture(
                summary,
                LauncherLocalization.Get("ReportProblem", this._language),
                MessageBoxIcon.Information);
            this.ClearTransientProgress();
            if (this.SuppressMessageBoxesForTests)
            {
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{result.ZipPath}\"") { UseShellExecute = true });
            }
            catch (Exception)
            {
                // Ignore in headless environments.
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            this.ShowMessageBoxOrCapture(
                ex.Message,
                LauncherLocalization.Get("ReportProblem", this._language),
                MessageBoxIcon.Warning);
        }
    }
}

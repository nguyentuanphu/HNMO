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
using HNMO.ClientLauncher.Core;

/// <summary>
/// The main window of the HNMO desktop launcher (Mock-up V2 aligned).
/// </summary>
public partial class MainForm : Form
{
    private static Color ToDrawing(BrandRgb c) => Color.FromArgb(c.R, c.G, c.B);

    private LauncherBrandPalette _palette = LauncherBrandPalette.Default;
    private Color BgWindow => ToDrawing(this._palette.BgWindow);
    private Color BgCard => ToDrawing(this._palette.BgCard);
    private Color BgInner => ToDrawing(this._palette.BgInner);
    private Color BgButton => ToDrawing(this._palette.BgButton);
    private Color BgChipSelected => ToDrawing(this._palette.BgChipSelected);
    private Color BorderMuted => ToDrawing(this._palette.BorderMuted);
    private Color ControlBorder => ToDrawing(this._palette.ControlBorder);
    private Color Gold => ToDrawing(this._palette.Accent);
    private Color GoldOnPanel => ToDrawing(this._palette.AccentOnPanel);
    private Color DarkInk => ToDrawing(this._palette.AccentInk);
    private Color TextLight => ToDrawing(this._palette.TextPrimary);
    private Color TextOnWindow => ToDrawing(this._palette.TextOnWindow);
    private Color TextMuted => ToDrawing(this._palette.TextMuted);
    private Color PlayButtonDisabledBackColor => ToDrawing(this._palette.PlayDisabledBack);
    private Color PlayButtonDisabledForeColor => ToDrawing(this._palette.PlayDisabledFore);
    private static readonly Color StatusGreen = Color.FromArgb(158, 214, 174);
    private static readonly Color StatusAmber = Color.FromArgb(241, 198, 126);
    private static readonly Color StatusRed = Color.FromArgb(245, 166, 143);

    private readonly DpapiCredentialStore _credentialStore;
    private readonly string _catalogPath;
    private readonly HttpClient _httpClient;
    private readonly HttpClient _downloadHttpClient;
    private readonly bool _ownsHttpClient;
    private readonly ServerLogoLoader _logoLoader;
    private readonly bool _ownsLogoLoader;
    private readonly List<SavedServerEntry> _servers = new();
    private readonly List<SavedServerEntry> _lanServers = new();
    private readonly List<SavedServerEntry> _publicServers = new();
    private bool _showPublicDirectory;
    private bool _serverDirectoryTabsAttached;
    private FlowLayoutPanel? _serverDirectoryTabsPanel;
    private Button? _savedServersTabButton;
    private Button? _communityServersTabButton;
    private readonly HostProfileResult _hostProfile;
    private readonly CancellationTokenSource _lifetimeCts = new();
    private readonly Dictionary<(float Size, FontStyle Style), Font> _fontCache = new();
    private string _clientDir;
    private CancellationTokenSource? _activeLogoCts;
    private SavedServerEntry? _boundLogoServer;
    private string? _boundLogoUrl;
    private int _logoRequestGeneration;
    private int _serverRefreshGeneration;
    private bool _isPhoneButtonShown;
    private bool _isRelayoutingShell;
    private bool _isRelayoutingServerCards;
    private bool _isPlayButtonHovered;
    private bool _isPlayButtonPressed;
    private bool _isResuming;
    private bool _resourcesDisposed;
    private volatile bool _isClosingOrDisposed;
    private Icon? _ownedLauncherIcon;
    private bool _hasBrandWindowIcon;
    private bool _suppressDesktopShortcutEvent;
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
    private WssRelayForwarder? _relayForwarder;
    private readonly List<Process> _relayGameProcesses = new();
    private bool _isLaunchingGame;
    private bool _isSigningInWithPassword;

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
        this.InitializeServerDirectoryTabs();
        this._catalogPath = ServerCatalog.DefaultPath;
        this._credentialStore = new DpapiCredentialStore();
        this._logoLoader = logoLoader;
        this._ownsLogoLoader = ownsLogoLoader;
        this._ownsHttpClient = httpClient is null;
        this._httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        this._downloadHttpClient = httpClient ?? ClientHostUpdater.CreateDownloadHttpClient();
        this._clientDir = string.IsNullOrWhiteSpace(clientDirOverride) ? HostProfileLoader.LauncherDirectory : clientDirOverride;
        var recovery = ClientUpdateTransactionStore.RecoverOnStartup(this._clientDir);
        this._recoveryRequired = recovery.RecoveryRequired;
        this._recoveryErrorMessage = recovery.Message;
        if (LauncherPaths.TryGetUserDataDirectory() is not null)
        {
            this._language = Core.ClientSettings.Load(LauncherPaths.LauncherSettingsPath).Language == "vi" ? "vi" : "en";
        }

        this.TryLoadLauncherIcon();
        this._hostProfile = HostProfileLoader.Load(this._clientDir);
        this._servers.AddRange(ServerCatalog.Load(this._catalogPath));
        this._credentialStore.MoveKeys(Core.ServerCatalog.FindMovedLogins(this._servers, s => s.GetLegacyCredentialKey(), s => s.GetCredentialKey()).Values);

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
        ApplyDarkScrollbarTheme(this._bodyScrollHost);
        ApplyDarkScrollbarTheme(this._serverCardsPanel);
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
        this.AcceptButton = this._playButton;
        foreach (var btn in new[]
        {
            this._settingsButton,
            this._supportButton,
            this._langToggleButton,
            this._viewServerNewsButton,
            this._resumeButton,
            this._viewAllNewsButton,
            this._serverMenuButton,
            this._signInWebsiteButton,
            this._playInBrowserButton,
            this._playOnPhoneButton,
            this._usePasswordButton,
        })
        {
            this.AttachTouchFocusRing(btn);
        }

        this.ConfigureTabOrder();
        this._signInWebsiteButton.Paint += this.SecondaryButtonPaint;
        this._playInBrowserButton.Paint += this.SecondaryButtonPaint;
        this._playOnPhoneButton.Paint += this.SecondaryButtonPaint;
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

    /// <summary>Gets a value indicating whether the window icon currently shows a host brand logo instead of the default HNMO icon.</summary>
    internal bool HasBrandWindowIconForTests => this._hasBrandWindowIcon;

    /// <summary>Gets the opt-in desktop shortcut checkbox (for launcher tests).</summary>
    internal CheckBox DesktopShortcutCheckBoxForTests => this._desktopShortcutCheckBox;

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

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal float TestDpiScale { get; set; }

    private float CurrentDpiScale => Math.Max(1F, this.DeviceDpi / 96F);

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

    /// <summary>Gets or sets an optional test hook overriding TCP ping checks during launch.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<string, int, Task<int?>>? MeasurePingOverrideForTests { get; set; }

    /// <summary>Gets or sets an optional factory creating the relay forwarder during launch tests.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<WssRelayForwarder>? CreateRelayForwarderForTests { get; set; }

    /// <summary>Gets or sets an optional confirmation hook when closing while a relay-started game is running.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<bool>? ConfirmCloseWhileRelayGameRunningForTests { get; set; }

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

    /// <summary>Gets the resolved server catalog file path used by this form (for tests).</summary>
    internal string CatalogPathForTests => this._catalogPath;

    /// <summary>Gets the combined list of saved and deduplicated LAN-discovered servers, or public directory servers when the Community tab is active.</summary>
    internal IReadOnlyList<SavedServerEntry> DisplayedServers
    {
        get
        {
            if (this._showPublicDirectory)
            {
                return this._publicServers;
            }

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

    /// <summary>Gets the currently cached Hub public directory servers (for tests).</summary>
    internal IReadOnlyList<SavedServerEntry> PublicDirectoryServers => this._publicServers;

    /// <summary>Switches between Saved &amp; Local and Community tabs (for tests).</summary>
    internal void SetPublicDirectoryModeForTests(bool showPublic)
    {
        this._showPublicDirectory = showPublic;
        this.UpdateServerTabsAppearance();
        this.RebuildServerCards();
        this.BindSelectedServer();
    }

    /// <summary>Sets Hub public directory servers directly (for tests).</summary>
    internal void SetPublicDirectoryServersForTests(IEnumerable<SavedServerEntry> servers)
    {
        this._publicServers.Clear();
        this._publicServers.AddRange(servers);
        if (this._publicServers.Count > 0)
        {
            this.EnsureServerDirectoryTabsAttached();
        }

        if (this._showPublicDirectory)
        {
            this.RebuildServerCards();
            this.BindSelectedServer();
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
        var focusedChipSeasonId = (this.ActiveControl as Button)?.Tag is ServerSeasonOption opt ? opt.Id : null;
        var previousActive = this.ActiveControl;
        var typedUser = this._usernameTextBox.Text;
        var typedPass = this._passwordTextBox.Text;
        var passwordOpen = this._passwordRowPanel.Visible;
        this._language = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase) ? "vi" : "en";
        this.ClearTransientProgress();
        this.ApplyLocalization();
        if (!string.IsNullOrEmpty(typedUser))
        {
            this._usernameTextBox.Text = typedUser;
        }

        if (!string.IsNullOrEmpty(typedPass))
        {
            this._passwordTextBox.Text = typedPass;
        }

        this._passwordTable.Visible = true;
        this._passwordRowPanel.Visible = passwordOpen;
        this.RelayoutShellContent();
        this.ConfigureTabOrder();
        if (!string.IsNullOrEmpty(focusedChipSeasonId))
        {
            var matchingChip = this._realmChipsPanel.Controls
                .OfType<Button>()
                .FirstOrDefault(b => b.Tag is ServerSeasonOption s && string.Equals(s.Id, focusedChipSeasonId, StringComparison.OrdinalIgnoreCase));
            matchingChip?.Focus();
        }
        else if (previousActive is not null && !previousActive.IsDisposed && previousActive.CanFocus)
        {
            previousActive.Focus();
        }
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
        if (this.TryStageJoinRequest(joinRequest, confirmUntrustedPublic: true) is not { } selected)
        {
            return;
        }

        this._showPublicDirectory = false;
        this.UpdateServerTabsAppearance();
        this.RefreshServerList(selected);
        if (this.WindowState == FormWindowState.Minimized)
        {
            this.WindowState = FormWindowState.Normal;
        }

        this.Activate();
        _ = this.HandleJoinedServerAsync(selected);
    }

    /// <summary>Builds the default offline season list including Arena and Classic 0.97d when live metadata is unavailable.</summary>
    /// <param name="basePort">Primary connect server port.</param>
    /// <returns>The ordered list of fallback realms (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</returns>
    internal static IReadOnlyList<ServerSeasonOption> BuildOfflineFallbackSeasons(int basePort = 44406)
    {
        var effectiveBase = basePort is >= 1 and <= 65535 ? basePort : 44406;
        var s9Port = effectiveBase + ServerCatalog.GetDefaultSeasonPortOffset("s9") <= 65535
            ? effectiveBase + ServerCatalog.GetDefaultSeasonPortOffset("s9")
            : 44506;
        var arenaPort = effectiveBase + ServerCatalog.GetDefaultSeasonPortOffset("arena") <= 65535
            ? effectiveBase + ServerCatalog.GetDefaultSeasonPortOffset("arena")
            : 44606;
        var classicPort = effectiveBase + ServerCatalog.GetDefaultSeasonPortOffset("classic") <= 65535
            ? effectiveBase + ServerCatalog.GetDefaultSeasonPortOffset("classic")
            : 44706;
        return new List<ServerSeasonOption>
        {
            new() { Id = "s6", Name = "Season 6.3", Badge = "S6.3", Port = effectiveBase, Online = true },
            new() { Id = "s9", Name = "Season 9", Badge = "S9", Port = s9Port, Online = true },
            new() { Id = "arena", Name = "Arena", Badge = "Arena", Port = arenaPort, Online = true },
            new() { Id = "classic", Name = "Classic 0.97d", Badge = "Classic", Port = classicPort, Online = true },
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
        this.ApplyBrandTheme(entry);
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

        var scale = this.CurrentDpiScale;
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

    /// <summary>Rebuilds DPI-sensitive dynamic controls and clamps bounds when moving to a display with a different DPI scale factor.</summary>
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        this.HandleDpiChanged();
    }

    /// <summary>Re-clamps responsive bounds when parent DPI changes.</summary>
    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        this.HandleDpiChanged();
    }

    private void HandleDpiChanged()
    {
        if (this._isClosingOrDisposed || this.IsDisposed || this.Disposing)
        {
            return;
        }

        this.RebuildServerCards();
        this.RebuildRealmChips(this._selectedServer);
        this.ApplyResponsiveBounds(Screen.FromControl(this).WorkingArea, clampPosition: false);
        this.LayoutHeroActionsRow();
        this.LayoutNewsHeaderRow();
    }

    /// <summary>Builds the Mock-up V2 Support modal content without blocking tests.</summary>
    internal Form CreateSupportDialog()
    {
        var dialog = new Form
        {
            ClientSize = new Size(460, 400),
            BackColor = BgWindow,
            ForeColor = TextLight,
            Font = this.GetCachedFont(9.5F),
            Text = LauncherLocalization.Get("ClientSupportTitle", this._language),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
        };
        dialog.SuspendLayout();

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
                    Font = this.GetCachedFont(8.5F, FontStyle.Bold),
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

        var scale = this.CurrentDpiScale;
        var minTouchH = (int)Math.Round(40F * scale);
        foreach (var (label, url) in links)
        {
            var linkBtn = new Button
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(0, minTouchH),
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
                    linkBtn.FlatAppearance.BorderColor = ControlBorder;
                    linkBtn.FlatAppearance.BorderSize = 1;
                    linkBtn.Click += (_, _) => OpenUrlSafely(url);
                    linkFlow.Controls.Add(linkBtn);
                }

                stack.Controls.Add(linkFlow);
            }
        }

        var closeBtn = new Button
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(100, (int)Math.Round(40F * Math.Max(1F, this.DeviceDpi / 96F))),
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 8, 0, 0),
            Padding = new Padding(12, 4, 12, 4),
            FlatStyle = FlatStyle.Flat,
            BackColor = BgButton,
            ForeColor = TextLight,
            Text = LauncherLocalization.Get("Close", this._language),
            DialogResult = DialogResult.OK,
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
        };
        closeBtn.FlatAppearance.BorderColor = ControlBorder;
        closeBtn.FlatAppearance.BorderSize = 1;
        stack.Controls.Add(closeBtn);

        scrollHost.Controls.Add(stack);
        dialog.Controls.Add(scrollHost);
        dialog.CancelButton = closeBtn;
        return this.ConfigureResponsiveModalDialog(dialog);
    }

    /// <summary>Builds the Mock-up V2 <c>⋯</c> Server List Actions modal without blocking tests.</summary>
    internal Form CreateServerMenuDialog()
    {
        var dialog = new Form
        {
            ClientSize = new Size(420, 250),
            BackColor = BgWindow,
            ForeColor = TextLight,
            Font = this.GetCachedFont(9.5F),
            Text = LauncherLocalization.Get("ServerListActionsTitle", this._language),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
        };
        dialog.SuspendLayout();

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

        var selectedSaved = this._selectedServer is not null
            ? this._servers.FirstOrDefault(s => ReferenceEquals(s, this._selectedServer) || AreSameServer(s, this._selectedServer))
            : null;
        if (selectedSaved is not null)
        {
            stack.Controls.Add(this.BuildModalActionCard(
                LauncherLocalization.Get("EditServerShort", this._language),
                string.Format(CultureInfo.CurrentCulture, LauncherLocalization.Get("EditServerDetail", this._language), selectedSaved.Name),
                () =>
                {
                    dialog.Close();
                    this.ShowEditServerPrompt(selectedSaved);
                }));

            stack.Controls.Add(this.BuildModalActionCard(
                LauncherLocalization.Get("RemoveServerShort", this._language),
                string.Format(CultureInfo.CurrentCulture, LauncherLocalization.Get("RemoveServerDetail", this._language), selectedSaved.Name),
                () =>
                {
                    dialog.Close();
                    this.PromptRemoveServer(selectedSaved);
                }));
        }

        var closeBtn = new Button
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(100, (int)Math.Round(40F * Math.Max(1F, this.DeviceDpi / 96F))),
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 8, 0, 0),
            Padding = new Padding(12, 4, 12, 4),
            FlatStyle = FlatStyle.Flat,
            BackColor = BgButton,
            ForeColor = TextLight,
            Text = LauncherLocalization.Get("Close", this._language),
            DialogResult = DialogResult.Cancel,
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
        };
        closeBtn.FlatAppearance.BorderColor = ControlBorder;
        closeBtn.FlatAppearance.BorderSize = 1;
        stack.Controls.Add(closeBtn);

        scrollHost.Controls.Add(stack);
        dialog.Controls.Add(scrollHost);
        dialog.CancelButton = closeBtn;
        return this.ConfigureResponsiveModalDialog(dialog);
    }

    /// <summary>Builds the Mock-up V2 full News feed modal without blocking tests.</summary>
    /// <summary>Creates the window with the QR codes for phones.</summary>
    /// <param name="server">The server.</param>
    /// <returns>The window.</returns>
    internal Form CreatePhoneDialog(SavedServerEntry server)
    {
        var scale = this.CurrentDpiScale;
        int Scaled(int value) => (int)Math.Round(value * scale);
        var dialog = new Form
        {
            BackColor = this.BgWindow,
            ForeColor = this.TextOnWindow,
            Font = this.GetCachedFont(9.5F),
            Text = $"{server.Name} — {LauncherLocalization.Get("PhoneTitle", this._language)}",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
        };
        var columns = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = server.PhonePlay.Count,
            Padding = new Padding(Scaled(18)),
            BackColor = this.BgWindow,
        };
        var hint = new Label
        {
            AutoSize = true,
            MaximumSize = new Size((Scaled(260) * server.PhonePlay.Count) - Scaled(12), 0),
            Margin = new Padding(0, 0, 0, Scaled(12)),
            ForeColor = this.TextOnWindow,
            Text = LauncherLocalization.Get("PhoneHint", this._language),
            UseMnemonic = false,
        };
        columns.Controls.Add(hint, 0, 0);
        columns.SetColumnSpan(hint, server.PhonePlay.Count);
        for (var i = 0; i < server.PhonePlay.Count; i++)
        {
            var address = server.PhonePlay[i];
            var card = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                BackColor = this.BgCard,
                Padding = new Padding(Scaled(12)),
                Margin = new Padding(0, 0, i < server.PhonePlay.Count - 1 ? Scaled(12) : 0, 0),
            };
            card.Paint += this.CardBorderPaint;
            var title = address.NeedsTailscale ? "Tailscale" : LauncherLocalization.Get("PhoneHome", this._language);
            card.Controls.Add(Line(title, this.TextLight, this.GetCachedFont(10.5F, FontStyle.Bold)));
            card.Controls.Add(new PictureBox
            {
                Size = new Size(Scaled(220), Scaled(220)),
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.White,
                Margin = new Padding(0, Scaled(8), 0, Scaled(8)),
                Image = ReadQrPicture(address.QrPng),
                AccessibleName = $"{title}: {address.Url}",
            });
            card.Controls.Add(Line(address.Url, this.TextLight, this.GetCachedFont(9F)));
            card.Controls.Add(Line(LauncherLocalization.Get(address.NeedsTailscale ? "PhoneTailscaleHint" : "PhoneHomeHint", this._language), this.TextMuted, this.GetCachedFont(8.5F)));
            columns.Controls.Add(card, i, 1);
        }

        dialog.Controls.Add(columns);
        dialog.Disposed += (_, _) =>
        {
            foreach (var picture in columns.Controls.OfType<FlowLayoutPanel>().SelectMany(card => card.Controls.OfType<PictureBox>()))
            {
                picture.Image?.Dispose();
            }
        };
        return dialog;

        Label Line(string text, Color color, Font font) => new()
        {
            AutoSize = true,
            MaximumSize = new Size(Scaled(220), 0),
            Margin = new Padding(0, 0, 0, Scaled(4)),
            ForeColor = color,
            BackColor = Color.Transparent,
            Font = font,
            Text = text,
            UseMnemonic = false,
        };
    }

    /// <summary>Reads the picture; a server may send one which isn't any, then only the address stands there.</summary>
    private static Bitmap? ReadQrPicture(byte[] png)
    {
        try
        {
            using var stream = new MemoryStream(png);
            using var loaded = Image.FromStream(stream);
            return new Bitmap(loaded);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    internal Form CreateNewsModal(SavedServerEntry s)
    {
        var dialog = new Form
        {
            ClientSize = new Size(540, 440),
            BackColor = BgWindow,
            ForeColor = TextLight,
            Font = this.GetCachedFont(9.5F),
            Text = $"{s.Name} — {LauncherLocalization.Get("ServerNews", this._language)}",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
        };
        dialog.SuspendLayout();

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
                Font = this.GetCachedFont(8.5F, FontStyle.Bold),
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
                    Font = this.GetCachedFont(7.5F, FontStyle.Bold),
                    Text = notice.GetKind(this._language),
                    UseMnemonic = false,
                };

                var timeLbl = new Label
                {
                    Dock = DockStyle.Fill,
                    AutoSize = true,
                    Margin = Padding.Empty,
                    ForeColor = TextMuted,
                    Font = this.GetCachedFont(8F),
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
                    Font = this.GetCachedFont(10F, FontStyle.Bold),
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
                        Font = this.GetCachedFont(8.5F),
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
            MinimumSize = new Size(100, (int)Math.Round(40F * Math.Max(1F, this.DeviceDpi / 96F))),
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0, 8, 0, 0),
            Padding = new Padding(12, 4, 12, 4),
            FlatStyle = FlatStyle.Flat,
            BackColor = BgButton,
            ForeColor = TextLight,
            Text = LauncherLocalization.Get("Close", this._language),
            DialogResult = DialogResult.Cancel,
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
        };
        closeBtn.FlatAppearance.BorderColor = ControlBorder;
        closeBtn.FlatAppearance.BorderSize = 1;
        stack.Controls.Add(closeBtn);

        scrollHost.Controls.Add(stack);
        dialog.Controls.Add(scrollHost);
        dialog.CancelButton = closeBtn;
        return this.ConfigureResponsiveModalDialog(dialog);
    }

    /// <inheritdoc />
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (this._isClosingOrDisposed || this.IsDisposed || this.Disposing)
        {
            return;
        }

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
            // Do not start a competing RefreshServerDetailsAsync that cancels HandleJoinedServerAsync's generation.
            _ = this.HandleJoinedServerAsync(joined);
            _ = this.DiscoverLanServersAsync();
            return;
        }

        if (this._isResuming)
        {
            _ = this.DiscoverLanServersAsync();
            return;
        }

        _ = this.RefreshSelectedAndDiscoverLanAsync();
    }

    /// <inheritdoc />
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        this.HandleFormClosingWithRelayCheck(e);
        base.OnFormClosing(e);
    }

    internal void TrackRelayGameProcess(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);
        this._relayGameProcesses.RemoveAll(static p => !IsProcessStillRunning(p));
        this._relayGameProcesses.Add(process);
    }

    internal bool HasRunningRelayGame()
    {
        if (this._relayForwarder is null)
        {
            return false;
        }

        this._relayGameProcesses.RemoveAll(static p => !IsProcessStillRunning(p));
        return this._relayGameProcesses.Count > 0;
    }

    internal void HandleFormClosingWithRelayCheck(FormClosingEventArgs e)
    {
        if (e.Cancel
            || (e.CloseReason != CloseReason.UserClosing && e.CloseReason != CloseReason.None)
            || !this.HasRunningRelayGame())
        {
            return;
        }

        var body = LauncherLocalization.Get("RelayGameStillRunningBody", this._language);
        var title = LauncherLocalization.Get("RelayGameStillRunningTitle", this._language);
        bool confirmClose;
        if (this.ConfirmCloseWhileRelayGameRunningForTests is not null)
        {
            this.LastDialogMessageForTests = body;
            confirmClose = this.ConfirmCloseWhileRelayGameRunningForTests();
        }
        else if (this.SuppressMessageBoxesForTests)
        {
            this.LastDialogMessageForTests = body;
            confirmClose = false;
        }
        else
        {
            confirmClose = MessageBox.Show(
                this,
                body,
                title,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        if (!confirmClose)
        {
            e.Cancel = true;
            this.WindowState = FormWindowState.Minimized;
        }
    }

    private static bool IsProcessStillRunning(Process process)
    {
        try
        {
            return !process.HasExited;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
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
        if (!disposing || this._resourcesDisposed)
        {
            return;
        }

        this._resourcesDisposed = true;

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

        if (!this.IsDisposed && this.IsHandleCreated)
        {
            this.Icon = null;
        }

        this._ownedLauncherIcon?.Dispose();
        this._ownedLauncherIcon = null;

        this._relayForwarder?.Dispose();
        this._relayForwarder = null;

        if (this._ownsHttpClient)
        {
            this._httpClient.Dispose();
            this._downloadHttpClient.Dispose();
        }
    }

    private void DisposeCachedFonts()
    {
        foreach (var font in this._fontCache.Values)
        {
            font.Dispose();
        }

        this._fontCache.Clear();
    }

    private Font GetCachedFont(float size, FontStyle style = FontStyle.Regular)
    {
        if (this._fontCache.TryGetValue((size, style), out var cached))
        {
            return cached;
        }

        var font = new Font("Segoe UI", size, style);
        this._fontCache[(size, style)] = font;
        return font;
    }

    private bool TryGetLifetimeToken(out CancellationToken token)
    {
        token = CancellationToken.None;
        if (this._isClosingOrDisposed || this.IsDisposed || this.Disposing)
        {
            return false;
        }

        try
        {
            token = this._lifetimeCts.Token;
            return !token.IsCancellationRequested;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    private bool IsLifetimeAlive(CancellationToken token) =>
        !this._isClosingOrDisposed && !this.IsDisposed && !this.Disposing && !token.IsCancellationRequested;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hWnd, string? pszSubAppName, string? pszSubIdList);

    private static void ApplyDarkScrollbarTheme(Control control)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        void Apply()
        {
            try
            {
                if (control.IsHandleCreated && !control.IsDisposed)
                {
                    _ = SetWindowTheme(control.Handle, "DarkMode_Explorer", null);
                }
            }
            catch (Exception)
            {
                // Keep default scrollbar theme if uxtheme is unavailable.
            }
        }

        if (control.IsHandleCreated)
        {
            Apply();
        }
        else
        {
            control.HandleCreated += (_, _) => Apply();
        }
    }

    private static bool AreSameServer(SavedServerEntry a, SavedServerEntry b)
    {
        if (!string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase) || a.Port != b.Port)
        {
            return false;
        }

        var originA = HNMO.ClientLauncher.Core.ServerCatalog.NormalizeWebsiteOrigin(a.WebsiteUrl);
        var originB = HNMO.ClientLauncher.Core.ServerCatalog.NormalizeWebsiteOrigin(b.WebsiteUrl);
        if (originA is not null && originB is not null && !string.Equals(originA, originB, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(a.ServerId) && !string.IsNullOrWhiteSpace(b.ServerId))
        {
            return string.Equals(a.ServerId, b.ServerId, StringComparison.OrdinalIgnoreCase);
        }

        return true;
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

    private Bitmap BuildMonogramLogo(string serverName)
    {
        var bmp = new Bitmap(46, 46);
        using var g = Graphics.FromImage(bmp);
        g.Clear(this.BgInner);
        using var brush = new SolidBrush(this.Gold);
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
        using var textBrush = new SolidBrush(this.DarkInk);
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
            Font = this.GetCachedFont(10F, FontStyle.Bold),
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
            Font = this.GetCachedFont(8.5F),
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
            Font = this.GetCachedFont(12F, FontStyle.Bold),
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

    // The list stays in memory when the disk refuses it: that must not stop the player from playing.
    private void SaveCatalog(string? catalogPath = null)
    {
        try
        {
            ServerCatalog.Save(this._servers, catalogPath ?? this._catalogPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.SetTransientProgress(string.Format(
                CultureInfo.CurrentCulture,
                LauncherLocalization.Get("ServersSaveFailed", this._language),
                ex.Message));
        }
    }

    private SavedServerEntry StageJoinRequest(JoinRequest joinRequest) =>
        this.TryStageJoinRequest(joinRequest, confirmUntrustedPublic: false)
        ?? ServerCatalog.UpsertFromJoin(this._servers, joinRequest with { Ticket = null, Username = null });

    private SavedServerEntry? TryStageJoinRequest(JoinRequest joinRequest, bool confirmUntrustedPublic)
    {
        var sanitized = joinRequest with { Ticket = null, Username = null };
        var joinOrigin = HNMO.ClientLauncher.Core.ServerCatalog.NormalizeWebsiteOrigin(sanitized.WebsiteUrl);
        var alreadySaved = this._servers.Any(s =>
            string.Equals(s.Host, sanitized.Host, StringComparison.OrdinalIgnoreCase)
            && s.Port == sanitized.Port
            && (joinOrigin is null
                || (HNMO.ClientLauncher.Core.ServerCatalog.NormalizeWebsiteOrigin(s.WebsiteUrl) is { } savedOrigin
                    ? string.Equals(savedOrigin, joinOrigin, StringComparison.OrdinalIgnoreCase)
                    : HNMO.ClientLauncher.Core.ServerCatalog.IsWebsiteOfHost(joinOrigin, s.Host))));

        if (confirmUntrustedPublic &&
            !this.SuppressMessageBoxesForTests &&
            !alreadySaved &&
            !HNMO.ClientLauncher.Core.ServerDirectoryClient.IsPrivateOrLoopbackOrLinkLocalHost(sanitized.Host))
        {
            var prompt = string.Format(
                CultureInfo.CurrentCulture,
                LauncherLocalization.Get("UntrustedJoinPrompt", this._language),
                string.IsNullOrWhiteSpace(sanitized.Name) ? sanitized.Host : sanitized.Name,
                sanitized.Host,
                sanitized.Port);
            var answer = MessageBox.Show(
                this,
                prompt,
                LauncherLocalization.Get("UntrustedJoinTitle", this._language),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (answer != DialogResult.Yes)
            {
                return null;
            }
        }

        var selected = ServerCatalog.UpsertFromJoin(this._servers, sanitized);
        if (!this.SkipCatalogSaveForTests)
        {
            this.SaveCatalog();
        }
        if (!string.IsNullOrWhiteSpace(joinRequest.Ticket) && !string.IsNullOrWhiteSpace(joinRequest.Username))
        {
            this._pendingTicketUser = joinRequest.Username;
            this._pendingTicket = joinRequest.Ticket;
        }

        return selected;
    }

    private async Task HandleJoinedServerAsync(SavedServerEntry entry)
    {
        if (!this.TryGetLifetimeToken(out var ct))
        {
            return;
        }

        var refreshed = await this.RefreshServerDetailsAsync(entry).ConfigureAwait(true);
        if (!refreshed || !this.IsLifetimeAlive(ct) || this._isUpdating || !ReferenceEquals(this._selectedServer, entry))
        {
            return;
        }

        if (this._pendingTicket is { Length: > 0 } ticket && this._pendingTicketUser is { Length: > 0 } user)
        {
            if (!await this.EnsureUpdateClearedBeforeLaunchAsync(entry).ConfigureAwait(true))
            {
                return;
            }

            if (!this.IsLifetimeAlive(ct) || this._isUpdating || !ReferenceEquals(this._selectedServer, entry))
            {
                return;
            }

            this._pendingTicket = null;
            this._pendingTicketUser = null;
            var launchTicket = ticket;
            if (!string.IsNullOrWhiteSpace(entry.WebsiteUrl))
            {
                var (ok, gameTicket, errorMsg) = await this.RedeemDesktopTicketAsync(entry, user, ticket, ct).ConfigureAwait(true);
                if (!this.IsLifetimeAlive(ct) || this._isUpdating || !ReferenceEquals(this._selectedServer, entry))
                {
                    return;
                }

                if (!ok || string.IsNullOrWhiteSpace(gameTicket))
                {
                    this.ShowMessageBoxOrCapture(
                        errorMsg ?? LauncherFailureMessages.SignInRefused(string.Equals(this._language, "vi", StringComparison.OrdinalIgnoreCase) ? LauncherLanguage.Vietnamese : LauncherLanguage.English),
                        LauncherLocalization.Get("AppTitle", this._language),
                        MessageBoxIcon.Warning);
                    return;
                }

                launchTicket = gameTicket;
            }

            await this.LaunchGameForServerAsync(entry, user, launchTicket).ConfigureAwait(true);
        }
    }

    private async Task<(bool Ok, string? GameTicket, string? ErrorMessage)> RedeemDesktopTicketAsync(
        SavedServerEntry entry,
        string loginName,
        string ticket,
        CancellationToken cancellationToken)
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
            using var response = await this._httpClient.PostAsync(redeemUri, content, cancellationToken).ConfigureAwait(true);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(true);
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
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return (false, null, null);
        }
        catch (Exception ex)
        {
            var lang = string.Equals(this._language, "vi", StringComparison.OrdinalIgnoreCase) ? LauncherLanguage.Vietnamese : LauncherLanguage.English;
            return (false, null, LauncherFailureMessages.FormatException(ex, lang));
        }
    }

    /// <summary>Selects the requested server (and optional season) and brings the launcher window to the front.</summary>
    /// <param name="serverKey">Server key or identifier passed by a second launcher launch (e.g. desktop shortcut).</param>
    /// <param name="season">Optional season identifier.</param>
    public void ReceiveExternalServerSelection(string serverKey, string? season)
    {
        if (this._isClosingOrDisposed || this.IsDisposed || this.Disposing || string.IsNullOrWhiteSpace(serverKey))
        {
            return;
        }

        var match = this._servers.FirstOrDefault(x =>
            string.Equals(x.Key, serverKey, StringComparison.OrdinalIgnoreCase)
            || string.Equals(x.ServerId, serverKey, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            if (!string.IsNullOrWhiteSpace(season))
            {
                match.SelectedSeason = season.Trim();
            }

            this.RefreshServerList(match);
        }

        if (this.WindowState == FormWindowState.Minimized)
        {
            this.WindowState = FormWindowState.Normal;
        }

        this.BringToFront();
        this.Activate();
    }

    private void ReplaceOwnedLauncherIcon(Icon nextIcon, bool isBrandIcon)
    {
        var previous = this._ownedLauncherIcon;
        this._ownedLauncherIcon = nextIcon;
        this._hasBrandWindowIcon = isBrandIcon;
        this.Icon = nextIcon;
        if (previous is not null && !ReferenceEquals(previous, nextIcon))
        {
            previous.Dispose();
        }
    }

    private void TryLoadLauncherIcon()
    {
        try
        {
            using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("HNMO.ClientLauncher.HNMOIcon.png");
            if (stream is not null)
            {
                using var bmp = new Bitmap(stream);
                var hIcon = bmp.GetHicon();
                try
                {
                    using var borrowed = Icon.FromHandle(hIcon);
                    var cloned = (Icon)borrowed.Clone();
                    this.ReplaceOwnedLauncherIcon(cloned, isBrandIcon: false);
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
                return;
            }

            if (Environment.ProcessPath is { Length: > 0 } exePath)
            {
                var extracted = Icon.ExtractAssociatedIcon(exePath);
                if (extracted is not null)
                {
                    this.ReplaceOwnedLauncherIcon(extracted, isBrandIcon: false);
                }
            }
        }
        catch (Exception)
        {
            // Keep default icon if embedded resource is missing or unreadable.
        }
    }

    private void ApplyWindowIconFromBitmap(Bitmap bitmap)
    {
        try
        {
            var hIcon = bitmap.GetHicon();
            try
            {
                using var borrowed = Icon.FromHandle(hIcon);
                var cloned = (Icon)borrowed.Clone();
                this.ReplaceOwnedLauncherIcon(cloned, isBrandIcon: true);
            }
            finally
            {
                DestroyIcon(hIcon);
            }
        }
        catch (Exception)
        {
            // Keep previous icon if bitmap conversion fails.
        }
    }

    private void SyncDesktopShortcutCheckState(SavedServerEntry? server)
    {
        this._suppressDesktopShortcutEvent = true;
        try
        {
            if (server is null)
            {
                this._desktopShortcutCheckBox.Checked = false;
                this._desktopShortcutCheckBox.Enabled = false;
                return;
            }

            this._desktopShortcutCheckBox.Enabled = true;
            var serverName = string.IsNullOrWhiteSpace(server.Name)
                ? (this._hostProfile.Profile?.DisplayName ?? LauncherLocalization.Get("AppTitle", this._language))
                : server.Name.Trim();
            var serverKey = !string.IsNullOrWhiteSpace(server.Key) ? server.Key.Trim() : server.ServerId?.Trim() ?? string.Empty;
            var desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            this._desktopShortcutCheckBox.Checked = BrandShortcutService.FindExistingShortcutPath(serverName, desktopDir, serverKey) is not null;
        }
        finally
        {
            this._suppressDesktopShortcutEvent = false;
        }
    }

    private void DesktopShortcutCheckedChanged(object? sender, EventArgs e)
    {
        if (this._suppressDesktopShortcutEvent)
        {
            return;
        }

        var server = this._selectedServer;
        if (server is null)
        {
            return;
        }

        var serverName = string.IsNullOrWhiteSpace(server.Name)
            ? (this._hostProfile.Profile?.DisplayName ?? LauncherLocalization.Get("AppTitle", this._language))
            : server.Name.Trim();
        var serverKey = !string.IsNullOrWhiteSpace(server.Key) ? server.Key.Trim() : server.ServerId?.Trim() ?? string.Empty;
        var desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

        if (!this._desktopShortcutCheckBox.Checked)
        {
            BrandShortcutService.RemoveDesktopShortcut(serverName, desktopDir, serverKey);
            return;
        }

        var exePath = Environment.ProcessPath;
        string? brandIcoPath = null;
        if (!string.IsNullOrWhiteSpace(server.LogoUrl)
            && this._logoLoader.TryGetCached(server.LogoUrl!, out var cachedLogo)
            && cachedLogo is Bitmap logoBitmap)
        {
            var candidatePath = BrandShortcutService.ResolveCachedIconPath(server);
            if (!string.IsNullOrWhiteSpace(candidatePath)
                && BrandShortcutService.TryWriteBitmapAsIco(logoBitmap, candidatePath))
            {
                brandIcoPath = candidatePath;
            }
        }

        var args = BrandShortcutService.BuildServerLaunchArguments(server);
        var uniqueLnkPath = BrandShortcutService.ResolveUniqueShortcutPath(serverName, desktopDir, serverKey);
        var plan = BrandShortcutService.BuildDesktopShortcutPlan(
            Path.GetFileNameWithoutExtension(uniqueLnkPath),
            exePath,
            desktopDir,
            brandIcoPath,
            args,
            serverName);

        var ok = plan is not null && BrandShortcutService.CreateOrUpdateDesktopShortcut(plan);
        this._progressLabel.Text = string.Format(
            CultureInfo.CurrentCulture,
            LauncherLocalization.Get(ok ? "ShortcutCreatedStatus" : "ShortcutFailedStatus", this._language),
            serverName);
        if (!ok)
        {
            this._suppressDesktopShortcutEvent = true;
            try
            {
                this._desktopShortcutCheckBox.Checked = false;
            }
            finally
            {
                this._suppressDesktopShortcutEvent = false;
            }
        }
    }

    private async Task RefreshSelectedAndDiscoverLanAsync()
    {
        if (!this.TryGetLifetimeToken(out var ct))
        {
            return;
        }

        var lanTask = this.DiscoverLanServersAsync();
        if (this._selectedServer is { } current)
        {
            await this.RefreshServerDetailsAsync(current).ConfigureAwait(true);
        }

        if (!this.IsLifetimeAlive(ct))
        {
            return;
        }

        await lanTask.ConfigureAwait(true);
    }

    private async Task DiscoverLanServersAsync()
    {
        if (!this.TryGetLifetimeToken(out var ct))
        {
            return;
        }

        try
        {
            var savedLocalPorts = this._servers
                .Where(s => HNMO.ClientLauncher.Core.LanServerDiscovery.IsLoopbackOrUnspecifiedHost(s.Host)
                            && !string.IsNullOrWhiteSpace(s.WebsiteUrl)
                            && Uri.TryCreate(s.WebsiteUrl, UriKind.Absolute, out var u))
                .Select(s => new Uri(s.WebsiteUrl!).Port)
                .Distinct()
                .ToList();

            var hasPendingTicket = !string.IsNullOrWhiteSpace(this._pendingTicket);
            var localProbeTask = hasPendingTicket
                ? Task.FromResult<IReadOnlyList<SavedServerEntry>>(Array.Empty<SavedServerEntry>())
                : LanServerDiscovery.ProbeLocalhostAsync(this._httpClient, savedLocalPorts, cancellationToken: ct);
            var lanProbeTask = LanServerDiscovery.DiscoverAsync(cancellationToken: ct);
            var publicTask = (hasPendingTicket || this.SuppressMessageBoxesForTests)
                ? Task.FromResult<IReadOnlyList<HNMO.ClientLauncher.Core.SavedServerEntry>>(Array.Empty<HNMO.ClientLauncher.Core.SavedServerEntry>())
                : HNMO.ClientLauncher.Core.ServerDirectoryClient.FetchPublicServersAsync(this._httpClient, cancellationToken: ct);

            await Task.WhenAll(localProbeTask, lanProbeTask, publicTask).ConfigureAwait(true);
            if (!this.IsLifetimeAlive(ct))
            {
                return;
            }

            var localResults = await localProbeTask.ConfigureAwait(true);
            var lanResults = await lanProbeTask.ConfigureAwait(true);
            var publicResults = await publicTask.ConfigureAwait(true);

            this._lanServers.Clear();
            foreach (var local in localResults)
            {
                if (!this._lanServers.Any(x => AreSameServer(x, local)))
                {
                    this._lanServers.Add(local);
                }
            }

            foreach (var lan in lanResults)
            {
                if (!this._lanServers.Any(x => AreSameServer(x, lan)))
                {
                    this._lanServers.Add(lan);
                }
            }

            if (publicResults.Count > 0)
            {
                this._publicServers.Clear();
                foreach (var pub in publicResults)
                {
                    this._publicServers.Add(LanServerDiscovery.MapFromCore(pub));
                }

                this.EnsureServerDirectoryTabsAttached();
            }

            if (!this._isUpdating)
            {
                this.RebuildServerCards();
                this.BindSelectedServer();
            }
        }
        catch (Exception)
        {
            // Ignore LAN/directory discovery errors when socket or network is unavailable or cancelled.
        }
    }

    private void InitializeServerDirectoryTabs()
    {
        if (this._serversHeaderTable is null)
        {
            return;
        }

        var tabRow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Margin = new Padding(0, 6, 0, 2),
            BackColor = Color.Transparent,
        };
        this._serverDirectoryTabsPanel = tabRow;

        this._savedServersTabButton = new Button
        {
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            Font = this.GetCachedFont(8.25F, FontStyle.Bold),
            Text = LauncherLocalization.Get("SavedAndLocalTab", this._language),
            Margin = new Padding(0, 0, 6, 0),
            Padding = new Padding(8, 3, 8, 3),
        };
        this._savedServersTabButton.FlatAppearance.BorderSize = 1;
        this._savedServersTabButton.Click += (_, _) =>
        {
            this._showPublicDirectory = false;
            this.UpdateServerTabsAppearance();
            this.RebuildServerCards();
            this.BindSelectedServer();
        };

        this._communityServersTabButton = new Button
        {
            AutoSize = true,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            Font = this.GetCachedFont(8.25F, FontStyle.Bold),
            Text = LauncherLocalization.Get("CommunityTab", this._language),
            Margin = new Padding(0),
            Padding = new Padding(8, 3, 8, 3),
        };
        this._communityServersTabButton.FlatAppearance.BorderSize = 1;
        this._communityServersTabButton.Click += (_, _) =>
        {
            this._showPublicDirectory = true;
            this.UpdateServerTabsAppearance();
            this.RebuildServerCards();
            this.BindSelectedServer();
        };

        tabRow.Controls.Add(this._savedServersTabButton);
        tabRow.Controls.Add(this._communityServersTabButton);
        this.UpdateServerTabsAppearance();
    }

    private void EnsureServerDirectoryTabsAttached()
    {
        if (this._serverDirectoryTabsAttached || this._serversHeaderTable is null || this._serverDirectoryTabsPanel is null)
        {
            return;
        }

        this._serverDirectoryTabsAttached = true;
        this._serversHeaderTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        this._serversHeaderTable.Controls.Add(this._serverDirectoryTabsPanel, 0, 1);
        this._serversHeaderTable.SetColumnSpan(this._serverDirectoryTabsPanel, 2);
        this.UpdateServerTabsAppearance();
    }

    private void UpdateServerTabsAppearance()
    {
        if (this._savedServersTabButton is null || this._communityServersTabButton is null)
        {
            return;
        }

        this._savedServersTabButton.Text = LauncherLocalization.Get("SavedAndLocalTab", this._language);
        this._communityServersTabButton.Text = LauncherLocalization.Get("CommunityTab", this._language);

        this._savedServersTabButton.BackColor = !this._showPublicDirectory ? this.BgChipSelected : this.BgInner;
        this._savedServersTabButton.ForeColor = !this._showPublicDirectory ? this.Gold : this.TextMuted;
        this._savedServersTabButton.FlatAppearance.BorderColor = !this._showPublicDirectory ? this.Gold : this.TextMuted;

        this._communityServersTabButton.BackColor = this._showPublicDirectory ? this.BgChipSelected : this.BgInner;
        this._communityServersTabButton.ForeColor = this._showPublicDirectory ? this.Gold : this.TextMuted;
        this._communityServersTabButton.FlatAppearance.BorderColor = this._showPublicDirectory ? this.Gold : this.TextMuted;
    }

    internal Task<bool> RefreshServerDetailsAsync(SavedServerEntry entry, bool preserveStatusWhenInfoUnavailable = false) =>
        this.RefreshServerDetailsAsync(entry, saveCatalog: true, preserveStatusWhenInfoUnavailable);

    private async Task<bool> RefreshServerDetailsAsync(SavedServerEntry entry, bool saveCatalog, bool preserveStatusWhenInfoUnavailable = false)
    {
        if (!this.TryGetLifetimeToken(out var ct) || !ReferenceEquals(this._selectedServer, entry))
        {
            return false;
        }

        var generation = ++this._serverRefreshGeneration;
        bool IsCurrentRefresh() =>
            this.IsLifetimeAlive(ct)
            && generation == this._serverRefreshGeneration
            && ReferenceEquals(this._selectedServer, entry);

        ServerCatalog.SynchronizeSelectedSeasonPort(entry);
        var initialPort = entry.Port;
        var pingTask = ServerCatalog.MeasurePingAsync(entry.Host, entry.Port, entry.WebsiteUrl, this._httpClient, ct);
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
                return false;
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
            return false;
        }

        if (!IsCurrentRefresh())
        {
            return false;
        }

        ApplyRefreshOutcome(entry, pingMs, live, fetchedLive, preserveStatusWhenInfoUnavailable);

        if (entry.Port != initialPort)
        {
            try
            {
                var updatedPing = await ServerCatalog.MeasurePingAsync(entry.Host, entry.Port, entry.WebsiteUrl, this._httpClient, ct).ConfigureAwait(true);
                if (!IsCurrentRefresh())
                {
                    return false;
                }

                entry.PingMs = updatedPing;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return false;
            }
        }

        if (saveCatalog && !this.SkipCatalogSaveForTests)
        {
            this.SaveCatalog();
        }

        this.RebuildServerCards();
        this.BindSelectedServer();
        this.LayoutNewsHeaderRow();
        this.LayoutHeroActionsRow();
        if (!string.IsNullOrWhiteSpace(entry.LogoUrl))
        {
            _ = this.LoadServerLogoAsync(entry);
        }

        return true;
    }

    private async Task RefreshServerPingAsync(SavedServerEntry entry)
    {
        if (!this.TryGetLifetimeToken(out var ct))
        {
            return;
        }

        var measuredPort = entry.Port;
        int? pingMs;
        try
        {
            pingMs = await ServerCatalog.MeasurePingAsync(entry.Host, measuredPort, entry.WebsiteUrl, this._httpClient, ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }

        if (!this.IsLifetimeAlive(ct) || entry.Port != measuredPort)
        {
            return;
        }

        entry.PingMs = pingMs;
        if (!this.SkipCatalogSaveForTests)
        {
            this.SaveCatalog();
        }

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
                if (cached is Bitmap cachedBmp)
                {
                    this.ApplyWindowIconFromBitmap(cachedBmp);
                }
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
            this.ApplyWindowIconFromBitmap(bitmap);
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

    private sealed class SelectableServerCard : TableLayoutPanel
    {
        public SelectableServerCard(SavedServerEntry server)
        {
            this.Server = server;
            this.SetStyle(ControlStyles.Selectable, true);
            this.TabStop = true;
        }

        public SavedServerEntry Server { get; }

        protected override bool IsInputKey(Keys keyData) =>
            (keyData & Keys.KeyCode) is Keys.Enter or Keys.Space || base.IsInputKey(keyData);
    }

    private void RebuildServerCards()
    {
        if (this._isClosingOrDisposed || this.IsDisposed || this.Disposing)
        {
            return;
        }

        var focusedCardServer = (this.ActiveControl as SelectableServerCard)?.Server;
        this._serverCardsPanel.SuspendLayout();
        this.ClearAndDisposeControls(this._serverCardsPanel);

        var scale = this.CurrentDpiScale;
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
                Font = this.GetCachedFont(8.5F),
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

            var card = new SelectableServerCard(s)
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
                AccessibleRole = AccessibleRole.ListItem,
                AccessibleName = string.IsNullOrWhiteSpace(s.Name) ? s.Host : s.Name,
                Tag = isSelected,
            };
            card.GotFocus += (_, _) => card.Invalidate();
            card.LostFocus += (_, _) => card.Invalidate();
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
                Font = this.GetCachedFont(9F, FontStyle.Bold),
                Text = "●",
                UseMnemonic = false,
                Cursor = Cursors.Hand,
            };

            var normalizedVersion = ServerCatalog.NormalizeVersionString(s.ServerVersion);
            var badgeText = normalizedVersion is not null
                ? normalizedVersion
                : (isLan ? "LAN" : ServerCatalog.GetDefaultSeasonBadge(s.SelectedSeason));
            var badgeLbl = new Label
            {
                AutoSize = true,
                Anchor = AnchorStyles.Right,
                Margin = new Padding((int)Math.Round(8F * scale), 0, 0, 0),
                ForeColor = isSelected ? Gold : TextMuted,
                Font = this.GetCachedFont(8F, FontStyle.Bold),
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
                Font = this.GetCachedFont(9.5F, FontStyle.Bold),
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
                Font = this.GetCachedFont(8F),
                Text = $"{originTag} · {statusWord}{pingPart}",
                AutoEllipsis = true,
                UseMnemonic = false,
                Cursor = Cursors.Hand,
            };

            var captured = s;
            void ClickCard(object? _, EventArgs __) => this.OnServerCardClicked(captured);
            card.Click += ClickCard;
            card.KeyDown += (_, e) =>
            {
                if (e.KeyCode is Keys.Enter or Keys.Space)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    this.OnServerCardClicked(captured);
                }
            };
            dotLbl.Click += ClickCard;
            nameLbl.Click += ClickCard;
            badgeLbl.Click += ClickCard;
            subLbl.Click += ClickCard;

            card.AccessibleDescription = subLbl.Text;
            card.Controls.Add(dotLbl, 0, 0);
            card.Controls.Add(nameLbl, 1, 0);
            card.Controls.Add(badgeLbl, 2, 0);
            card.Controls.Add(subLbl, 1, 1);
            card.SetColumnSpan(subLbl, 2);
            this._serverCardsPanel.Controls.Add(card);
        }

        this._serverCardsPanel.ResumeLayout(true);
        this.RelayoutServerCards();
        this.ConfigureTabOrder();
        if (focusedCardServer is not null)
        {
            var matching = this._serverCardsPanel.Controls
                .OfType<SelectableServerCard>()
                .FirstOrDefault(c => ReferenceEquals(c.Server, focusedCardServer) || AreSameServer(c.Server, focusedCardServer));
            matching?.Focus();
        }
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
            var scale = this.CurrentDpiScale;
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

    /// <summary>Gets the active resolved brand palette (for launcher tests).</summary>
    public LauncherBrandPalette ActiveBrandPalette => this._palette;

    private void ApplyBrandTheme(SavedServerEntry? server)
    {
        this._palette = server is null
            ? LauncherBrandPalette.Default
            : LauncherBrandPalette.FromBrand(server.AccentColor, server.BackgroundColor, server.PanelColor, server.TextColor);

        this.BackColor = this.BgWindow;
        this.ForeColor = this.TextOnWindow;
        this._topBarPanel.BackColor = this.BgWindow;
        this._topActionsPanel.BackColor = this.BgWindow;
        this._brandTilePanel.BackColor = this.Gold;
        this._brandLogoGlyphLabel.ForeColor = this.DarkInk;
        this._brandTitleLabel.ForeColor = this.TextOnWindow;
        this._bodyScrollHost.BackColor = this.BgWindow;
        this._shellTable.BackColor = this.BgWindow;
        this._leftColumnPanel.BackColor = this.BgWindow;
        this._creditFooterPanel.BackColor = this.BgWindow;
        this._developerCreditLabel.ForeColor = this.TextOnWindow;
        this._creditFooterLabel.ForeColor = this.TextOnWindow;

        foreach (var btn in new[] { this._settingsButton, this._supportButton, this._langToggleButton, this._viewAllNewsButton, this._serverMenuButton, this._signInWebsiteButton, this._playInBrowserButton, this._playOnPhoneButton, this._usePasswordButton, this._showPasswordButton, this._repairButton, this._reportProblemButton })
        {
            btn.BackColor = btn.Enabled ? this.BgButton : this.PlayButtonDisabledBackColor;
            btn.ForeColor = btn.Enabled ? this.TextLight : this.PlayButtonDisabledForeColor;
            btn.FlatAppearance.BorderColor = this.ControlBorder;
            btn.Invalidate();
        }

        this._newsPreviewCard.BackColor = this.BgCard;
        this._selectedServerEyebrowLabel.ForeColor = this.TextMuted;
        this._serverNameLabel.ForeColor = this.TextLight;
        this._serverMetaLabel.ForeColor = this.TextMuted;
        this._serverDescriptionLabel.ForeColor = this.TextLight;
        this._newsDividerPanel.BackColor = this.BorderMuted;
        this._newsHeaderLabel.ForeColor = this.TextLight;
        this._newsPreviewInnerPanel.BackColor = this.BgInner;
        this._newsPreviewKindLabel.BackColor = this.BgChipSelected;
        this._newsPreviewKindLabel.ForeColor = this.GoldOnPanel;
        this._newsPreviewTimeLabel.ForeColor = this.TextMuted;
        this._newsPreviewTitleLabel.ForeColor = this.TextLight;
        this._newsPreviewSummaryLabel.ForeColor = this.TextMuted;

        this._playBoxCard.BackColor = this.BgCard;
        this._playBoxTable.BackColor = this.BgCard;
        this._serversHeaderTable.BackColor = this.BgCard;
        this._serversHeaderLabel.ForeColor = this.TextLight;
        this._serverCardsPanel.BackColor = this.BgCard;
        this._realmChipsPanel.BackColor = this.BgCard;
        this._seasonLabel.ForeColor = this.TextMuted;
        this._offlineHintLabel.ForeColor = this.TextMuted;
        this._progressLabel.ForeColor = this.TextMuted;
        this._signInHintLabel.ForeColor = this.TextMuted;
        this._secondaryWebTable.BackColor = this.BgCard;

        this._passwordRowPanel.BackColor = this.BgInner;
        this._passwordTable.BackColor = this.BgInner;
        this._rememberShowRow.BackColor = this.BgInner;
        this._passwordUsernameLabel.ForeColor = this.TextMuted;
        this._passwordLabel.ForeColor = this.TextMuted;
        this._rememberMeCheckBox.ForeColor = this.TextLight;
        this._desktopShortcutCheckBox.ForeColor = this.TextLight;
        this._usernameTextBox.BackColor = this.BgCard;
        this._usernameTextBox.ForeColor = this.TextLight;
        this._passwordTextBox.BackColor = this.BgCard;
        this._passwordTextBox.ForeColor = this.TextLight;
        this._passwordSignInPlayButton.BackColor = this._passwordSignInPlayButton.Enabled ? this.Gold : this.PlayButtonDisabledBackColor;
        this._passwordSignInPlayButton.ForeColor = this._passwordSignInPlayButton.Enabled ? this.DarkInk : this.PlayButtonDisabledForeColor;
        this._passwordSignInPlayButton.FlatAppearance.BorderColor = this._passwordSignInPlayButton.Enabled ? this.Gold : this.ControlBorder;

        this._topBarPanel.Invalidate();
        this._newsPreviewCard.Invalidate();
        this._playBoxCard.Invalidate();
        this._heroPanel.Invalidate();
    }

    private void BindSelectedServer()
    {
        var s = this._selectedServer;
        this.ApplyBrandTheme(s);
        this.SyncDesktopShortcutCheckState(s);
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
            if (this._hasBrandWindowIcon)
            {
                this.TryLoadLauncherIcon();
            }
            this._serverMetaLabel.Text = string.Empty;
            this._serverDescriptionLabel.Text = LauncherLocalization.Get("NoServersYet", this._language);
            this._cachedNewsBadgeLabel.Visible = false;
            this.BindNewsPreview(null);
            this.BindHeroBanner(null, false);
            this.RebuildRealmChips(null);
            this.ApplyPrimaryCtaState(null, false);
            this._signInWebsiteButton.Enabled = false;
            this._playInBrowserButton.Enabled = false;
            this.ShowPhoneButton(false);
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
            if (cachedLogo is Bitmap cachedLogoBmp)
            {
                this.ApplyWindowIconFromBitmap(cachedLogoBmp);
            }
        }
        else
        {
            this.SetLogoImage(BuildMonogramLogo(brandName));
            if (this._hasBrandWindowIcon)
            {
                this.TryLoadLauncherIcon();
            }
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
        var normalizedVer = ServerCatalog.NormalizeVersionString(s.ServerVersion);
        var verPart = normalizedVer is null ? string.Empty : $"  ·  v{normalizedVer}";
        var webPart = s.WebsiteUnreachable ? $"  ·  {LauncherLocalization.Get("WebsiteDoesNotAnswer", this._language)}" : string.Empty;
        this._serverMetaLabel.Text = $"{statusLabel}  ·  {onlineCountText}  ·  {pingText}{verPart}{webPart}";
        this._serverDescriptionLabel.Text = s.Description;

        this.BindHeroBanner(s, needsUpdate);
        this.BindNewsPreview(s);
        this.RebuildRealmChips(s);

        if (this._credentialStore.TryLoad(s.GetCredentialKey(), out var user, out var pass))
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
        this._signInWebsiteButton.Enabled = hasSite && isOnlineOrMaint && !s.WebsiteUnreachable;
        this._playInBrowserButton.Enabled = hasSite && isOnlineOrMaint && !s.WebsiteUnreachable;
        this._signInWebsiteButton.BackColor = this._signInWebsiteButton.Enabled ? this.BgButton : this.PlayButtonDisabledBackColor;
        this._signInWebsiteButton.ForeColor = this._signInWebsiteButton.Enabled ? this.TextLight : this.PlayButtonDisabledForeColor;
        this._playInBrowserButton.BackColor = this._playInBrowserButton.Enabled ? this.BgButton : this.PlayButtonDisabledBackColor;
        this._playInBrowserButton.ForeColor = this._playInBrowserButton.Enabled ? this.TextLight : this.PlayButtonDisabledForeColor;
        this._signInWebsiteButton.Invalidate();
        this._playInBrowserButton.Invalidate();
        this.ShowPhoneButton(isOnlineOrMaint && !s.WebsiteUnreachable && s.PhonePlay.Count > 0);
    }

    /// <summary>Shows the button for phones. The server decides whether there is anything to show.</summary>
    private void ShowPhoneButton(bool visible)
    {
        if (this._isPhoneButtonShown != visible)
        {
            this._isPhoneButtonShown = visible;
            this._playOnPhoneButton.Visible = visible;
            this.RelayoutShellContent();
        }
    }

    private void BindHeroBanner(SavedServerEntry? s, bool needsUpdate)
    {
        var hasBrand = s is not null && (
            (!string.IsNullOrWhiteSpace(s.Name) && !string.Equals(s.Name.Trim(), "HNMO", StringComparison.OrdinalIgnoreCase))
            || !string.IsNullOrWhiteSpace(s.LogoUrl)
            || !string.IsNullOrWhiteSpace(s.AccentColor)
            || !string.IsNullOrWhiteSpace(s.BackgroundColor)
            || !string.IsNullOrWhiteSpace(s.PanelColor)
            || !string.IsNullOrWhiteSpace(s.TextColor));
        var heroName = s is not null && !string.IsNullOrWhiteSpace(s.Name) ? s.Name.Trim() : "HNMO";
        this._heroHeadlineLabel.Text = hasBrand
            ? string.Format(CultureInfo.CurrentCulture, LauncherLocalization.Get("HeroHeadlineBranded", this._language), heroName)
            : LauncherLocalization.Get("HeroHeadline", this._language);
        if (s is null)
        {
            this._heroBadgeLabel.Text = $"● {LauncherLocalization.Get("ChooseServerBadge", this._language)}";
            this._heroBadgeLabel.BackColor = this.BgInner;
            this._heroBadgeLabel.ForeColor = this.TextMuted;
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
            var normalizedVer = ServerCatalog.NormalizeVersionString(s.ServerVersion);
            this._heroBadgeLabel.Text = normalizedVer is null
                ? $"● {LauncherLocalization.Get("UpdateAvailable", this._language)}"
                : $"● {LauncherLocalization.Get("UpdateAvailable", this._language)} ({normalizedVer})";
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
                .FirstOrDefault(x => string.Equals(x.Id, seasonId, StringComparison.OrdinalIgnoreCase))?.Name;
            if (string.IsNullOrWhiteSpace(seasonName) || string.Equals(seasonName, seasonId, StringComparison.OrdinalIgnoreCase))
            {
                seasonName = seasonId.Trim().ToLowerInvariant() switch
                {
                    "s6" => "Season 6.3",
                    "s9" => "Season 9",
                    "arena" => "Arena",
                    "classic" => "Classic 0.97d",
                    _ => seasonId,
                };
            }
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
        var hasNews = notices.Count > 0;
        this._viewAllNewsButton.Visible = hasNews;
        this._viewAllNewsButton.Enabled = s is not null && hasNews;

        if (!hasNews)
        {
            this._newsPreviewKindLabel.Text = LauncherLocalization.Get("News", this._language);
            this._newsPreviewTimeLabel.Text = string.Empty;
            this._newsPreviewTitleLabel.ForeColor = TextMuted;
            this._newsPreviewTitleLabel.Text = LauncherLocalization.Get("NoNews", this._language);
            this._newsPreviewSummaryLabel.Text = string.Empty;
            this.LayoutNewsHeaderRow();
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

    internal (bool SignInEnabled, bool PlayInBrowserEnabled, string MetaText, string DescriptionText, string PlayText, bool OfflineHintVisible) WaySnapshotForTests =>
        (this._signInWebsiteButton.Enabled, this._playInBrowserButton.Enabled, this._serverMetaLabel.Text, this._serverDescriptionLabel.Text, this._playButton.Text, this._offlineHintLabel.Visible);

    /// <summary>Gets a value indicating whether the button for phones is shown.</summary>
    internal bool IsPhoneButtonShown => this._isPhoneButtonShown;

    internal void BindServerForTests(SavedServerEntry? s)
    {
        this._selectedServer = s;
        this.BindSelectedServer();
    }

    internal static void ApplyRefreshOutcome(
        SavedServerEntry entry,
        int? pingMs,
        SavedServerEntry? live,
        bool fetchedLive,
        bool preserveStatusWhenInfoUnavailable)
    {
        entry.PingMs = pingMs;
        if (fetchedLive && live is not null)
        {
            entry.WebsiteUnreachable = false;
            ServerCatalog.ApplyLauncherInfo(entry, live);
        }
        else if (string.IsNullOrWhiteSpace(entry.WebsiteUrl))
        {
            entry.WebsiteUnreachable = false;
            entry.Status = entry.PingMs.HasValue ? "online" : "offline";
        }
        else if (!entry.PingMs.HasValue && !preserveStatusWhenInfoUnavailable)
        {
            // Preserve cached news/notices while transitioning unreachable HTTP/TCP servers to offline.
            entry.WebsiteUnreachable = false;
            entry.Status = "offline";
        }
        else if (entry.PingMs.HasValue)
        {
            entry.WebsiteUnreachable = true;
            if (string.Equals(entry.Status, "offline", StringComparison.OrdinalIgnoreCase))
            {
                // Game port responded after an earlier outage, so do not leave the server stuck as offline.
                entry.Status = "online";
            }
        }
    }

    private void ApplyPrimaryCtaState(SavedServerEntry? s, bool needsUpdate)
    {
        if (this._isLaunchingGame)
        {
            this._playButton.Enabled = false;
            this._playButton.BackColor = PlayButtonDisabledBackColor;
            this._playButton.ForeColor = PlayButtonDisabledForeColor;
            this._playButton.FlatAppearance.BorderColor = ControlBorder;
            this._playButton.Invalidate();
            return;
        }

        var cta = this.ResolveSelectedPrimaryCta(s);
        _ = needsUpdate; // Kept aligned with ResolveSelectedPrimaryCta

        switch (cta)
        {
            case PrimaryCtaAction.Updating:
                this._playButton.Enabled = false;
                this._playButton.BackColor = PlayButtonDisabledBackColor;
                this._playButton.ForeColor = PlayButtonDisabledForeColor;
                this._playButton.FlatAppearance.BorderColor = ControlBorder;
                this._playButton.Text = LauncherLocalization.Get("UpdatingCta", this._language);
                this._offlineHintLabel.Visible = false;
                break;

            case PrimaryCtaAction.RetryConnection:
                this._playButton.Enabled = s is not null;
                this._playButton.BackColor = s is not null ? BgButton : PlayButtonDisabledBackColor;
                this._playButton.ForeColor = s is not null ? TextLight : PlayButtonDisabledForeColor;
                this._playButton.FlatAppearance.BorderColor = ControlBorder;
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

    private void AttachTouchFocusRing(Button btn)
    {
        btn.GotFocus += (_, _) => btn.Invalidate();
        btn.LostFocus += (_, _) => btn.Invalidate();
        btn.Paint += (_, e) =>
        {
            if (btn.Focused)
            {
                using var pen = new Pen(this.Gold, 2F);
                e.Graphics.DrawRectangle(pen, Rectangle.Inflate(btn.ClientRectangle, -2, -2));
            }
        };
    }

    internal void ConfigureTabOrder()
    {
        this._topBarPanel.TabIndex = 0;
        this._topActionsPanel.TabIndex = 0;
        this._settingsButton.TabIndex = 0;
        this._supportButton.TabIndex = 1;
        this._langToggleButton.TabIndex = 2;

        this._bodyScrollHost.TabIndex = 1;
        this._shellTable.TabIndex = 0;
        this._leftColumnPanel.TabIndex = 0;
        this._heroPanel.TabIndex = 0;
        this._viewServerNewsButton.TabIndex = 0;
        this._resumeButton.TabIndex = 1;
        this._newsPreviewCard.TabIndex = 1;
        this._viewAllNewsButton.TabIndex = 0;

        this._playBoxCard.TabIndex = 1;
        this._playBoxTable.TabIndex = 0;
        this._serversHeaderTable.TabIndex = 0;
        this._serverMenuButton.TabIndex = 0;
        this._serverCardsPanel.TabIndex = 1;
        for (var i = 0; i < this._serverCardsPanel.Controls.Count; i++)
        {
            this._serverCardsPanel.Controls[i].TabIndex = i;
        }

        this._realmChipsPanel.TabIndex = 2;
        for (var i = 0; i < this._realmChipsPanel.Controls.Count; i++)
        {
            this._realmChipsPanel.Controls[i].TabIndex = i;
        }

        this._playButton.TabIndex = 3;
        this._secondaryWebTable.TabIndex = 4;
        this._signInWebsiteButton.TabIndex = 0;
        this._playInBrowserButton.TabIndex = 1;
        this._playOnPhoneButton.TabIndex = 2;
        this._usePasswordButton.TabIndex = 5;
        this._passwordTable.TabIndex = 6;
        this._usernameTextBox.TabIndex = 0;
        this._passwordTextBox.TabIndex = 1;
        this._rememberShowRow.TabIndex = 2;
        this._rememberMeCheckBox.TabIndex = 0;
        this._showPasswordButton.TabIndex = 1;
        this._passwordSignInPlayButton.TabIndex = 3;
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
        if (card.Focused)
        {
            using var focusPen = new Pen(Gold, 2F);
            e.Graphics.DrawRectangle(focusPen, Rectangle.Inflate(card.ClientRectangle, -3, -3));
        }
    }

    private void SecondaryButtonPaint(object? sender, PaintEventArgs e)
    {
        if (sender is not Button btn || btn.Enabled)
        {
            return;
        }

        var bounds = btn.ClientRectangle;
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        using var bgBrush = new SolidBrush(this.PlayButtonDisabledBackColor);
        e.Graphics.FillRectangle(bgBrush, bounds);
        ControlPaint.DrawBorder(e.Graphics, bounds, this.BorderMuted, ButtonBorderStyle.Solid);
        var textBounds = Rectangle.Inflate(bounds, -6, -2);
        TextRenderer.DrawText(
            e.Graphics,
            btn.Text,
            btn.Font,
            textBounds,
            this.PlayButtonDisabledForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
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
        if (this._isClosingOrDisposed || this.IsDisposed || this.Disposing)
        {
            return;
        }

        var scale = Math.Max(1F, Math.Max(this.DeviceDpi / 96F, this.TestDpiScale));
        var minChipH = (int)Math.Round(40F * scale);
        var chipPadX = (int)Math.Round(6F * scale);
        var chipPadY = (int)Math.Round(3F * scale);
        var chipGapX = (int)Math.Round(4F * scale);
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
            var badge = string.IsNullOrWhiteSpace(season.Badge)
                ? ServerCatalog.GetDefaultSeasonBadge(season.Id)
                : season.Badge;
            var chipText = !string.IsNullOrWhiteSpace(badge) && !season.Name.Contains(badge, StringComparison.OrdinalIgnoreCase)
                ? $"{season.Name} [{badge}]"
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
                Font = this.GetCachedFont(9F, isSelected ? FontStyle.Bold : FontStyle.Regular),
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
            chip.FlatAppearance.BorderColor = isSelected ? Gold : ControlBorder;
            chip.FlatAppearance.BorderSize = 1;
            chip.Click += this.RealmChipClick;
            this.AttachTouchFocusRing(chip);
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
        if (!this.SkipCatalogSaveForTests)
        {
            this.SaveCatalog();
        }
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
        this._signInHintLabel.Text = LauncherLocalization.Get("JoinSignInHint", this._language);
        this._signInWebsiteButton.Text = LauncherLocalization.Get("SignInWebShort", this._language);
        this._playInBrowserButton.Text = LauncherLocalization.Get("PlayOnWebShort", this._language);
        this._playOnPhoneButton.Text = LauncherLocalization.Get("PlayOnPhone", this._language);
        this._usePasswordButton.Text = LauncherLocalization.Get(
            this._passwordRowPanel.Visible ? "HidePasswordLogin" : "UsePasswordInstead",
            this._language);
        this._passwordUsernameLabel.Text = LauncherLocalization.Get("Username", this._language);
        this._passwordLabel.Text = LauncherLocalization.Get("Password", this._language);
        this._showPasswordButton.Text = LauncherLocalization.Get(
            this._passwordTextBox.UseSystemPasswordChar ? "ShowPassword" : "HidePassword",
            this._language);
        this._rememberMeCheckBox.Text = LauncherLocalization.Get("RememberMe", this._language);
        this._desktopShortcutCheckBox.Text = LauncherLocalization.Get("PutShortcutOnDesktop", this._language);
        this._passwordSignInPlayButton.Text = LauncherLocalization.Get("SignInAndPlay", this._language);
        this._serverMenuButton.AccessibleName = LauncherLocalization.Get("ServerActionsMenu", this._language);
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
            var scale = this.CurrentDpiScale;
            if (this._brandTitleLabel is not null && this._topActionsPanel is not null)
            {
                var maxBrandW = Math.Max((int)Math.Round(180F * scale), this._topActionsPanel.Left - this._brandTitleLabel.Left - (int)Math.Round(12F * scale));
                this._brandTitleLabel.Width = maxBrandW;
            }
            var secGap = (this._signInWebsiteButton?.Margin.Horizontal ?? 4) + (this._playInBrowserButton?.Margin.Horizontal ?? 4);
            var requiredRightW = Math.Max(
                this._playButton?.MinimumSize.Width ?? (int)Math.Round(280F * scale),
                (this._signInWebsiteButton?.MinimumSize.Width ?? (int)Math.Round(140F * scale))
                + (this._playInBrowserButton?.MinimumSize.Width ?? (int)Math.Round(140F * scale))
                + secGap)
                + (this._playBoxCard?.Padding.Horizontal ?? 0)
                + (this._playBoxCard?.Margin.Horizontal ?? 0);
            var dynamicMinW = (int)Math.Ceiling(requiredRightW / 0.48F) + this._shellTable.Padding.Horizontal;
            var minContentWidth = Math.Max((int)Math.Round(720F * scale), dynamicMinW);

            var minInnerNewsH = (int)Math.Round(90F * scale);
            var newsBottomPad = (int)Math.Round(12F * scale);

            for (var pass = 0; pass < 3; pass++)
            {
                var leftDesiredMinH = this._newsPreviewCard is not null && this._newsPreviewInnerPanel is not null
                    ? this._newsPreviewCard.Top + this._newsPreviewInnerPanel.Top + minInnerNewsH + newsBottomPad + this._shellTable.Padding.Vertical
                    : 0;
                var rightDesiredMinH = Math.Max(
                    this.ComputePlayBoxDesiredMinHeight(scale),
                    this.ComputePlayBoxActualMinHeight(scale));
                var minContentHeight = Math.Max(Math.Max((int)Math.Round(560F * scale), leftDesiredMinH), rightDesiredMinH);

                var viewW = Math.Max(0, this._bodyScrollHost.ClientSize.Width);
                var viewH = Math.Max(0, this._bodyScrollHost.ClientSize.Height);
                var targetW = viewW >= minContentWidth ? viewW : minContentWidth;
                var targetH = viewH >= minContentHeight ? viewH : minContentHeight;
                if (this._shellTable.Location != Point.Empty)
                {
                    this._shellTable.Location = Point.Empty;
                }

                if (this._shellTable.Width != targetW || this._shellTable.Height != targetH)
                {
                    this._shellTable.Size = new Size(targetW, targetH);
                }

                this._shellTable.PerformLayout();
                this._playBoxTable?.PerformLayout();
                this.LayoutHeroActionsRow();
                this.LayoutNewsHeaderRow();
                this._bodyScrollHost.PerformLayout();

                var updatedLeftMinH = this._newsPreviewCard is not null && this._newsPreviewInnerPanel is not null
                    ? this._newsPreviewCard.Top + this._newsPreviewInnerPanel.Top + minInnerNewsH + newsBottomPad + this._shellTable.Padding.Vertical
                    : 0;
                var updatedRightMinH = Math.Max(
                    this.ComputePlayBoxDesiredMinHeight(scale),
                    this.ComputePlayBoxActualMinHeight(scale));
                var updatedMinH = Math.Max(Math.Max((int)Math.Round(560F * scale), updatedLeftMinH), updatedRightMinH);
                var expectedW = Math.Max(this._bodyScrollHost.ClientSize.Width, minContentWidth);
                var expectedH = Math.Max(this._bodyScrollHost.ClientSize.Height, updatedMinH);
                if (this._shellTable.Width == expectedW && this._shellTable.Height == expectedH)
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

    private int ComputePlayBoxDesiredMinHeight(float scale)
    {
        if (this._playBoxTable is null || this._playBoxCard is null)
        {
            return 0;
        }

        var availW = Math.Max(
            (int)Math.Round(240F * scale),
            this._playBoxCard.ClientSize.Width - this._playBoxCard.Padding.Horizontal);
        var proposed = new Size(availW, 0);
        var total = this._shellTable.Padding.Vertical + this._playBoxCard.Padding.Vertical + this._playBoxCard.Margin.Vertical;

        foreach (Control ctrl in this._playBoxTable.Controls)
        {
            if (!ctrl.Visible)
            {
                continue;
            }

            if (ReferenceEquals(ctrl, this._serverCardsPanel))
            {
                var cardsH = Math.Max(ctrl.GetPreferredSize(proposed).Height, (int)Math.Round(68F * scale));
                if (ctrl.MaximumSize.Height > 0)
                {
                    cardsH = Math.Min(cardsH, ctrl.MaximumSize.Height);
                }

                total += cardsH + ctrl.Margin.Vertical;
                continue;
            }

            if (ReferenceEquals(ctrl, this._passwordRowPanel) && this._passwordTable is not null)
            {
                var tableW = Math.Max((int)Math.Round(120F * scale), availW - this._passwordRowPanel.Padding.Horizontal);
                var tablePref = this._passwordTable.GetPreferredSize(new Size(tableW, 0));
                var pwdH = Math.Max(ctrl.GetPreferredSize(proposed).Height, tablePref.Height + this._passwordRowPanel.Padding.Vertical);
                total += pwdH + ctrl.Margin.Vertical;
                continue;
            }

            var pref = ctrl.GetPreferredSize(proposed);
            var h = Math.Max(pref.Height, ctrl.MinimumSize.Height);
            total += h + ctrl.Margin.Vertical;
        }

        return total;
    }

    private int ComputePlayBoxActualMinHeight(float scale)
    {
        if (this._playBoxTable is null || this._playBoxCard is null)
        {
            return 0;
        }

        var rowHeights = this._playBoxTable.GetRowHeights();
        if (rowHeights is null || rowHeights.Length == 0)
        {
            return 0;
        }

        var availW = Math.Max(
            (int)Math.Round(240F * scale),
            this._playBoxCard.ClientSize.Width - this._playBoxCard.Padding.Horizontal);
        var total = this._shellTable.Padding.Vertical + this._playBoxCard.Padding.Vertical + this._playBoxCard.Margin.Vertical;
        var cardsRow = this._serverCardsPanel is not null ? this._playBoxTable.GetRow(this._serverCardsPanel) : -1;
        for (var i = 0; i < rowHeights.Length; i++)
        {
            if (i == cardsRow && this._serverCardsPanel is not null)
            {
                if (this._serverCardsPanel.Visible)
                {
                    var cardsH = Math.Max(
                        this._serverCardsPanel.GetPreferredSize(new Size(availW, 0)).Height,
                        (int)Math.Round(68F * scale));
                    if (this._serverCardsPanel.MaximumSize.Height > 0)
                    {
                        cardsH = Math.Min(cardsH, this._serverCardsPanel.MaximumSize.Height);
                    }

                    total += cardsH + this._serverCardsPanel.Margin.Vertical;
                }
            }
            else
            {
                total += rowHeights[i];
            }
        }

        return total;
    }

    private void LayoutHeroActionsRow()
    {
        if (this._heroPanel is null
            || this._heroActionsPanel is null
            || this._heroBadgeLabel is null
            || this._heroHeadlineLabel is null
            || this._heroSubtitleLabel is null)
        {
            return;
        }

        var scale = this.CurrentDpiScale;
        var sidePad = (int)Math.Round(24F * scale);
        var bottomPad = (int)Math.Round(14F * scale);
        var gap6 = (int)Math.Round(4F * scale);
        var gap10 = (int)Math.Round(6F * scale);
        var gap12 = (int)Math.Round(8F * scale);
        var cardGap = (int)Math.Round(10F * scale);
        var baseHeroH = (int)Math.Round(244F * scale);
        var maxWidth = Math.Max(180, this._heroPanel.ClientSize.Width - (sidePad * 2));

        this._heroHeadlineLabel.MaximumSize = new Size(maxWidth, 0);
        this._heroHeadlineLabel.Location = new Point(sidePad - 2, this._heroBadgeLabel.Bottom + gap10);

        this._heroSubtitleLabel.MaximumSize = new Size(maxWidth, 0);
        this._heroSubtitleLabel.Location = new Point(sidePad, this._heroHeadlineLabel.Bottom + gap6);

        this._heroActionsPanel.MaximumSize = new Size(maxWidth, 0);
        var btnGapX = (int)Math.Round(10F * scale);
        var btnGapY = (int)Math.Round(6F * scale);
        if (this._viewServerNewsButton is not null)
        {
            this._viewServerNewsButton.MaximumSize = new Size(maxWidth, 0);
            this._viewServerNewsButton.AutoEllipsis = true;
            this._viewServerNewsButton.Margin = new Padding(0, 0, btnGapX, btnGapY);
        }
        if (this._resumeButton is not null)
        {
            this._resumeButton.MaximumSize = new Size(maxWidth, 0);
            this._resumeButton.AutoEllipsis = true;
            this._resumeButton.Margin = new Padding(0, 0, 0, btnGapY);
        }
        var effectiveBottomPad = Math.Max(0, bottomPad - btnGapY - (int)Math.Round(4F * scale));
        var neededActionsTop = this._heroSubtitleLabel.Bottom + gap12;
        var targetHeroH = Math.Max(baseHeroH, neededActionsTop + this._heroActionsPanel.Height + effectiveBottomPad);
        if (this._heroPanel.Height != targetHeroH)
        {
            this._heroPanel.Height = targetHeroH;
        }

        this._heroActionsPanel.Location = new Point(
            sidePad,
            Math.Max(neededActionsTop, this._heroPanel.ClientSize.Height - effectiveBottomPad - this._heroActionsPanel.Height));

        if (this._newsPreviewCard is not null && this._leftColumnPanel is not null)
        {
            var nextTop = this._heroPanel.Bottom + cardGap;
            if (this._newsPreviewCard.Top != nextTop)
            {
                this._newsPreviewCard.Top = nextTop;
            }

            var minNewsH = (int)Math.Round(264F * scale);
            var availableNewsH = Math.Max(minNewsH, this._leftColumnPanel.ClientSize.Height - this._newsPreviewCard.Top);
            if (this._newsPreviewCard.Height != availableNewsH)
            {
                this._newsPreviewCard.Height = availableNewsH;
            }
        }
    }

    private void LayoutNewsHeaderRow()
    {
        if (this._newsPreviewCard is null
            || this._newsHeaderLabel is null
            || this._cachedNewsBadgeLabel is null
            || this._viewAllNewsButton is null
            || this._newsPreviewInnerPanel is null)
        {
            return;
        }

        var scale = this.CurrentDpiScale;
        var gap = (int)Math.Round(8F * scale);
        var smallGap = (int)Math.Round(4F * scale);
        var padX = (int)Math.Round(18F * scale);
        var bottomPad = (int)Math.Round(12F * scale);
        var baseInnerTop = (int)Math.Round(142F * scale);
        var minInnerH = (int)Math.Round(94F * scale);
        var leftW = this._leftColumnPanel.ClientSize.Width;
        if (leftW > 0 && this._newsPreviewCard.Width != leftW)
        {
            this._newsPreviewCard.Width = leftW;
        }

        var cardW = Math.Max(0, this._newsPreviewCard.ClientSize.Width);
        var innerW = Math.Max(120, cardW - (padX * 2));

        var maxViewAllLeft = Math.Max(padX, cardW - padX - this._viewAllNewsButton.Width);
        if (this._newsHeaderLabel.Right + gap <= maxViewAllLeft)
        {
            this._viewAllNewsButton.Left = maxViewAllLeft;
            this._viewAllNewsButton.Top = Math.Max(0, this._newsHeaderLabel.Top - (int)Math.Round(3F * scale));
        }
        else
        {
            this._viewAllNewsButton.Left = maxViewAllLeft;
            this._viewAllNewsButton.Top = this._newsHeaderLabel.Bottom + smallGap;
        }

        var innerTop = Math.Max(baseInnerTop, this._viewAllNewsButton.Bottom + gap);
        if (this._cachedNewsBadgeLabel.Visible)
        {
            var inlineMaxW = this._viewAllNewsButton.Left - (this._newsHeaderLabel.Right + (gap * 2));
            this._cachedNewsBadgeLabel.MaximumSize = Size.Empty;
            var pref = this._cachedNewsBadgeLabel.GetPreferredSize(Size.Empty);
            if (this._viewAllNewsButton.Top < this._newsHeaderLabel.Bottom && inlineMaxW >= pref.Width)
            {
                var maxW = Math.Max(48, inlineMaxW);
                this._cachedNewsBadgeLabel.MaximumSize = new Size(maxW, 0);
                this._cachedNewsBadgeLabel.Size = this._cachedNewsBadgeLabel.GetPreferredSize(new Size(maxW, 0));
                this._cachedNewsBadgeLabel.Location = new Point(this._newsHeaderLabel.Right + gap, this._newsHeaderLabel.Top);
                innerTop = Math.Max(innerTop, this._cachedNewsBadgeLabel.Bottom + gap);
            }
            else
            {
                this._cachedNewsBadgeLabel.MaximumSize = new Size(innerW, 0);
                this._cachedNewsBadgeLabel.Size = this._cachedNewsBadgeLabel.GetPreferredSize(new Size(innerW, 0));
                this._cachedNewsBadgeLabel.Location = new Point(
                    this._newsHeaderLabel.Left,
                    Math.Max(this._newsHeaderLabel.Bottom, this._viewAllNewsButton.Bottom) + smallGap);
                innerTop = Math.Max(innerTop, this._cachedNewsBadgeLabel.Bottom + gap);
            }
        }

        if (this._newsPreviewInnerPanel.Top != innerTop)
        {
            this._newsPreviewInnerPanel.Top = innerTop;
        }

        var innerLeft = (int)Math.Round(16F * scale);
        var innerWidth = Math.Max(80, cardW - (2 * innerLeft));
        if (this._newsPreviewInnerPanel.Left != innerLeft)
        {
            this._newsPreviewInnerPanel.Left = innerLeft;
        }

        if (this._newsPreviewInnerPanel.Width != innerWidth)
        {
            this._newsPreviewInnerPanel.Width = innerWidth;
        }

        var innerH = Math.Max(minInnerH, this._newsPreviewCard.ClientSize.Height - bottomPad - innerTop);
        if (this._newsPreviewInnerPanel.Height != innerH)
        {
            this._newsPreviewInnerPanel.Height = innerH;
        }

        if (this._newsPreviewKindLabel is not null && this._newsPreviewTimeLabel is not null)
        {
            var innerPadX = (int)Math.Round(12F * scale);
            var timeLeft = this._newsPreviewKindLabel.Right + gap;
            this._newsPreviewTimeLabel.Left = timeLeft;
            this._newsPreviewTimeLabel.Width = Math.Max(40, this._newsPreviewInnerPanel.ClientSize.Width - innerPadX - timeLeft);
        }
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
        dialog.ResumeLayout(false);
        dialog.PerformLayout();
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
        if (this._isUpdating || this._isResuming || this._resumeButton.Tag is not SavedServerEntry target)
        {
            return;
        }

        _ = this.ResumeServerAsync(target);
    }

    internal async Task ResumeServerAsync(SavedServerEntry target)
    {
        if (this._isUpdating || this._isResuming || !this.TryGetLifetimeToken(out var ct))
        {
            return;
        }

        this._isResuming = true;
        this._resumeButton.Enabled = false;
        try
        {
            if (!string.IsNullOrWhiteSpace(target.LastPlayedSeason))
            {
                target.SelectedSeason = target.LastPlayedSeason!;
            }

            this.SelectServer(target, refreshDetails: false);
            var refreshed = await this.RefreshServerDetailsAsync(target).ConfigureAwait(true);
            if (!refreshed
                || !this.IsLifetimeAlive(ct)
                || this._isUpdating
                || !ReferenceEquals(this._selectedServer, target))
            {
                return;
            }

            if (this.CurrentPrimaryCta == PrimaryCtaAction.RetryConnection)
            {
                return;
            }

            await this.ExecutePrimaryCtaAsync(target).ConfigureAwait(true);
        }
        finally
        {
            this._isResuming = false;
            if (!this._isClosingOrDisposed && !this.IsDisposed && !this.Disposing && !this._isUpdating)
            {
                this._resumeButton.Enabled = true;
            }
        }
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<string>? ReadClipboardTextForTests { get; set; }

    private TableLayoutPanel CreateUrlWithPasteRow(TextBox box, Label errorLbl, string buttonName)
    {
        var scale = this.CurrentDpiScale;
        var minTouchH = (int)Math.Round(40F * scale);
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 6),
            Padding = Padding.Empty,
            BackColor = BgWindow,
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        box.Dock = DockStyle.Fill;
        box.Margin = new Padding(0, (int)Math.Round(6F * scale), (int)Math.Round(8F * scale), 0);

        var pasteBtn = new Button
        {
            Name = buttonName,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size((int)Math.Round(76F * scale), minTouchH),
            Padding = new Padding((int)Math.Round(12F * scale), 4, (int)Math.Round(12F * scale), 4),
            Margin = Padding.Empty,
            BackColor = BgButton,
            ForeColor = TextLight,
            FlatStyle = FlatStyle.Flat,
            Text = string.Equals(this._language, "vi", StringComparison.OrdinalIgnoreCase) ? "Dán" : "Paste",
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand,
        };
        pasteBtn.FlatAppearance.BorderColor = BorderMuted;
        pasteBtn.FlatAppearance.BorderSize = 1;
        pasteBtn.Click += (_, _) =>
        {
            string raw;
            try
            {
                raw = this.ReadClipboardTextForTests is not null
                    ? this.ReadClipboardTextForTests()
                    : (Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty);
            }
            catch (ExternalException)
            {
                raw = string.Empty;
            }

            box.Text = (raw ?? string.Empty).Trim();
            if (!TryNormalizeServerUrl(box.Text, out _))
            {
                errorLbl.Text = LauncherLocalization.Get("InvalidServerUrlError", this._language);
                errorLbl.Visible = true;
            }
            else
            {
                errorLbl.Visible = false;
            }
        };

        row.Controls.Add(box, 0, 0);
        row.Controls.Add(pasteBtn, 1, 0);
        return row;
    }

    internal Form CreateAddServerDialog(out TextBox urlBox)
    {
        var prompt = new Form
        {
            ClientSize = new Size(440, 152),
            BackColor = BgWindow,
            ForeColor = TextLight,
            Font = this.GetCachedFont(9.5F),
            Text = LauncherLocalization.Get("AddServerShort", this._language),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
        };
        prompt.SuspendLayout();

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Padding = new Padding(16, 14, 16, 14),
            Margin = Padding.Empty,
            BackColor = BgWindow,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        var label = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 8),
            ForeColor = TextLight,
            Text = LauncherLocalization.Get("EnterServerUrl", this._language),
            UseMnemonic = false,
        };
        var box = new TextBox
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, 6),
            BackColor = BgCard,
            ForeColor = TextLight,
            Text = "http://localhost:8080",
        };
        var errorLbl = new Label
        {
            Name = "InvalidUrlErrorLabel",
            Dock = DockStyle.Fill,
            AutoSize = true,
            Visible = false,
            Margin = new Padding(0, 0, 0, 8),
            ForeColor = Color.FromArgb(248, 113, 113),
            UseMnemonic = false,
        };
        var ok = new Button
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(88, (int)Math.Round(40F * Math.Max(1F, this.DeviceDpi / 96F))),
            Padding = new Padding(14, 4, 14, 4),
            Anchor = AnchorStyles.Right,
            Margin = Padding.Empty,
            BackColor = Gold,
            ForeColor = DarkInk,
            Font = this.GetCachedFont(9F, FontStyle.Bold),
            FlatStyle = FlatStyle.Flat,
            Text = "OK",
            DialogResult = DialogResult.OK,
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
        };
        ok.FlatAppearance.BorderColor = Gold;
        ok.FlatAppearance.BorderSize = 1;
        ok.Click += (_, _) =>
        {
            if (!TryNormalizeServerUrl(box.Text, out _))
            {
                errorLbl.Text = LauncherLocalization.Get("InvalidServerUrlError", this._language);
                errorLbl.Visible = true;
                prompt.DialogResult = DialogResult.None;
                box.Focus();
                box.SelectAll();
            }
            else
            {
                errorLbl.Visible = false;
            }
        };

        var actionsRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            Margin = Padding.Empty,
            BackColor = BgWindow,
        };
        var cancel = new Button
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(88, (int)Math.Round(40F * Math.Max(1F, this.DeviceDpi / 96F))),
            Padding = new Padding(14, 4, 14, 4),
            Margin = new Padding(8, 0, 0, 0),
            BackColor = BgButton,
            ForeColor = TextLight,
            FlatStyle = FlatStyle.Flat,
            Text = LauncherLocalization.Get("Cancel", this._language),
            DialogResult = DialogResult.Cancel,
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
        };
        cancel.FlatAppearance.BorderColor = BorderMuted;
        cancel.FlatAppearance.BorderSize = 1;
        actionsRow.Controls.Add(cancel);
        actionsRow.Controls.Add(ok);

        layout.Controls.Add(label, 0, 0);
        layout.Controls.Add(this.CreateUrlWithPasteRow(box, errorLbl, "PasteServerUrlButton"), 0, 1);
        layout.Controls.Add(errorLbl, 0, 2);
        layout.Controls.Add(actionsRow, 0, 3);
        prompt.Controls.Add(layout);
        prompt.AcceptButton = ok;
        prompt.CancelButton = cancel;

        urlBox = box;
        prompt.ResumeLayout(false);
        prompt.PerformLayout();
        var neededH = layout.GetPreferredSize(new Size(prompt.ClientSize.Width, 0)).Height;
        if (neededH > prompt.ClientSize.Height)
        {
            prompt.ClientSize = new Size(prompt.ClientSize.Width, neededH);
        }
        return this.ConfigureResponsiveModalDialog(prompt);
    }

    internal static bool TryNormalizeServerUrl(string? input, out Uri? parsedUri)
    {
        parsedUri = null;
        var trimmed = input?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed) || trimmed.Any(char.IsWhiteSpace))
        {
            return false;
        }

        var normalized = trimmed.Contains("://", StringComparison.Ordinal) ? trimmed : "http://" + trimmed;
        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var candidate)
            || string.IsNullOrWhiteSpace(candidate.Host)
            || (candidate.Scheme != Uri.UriSchemeHttp && candidate.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        parsedUri = candidate;
        return true;
    }

    private void ShowAddServerPrompt()
    {
        using var prompt = this.CreateAddServerDialog(out var box);
        if (prompt.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(box.Text))
        {
            return;
        }

        _ = this.AddServerByUrlAsync(box.Text.Trim());
    }

    internal Form CreateEditServerDialog(SavedServerEntry server, out TextBox nameBox, out TextBox urlBox)
    {
        var prompt = new Form
        {
            ClientSize = new Size(440, 212),
            BackColor = BgWindow,
            ForeColor = TextLight,
            Font = this.GetCachedFont(9.5F),
            Text = LauncherLocalization.Get("EditServerShort", this._language),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
        };
        prompt.SuspendLayout();

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            Padding = new Padding(16, 14, 16, 14),
            Margin = Padding.Empty,
            BackColor = BgWindow,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        var nameLbl = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 6),
            ForeColor = TextLight,
            Text = LauncherLocalization.Get("ServerNameLabel", this._language),
            UseMnemonic = false,
        };
        var nBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, 10),
            BackColor = BgCard,
            ForeColor = TextLight,
            Text = server.Name ?? string.Empty,
        };
        var urlLbl = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 6),
            ForeColor = TextLight,
            Text = LauncherLocalization.Get("ServerUrlLabel", this._language),
            UseMnemonic = false,
        };
        var uBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, 6),
            BackColor = BgCard,
            ForeColor = TextLight,
            Text = !string.IsNullOrWhiteSpace(server.WebsiteUrl)
                ? server.WebsiteUrl
                : (string.IsNullOrWhiteSpace(server.Host) ? string.Empty : $"http://{server.Host}"),
        };
        var errorLbl = new Label
        {
            Name = "InvalidUrlErrorLabel",
            Dock = DockStyle.Fill,
            AutoSize = true,
            Visible = false,
            Margin = new Padding(0, 0, 0, 8),
            ForeColor = Color.FromArgb(248, 113, 113),
            UseMnemonic = false,
        };

        var actionsRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            FlowDirection = FlowDirection.RightToLeft,
            Margin = Padding.Empty,
            BackColor = BgWindow,
        };
        var cancel = new Button
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(88, (int)Math.Round(40F * Math.Max(1F, this.DeviceDpi / 96F))),
            Padding = new Padding(14, 4, 14, 4),
            Margin = new Padding(8, 0, 0, 0),
            BackColor = BgButton,
            ForeColor = TextLight,
            FlatStyle = FlatStyle.Flat,
            Text = LauncherLocalization.Get("Cancel", this._language),
            DialogResult = DialogResult.Cancel,
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
        };
        cancel.FlatAppearance.BorderColor = ControlBorder;
        cancel.FlatAppearance.BorderSize = 1;

        var ok = new Button
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(88, (int)Math.Round(40F * Math.Max(1F, this.DeviceDpi / 96F))),
            Padding = new Padding(14, 4, 14, 4),
            Margin = Padding.Empty,
            BackColor = Gold,
            ForeColor = DarkInk,
            Font = this.GetCachedFont(9F, FontStyle.Bold),
            FlatStyle = FlatStyle.Flat,
            Text = LauncherLocalization.Get("Ok", this._language),
            DialogResult = DialogResult.OK,
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
        };
        ok.FlatAppearance.BorderColor = Gold;
        ok.FlatAppearance.BorderSize = 1;
        ok.Click += (_, _) =>
        {
            if (!TryNormalizeServerUrl(uBox.Text, out _))
            {
                errorLbl.Text = LauncherLocalization.Get("InvalidServerUrlError", this._language);
                errorLbl.Visible = true;
                prompt.DialogResult = DialogResult.None;
                uBox.Focus();
                uBox.SelectAll();
            }
            else
            {
                errorLbl.Visible = false;
            }
        };

        actionsRow.Controls.Add(cancel);
        actionsRow.Controls.Add(ok);
        layout.Controls.Add(nameLbl, 0, 0);
        layout.Controls.Add(nBox, 0, 1);
        layout.Controls.Add(urlLbl, 0, 2);
        layout.Controls.Add(this.CreateUrlWithPasteRow(uBox, errorLbl, "PasteEditServerUrlButton"), 0, 3);
        layout.Controls.Add(errorLbl, 0, 4);
        layout.Controls.Add(actionsRow, 0, 5);
        prompt.Controls.Add(layout);
        prompt.AcceptButton = ok;
        prompt.CancelButton = cancel;

        nameBox = nBox;
        urlBox = uBox;
        return this.ConfigureResponsiveModalDialog(prompt);
    }

    internal bool ApplyEditServer(SavedServerEntry server, string? newName, string? newUrl, string? catalogPath = null)
    {
        var target = this._servers.FirstOrDefault(s => ReferenceEquals(s, server) || AreSameServer(s, server));
        if (target is null)
        {
            return false;
        }

        var trimmedName = newName?.Trim() ?? string.Empty;
        var trimmedUrl = newUrl?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmedName) && string.IsNullOrEmpty(trimmedUrl))
        {
            return false;
        }

        var urlChanged = false;
        if (!string.IsNullOrEmpty(trimmedUrl))
        {
            if (!TryNormalizeServerUrl(trimmedUrl, out var parsedUri) || parsedUri is null)
            {
                return false;
            }

            var newWebsiteUrl = parsedUri.GetLeftPart(UriPartial.Authority);
            urlChanged = !string.Equals(target.WebsiteUrl, newWebsiteUrl, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(target.Host, parsedUri.Host, StringComparison.OrdinalIgnoreCase);
            if (urlChanged)
            {
                // Clear all host-specific metadata so stale server identity/ports/news/seasons never leak to the new host.
                target.ServerId = string.Empty;
                target.Port = 44406;
                target.LogoUrl = null;
                target.AccentColor = null;
                target.BackgroundColor = null;
                target.PanelColor = null;
                target.TextColor = null;
                target.Description = string.Empty;
                target.News.Clear();
                target.Notices.Clear();
                target.Theme = "classic";
                target.Support = new ServerSupportLinks();
                target.Status = "offline";
                target.MaintenanceNote = string.Empty;
                target.PlayersOnline = 0;
                target.PhonePlay.Clear();
                target.PingMs = null;
                target.LastPlayedUtc = null;
                target.LastPlayedSeason = null;
                target.SelectedSeason = "s6";
                target.Seasons.Clear();
                target.ServerVersion = null;
                target.IsLanDiscovered = false;
            }

            target.WebsiteUrl = newWebsiteUrl;
            target.WebsiteUnreachable = false;
            target.Host = parsedUri.Host;
            if (target.Port <= 0)
            {
                target.Port = 44406;
            }
        }

        if (!string.IsNullOrEmpty(trimmedName))
        {
            target.Name = trimmedName;
        }
        else if (urlChanged)
        {
            target.Name = target.Host;
        }

        if (!this.SkipCatalogSaveForTests || catalogPath is not null)
        {
            this.SaveCatalog(catalogPath);
        }

        this.RefreshServerList(target);
        if (urlChanged && !this.SkipCatalogSaveForTests)
        {
            _ = this.RefreshServerDetailsAsync(target);
        }

        return true;
    }

    internal bool RemoveSavedServer(SavedServerEntry server, string? catalogPath = null)
    {
        var idx = this._servers.FindIndex(s => ReferenceEquals(s, server) || AreSameServer(s, server));
        if (idx < 0)
        {
            return false;
        }

        var removed = this._servers[idx];
        this._servers.RemoveAt(idx);
        if (this._selectedServer is not null && (ReferenceEquals(this._selectedServer, removed) || AreSameServer(this._selectedServer, removed)))
        {
            this._selectedServer = null;
        }

        if (!this.SkipCatalogSaveForTests || catalogPath is not null)
        {
            this.SaveCatalog(catalogPath);
        }

        this.RefreshServerList(this.DisplayedServers.FirstOrDefault());
        return true;
    }

    private void ShowEditServerPrompt(SavedServerEntry server)
    {
        using var prompt = this.CreateEditServerDialog(server, out var nameBox, out var urlBox);
        if (prompt.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        this.ApplyEditServer(server, nameBox.Text, urlBox.Text);
    }

    private void PromptRemoveServer(SavedServerEntry server)
    {
        var confirm = MessageBox.Show(
            this,
            string.Format(CultureInfo.CurrentCulture, LauncherLocalization.Get("RemoveServerConfirm", this._language), server.Name),
            LauncherLocalization.Get("RemoveServerShort", this._language),
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);
        if (confirm == DialogResult.Yes)
        {
            this.RemoveSavedServer(server);
        }
    }

    private async Task AddServerByUrlAsync(string url)
    {
        if (!this.TryGetLifetimeToken(out var ct))
        {
            return;
        }

        SavedServerEntry? added = null;
        try
        {
            added = await ServerCatalog.FetchLauncherInfoAsync(this._httpClient, url, ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            added = null;
        }

        if (!this.IsLifetimeAlive(ct))
        {
            return;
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
        if (!this.SkipCatalogSaveForTests)
        {
            this.SaveCatalog();
        }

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
        try
        {
            var settings = Core.ClientSettings.Load(LauncherPaths.LauncherSettingsPath);
            settings.Language = this._language;
            Core.ClientSettings.Save(settings, LauncherPaths.LauncherSettingsPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // The language still applies until the launcher is closed.
        }
    }

    private void RememberMeCheckedChanged(object? sender, EventArgs e)
    {
        if (this._selectedServer is not { } s)
        {
            return;
        }

        if (!this._rememberMeCheckBox.Checked)
        {
            this.ForgetLogin(s);
        }
    }

    private void ForgetLogin(SavedServerEntry s)
    {
        try
        {
            this._credentialStore.Clear(s.GetCredentialKey());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.WarnLoginNotSaved(ex);
        }
    }

    private void WarnLoginNotSaved(Exception ex) => this.ShowMessageBoxOrCapture(
        string.Format(CultureInfo.CurrentCulture, LauncherLocalization.Get("LoginSaveFailed", this._language), ex.Message),
        "HNMO",
        MessageBoxIcon.Warning);

    private void PlayButtonClick(object? sender, EventArgs e)
    {
        if (this._isUpdating || this._isLaunchingGame || this._selectedServer is not { } s)
        {
            return;
        }

        _ = this.ExecutePrimaryCtaAsync(s);
    }

    private async Task ExecutePrimaryCtaAsync(SavedServerEntry s)
    {
        var cta = this.CurrentPrimaryCta;
        if (cta == PrimaryCtaAction.Updating || this._isUpdating || this._isLaunchingGame)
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
            try
            {
                this._credentialStore.Save(s.GetCredentialKey(), this._usernameTextBox.Text, this._passwordTextBox.Text);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                this.WarnLoginNotSaved(ex);
            }
        }
        else if (!this._rememberMeCheckBox.Checked)
        {
            this.ForgetLogin(s);
        }

        await this.LaunchGameForServerAsync(s, null, null).ConfigureAwait(true);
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

        if (!this.TryGetLifetimeToken(out var lifetimeCt))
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
                using var checkCts = CancellationTokenSource.CreateLinkedTokenSource(lifetimeCt);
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
            catch (OperationCanceledException) when (lifetimeCt.IsCancellationRequested)
            {
                this.LaunchBlockedCountForTests++;
                return false;
            }
            catch (OperationCanceledException)
            {
                // Pre-launch manifest check timeout falls back to server-advertised version gate.
            }
        }

        if (!this.IsLifetimeAlive(lifetimeCt))
        {
            this.LaunchBlockedCountForTests++;
            return false;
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

        if (!this.ConfirmClientUpdate(s, manifestCheck.TargetVersion))
        {
            this.LaunchBlockedCountForTests++;
            return false;
        }

        var updated = await this.RunClientUpdateAsync(s).ConfigureAwait(true);
        if (!updated || !this.IsLifetimeAlive(lifetimeCt))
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

    private static string ResolveUpdateTargetVersion(SavedServerEntry s, string? manifestTargetVersion = null) =>
        ServerCatalog.NormalizeVersionString(manifestTargetVersion)
        ?? ServerCatalog.NormalizeVersionString(s.ServerVersion)
        ?? "latest";

    internal Form CreateConfirmUpdateDialog(SavedServerEntry s, string? manifestTargetVersion = null)
    {
        var localVersion = ClientHostUpdater.ReadLocalVersion(this._clientDir);
        var targetVersion = ResolveUpdateTargetVersion(s, manifestTargetVersion);

        var confirm = new Form
        {
            ClientSize = new Size(460, 176),
            BackColor = BgWindow,
            ForeColor = TextLight,
            Font = this.GetCachedFont(9.5F),
            Text = LauncherLocalization.Get("UpdateConfirmTitle", this._language),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
        };
        confirm.SuspendLayout();

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(18, 16, 18, 16),
            Margin = Padding.Empty,
            BackColor = BgWindow,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        var bodyLbl = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 16),
            ForeColor = TextLight,
            Text = string.Format(
                CultureInfo.CurrentCulture,
                LauncherLocalization.Get("UpdateConfirmBody", this._language),
                targetVersion,
                localVersion),
            UseMnemonic = false,
        };

        var buttonRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = true,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
            BackColor = BgWindow,
        };

        var okBtn = new Button
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(106, (int)Math.Round(40F * Math.Max(1F, this.DeviceDpi / 96F))),
            Padding = new Padding(14, 6, 14, 6),
            Margin = new Padding(8, 0, 0, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = Gold,
            ForeColor = DarkInk,
            Font = this.GetCachedFont(9F, FontStyle.Bold),
            Text = LauncherLocalization.Get("UpdateConfirmCta", this._language),
            DialogResult = DialogResult.OK,
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
        };
        okBtn.FlatAppearance.BorderColor = Gold;
        okBtn.FlatAppearance.BorderSize = 1;

        var cancelBtn = new Button
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(90, (int)Math.Round(40F * Math.Max(1F, this.DeviceDpi / 96F))),
            Padding = new Padding(14, 6, 14, 6),
            Margin = Padding.Empty,
            FlatStyle = FlatStyle.Flat,
            BackColor = BgButton,
            ForeColor = TextLight,
            Text = LauncherLocalization.Get("Cancel", this._language),
            DialogResult = DialogResult.Cancel,
            UseMnemonic = false,
            UseVisualStyleBackColor = false,
        };
        cancelBtn.FlatAppearance.BorderColor = ControlBorder;
        cancelBtn.FlatAppearance.BorderSize = 1;

        buttonRow.Controls.Add(okBtn);
        buttonRow.Controls.Add(cancelBtn);
        layout.Controls.Add(bodyLbl, 0, 0);
        layout.Controls.Add(buttonRow, 0, 1);
        confirm.Controls.Add(layout);
        confirm.AcceptButton = okBtn;
        confirm.CancelButton = cancelBtn;
        return this.ConfigureResponsiveModalDialog(confirm);
    }

    private bool ConfirmClientUpdate(SavedServerEntry s, string? manifestTargetVersion = null)
    {
        if (this.ConfirmUpdateOverrideForTests is not null)
        {
            return this.ConfirmUpdateOverrideForTests(s);
        }

        if (this.SkipConfirmUpdateForTests)
        {
            return true;
        }

        var targetVersion = ResolveUpdateTargetVersion(s, manifestTargetVersion);
        if (this.SuppressMessageBoxesForTests)
        {
            this.LastDialogMessageForTests = string.Format(
                CultureInfo.CurrentCulture,
                LauncherLocalization.Get("MandatoryUpdateRequired", this._language),
                targetVersion);
            return false;
        }

        using var confirm = this.CreateConfirmUpdateDialog(s, manifestTargetVersion);
        return confirm.ShowDialog(this) == DialogResult.OK;
    }

    private async Task<bool> RunClientUpdateAsync(SavedServerEntry s)
    {
        if (!this.TryGetLifetimeToken(out var lifetimeCt))
        {
            return false;
        }

        this._isUpdating = true;
        this._repairButton.Enabled = false;
        this._resumeButton.Enabled = false;
        this._updateProgressBar.Visible = true;
        this._updateProgressBar.Value = 5;
        this.ApplyPrimaryCtaState(s, true);

        CancellationTokenSource updateCts;
        try
        {
            updateCts = CancellationTokenSource.CreateLinkedTokenSource(lifetimeCt);
        }
        catch (ObjectDisposedException)
        {
            this._isUpdating = false;
            return false;
        }

        using var ownedUpdateCts = updateCts;
        this._updateCts = ownedUpdateCts;
        var restartingForHandoff = false;
        var shouldRefreshServer = false;
        var updateSucceeded = false;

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
                cancellationToken: ownedUpdateCts.Token).ConfigureAwait(true);

            if (!this.IsLifetimeAlive(lifetimeCt))
            {
                return false;
            }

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
                shouldRefreshServer = true;
                updateSucceeded = true;
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(result.DiagnosticReason))
                {
                    System.Diagnostics.Trace.TraceWarning($"[ClientUpdate] Failed: {result.DiagnosticReason}");
                }

                this.ShowMessageBoxOrCapture(
                    result.Message,
                    LauncherLocalization.Get("UpdateConfirmTitle", this._language),
                    MessageBoxIcon.Warning);
            }
        }
        finally
        {
            this._updateCts = null;
            this._isUpdating = false;
            if (!restartingForHandoff)
            {
                this.RefreshRecoveryStateFromDisk();
            }

            if (!this._isClosingOrDisposed && !this.IsDisposed && !this.Disposing && !restartingForHandoff)
            {
                this._repairButton.Enabled = true;
                this._resumeButton.Enabled = !this._isResuming;
                this.ClearTransientProgress();
                this.BindSelectedServer();
            }
        }

        if (shouldRefreshServer
            && !restartingForHandoff
            && this.IsLifetimeAlive(lifetimeCt)
            && ReferenceEquals(this._selectedServer, s)
            && (!string.IsNullOrWhiteSpace(s.WebsiteUrl) || s.IsLanDiscovered))
        {
            await this.RefreshServerDetailsAsync(s, preserveStatusWhenInfoUnavailable: true).ConfigureAwait(true);
        }

        return updateSucceeded;
    }

    internal async Task LaunchGameForServerAsync(SavedServerEntry s, string? ticketUser, string? ticket)
    {
        if (this._isUpdating || this._isLaunchingGame)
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
                string.Format(
                    CultureInfo.CurrentCulture,
                    LauncherLocalization.Get("MandatoryUpdateRequired", this._language),
                    ResolveUpdateTargetVersion(s)),
                LauncherLocalization.Get("UpdateConfirmTitle", this._language),
                MessageBoxIcon.Warning);
            return;
        }

        if (PakRepairAndUpdater.IsPackagedBuild || PakRepairAndUpdater.HasSignatureArtifacts(this._clientDir))
        {
            var verify = PakRepairAndUpdater.VerifyLocalFiles(this._clientDir, this.TrustedPublicKeysPem, this._language);
            if (!verify.IsValid)
            {
                this.LaunchBlockedCountForTests++;
                var msg = PakRepairAndUpdater.FormatIntegrityFailureForDisplay(verify, this._language);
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
        var canLaunch = false;
        TryPrepareClientLaunch(
            this._clientDir,
            resolveExe: () =>
            {
                exePath = GameExeLocator.Resolve(null, this._clientDir);
                return exePath;
            },
            launchAction: () => canLaunch = true,
            showMissingExe: () => this.ShowMessageBoxOrCapture(
                string.Format(CultureInfo.CurrentCulture, LauncherLocalization.Get("GameNotFound", this._language), GameExeLocator.DefaultFileName),
                "HNMO",
                MessageBoxIcon.Error),
            verifyLocalFiles: dir => PakRepairAndUpdater.VerifyLocalFiles(dir, this.TrustedPublicKeysPem, this._language),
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

        if (!canLaunch)
        {
            return;
        }

        this._isLaunchingGame = true;
        this._playButton.Enabled = false;
        this._playButton.BackColor = PlayButtonDisabledBackColor;
        this._playButton.ForeColor = PlayButtonDisabledForeColor;
        this._playButton.FlatAppearance.BorderColor = ControlBorder;
        this._playButton.Invalidate();
        try
        {
            ServerCatalog.SynchronizeSelectedSeasonPort(s);
            var endpoint = await this.PrepareLaunchEndpointAsync(s).ConfigureAwait(true);
            if (!endpoint.Ok)
            {
                return;
            }

            if (!this._servers.Contains(s))
            {
                this._servers.Add(s);
            }

            s.LastPlayedUtc = DateTimeOffset.UtcNow;
            s.LastPlayedSeason = string.IsNullOrWhiteSpace(s.SelectedSeason) ? "s6" : s.SelectedSeason;
            if (!this.SkipCatalogSaveForTests)
            {
                this.SaveCatalog();
            }

            var iniPath = ConfigIniSettingsStore.ResolveAndMigrateConfigIniPath(
                HostProfileLoader.LauncherDirectory,
                legacyExeDirectory: Path.GetDirectoryName(exePath) ?? Path.Combine(HostProfileLoader.LauncherDirectory, "game"));
            ConfigIniSettingsStore.EnsureDefaultLocaleBeforeLaunch(iniPath, this._language);

            var launcher = new Launcher
            {
                HostAddress = endpoint.ConnectHost,
                HostPort = endpoint.Port,
                MainExePath = exePath!,
                IsRegistryOptional = true,
                LoginUsername = ticketUser,
                LoginTicket = ticket,
                HostName = s.Name,
                Realm = s.SelectedSeason,
                Language = this._language,
                WebHost = endpoint.WebHost,
                WebScheme = endpoint.WebScheme,
                WebPort = endpoint.WebPort,
            };
            launcher.LaunchClient();
            if (endpoint.UsedRelay && launcher.LastLaunchedProcess is { } gameProc)
            {
                this.TrackRelayGameProcess(gameProc);
            }

            this.RebuildServerCards();
            if (this._selectedServer is { LogoUrl.Length: > 0 } sel
                && !this._logoLoader.TryGetCached(sel.LogoUrl!, out _))
            {
                _ = this.LoadServerLogoAsync(sel);
            }
        }
        finally
        {
            this._isLaunchingGame = false;
            if (!this._isClosingOrDisposed && !this.IsDisposed)
            {
                this.BindSelectedServer();
                this.LayoutNewsHeaderRow();
                this.LayoutHeroActionsRow();
            }
        }
    }

    internal async Task<(bool Ok, string ConnectHost, int Port, string? WebHost, string? WebScheme, int? WebPort, bool UsedRelay)> PrepareLaunchEndpointAsync(SavedServerEntry s)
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

        var connectHost = s.Host;
        var (webHost, webScheme, webPort) = GameLauncher.ResolveWebMetadataEndpoint(s.WebsiteUrl);
        var usedRelay = false;

        if (!string.IsNullOrWhiteSpace(s.WebsiteUrl)
            && Uri.TryCreate(s.WebsiteUrl.Trim(), UriKind.Absolute, out var siteUri)
            && string.Equals(siteUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {

            int? tcpPing;
            try
            {
                tcpPing = await (this.MeasurePingOverrideForTests is not null
                    ? this.MeasurePingOverrideForTests(s.Host, port)
                    : ServerCatalog.MeasurePingAsync(s.Host, port, cancellationToken: this._lifetimeCts.Token)).ConfigureAwait(true);
            }
            catch (OperationCanceledException) when (this._lifetimeCts.IsCancellationRequested)
            {
                return (false, connectHost, port, webHost, webScheme, webPort, false);
            }

            // When raw TCP game port isn't open (Cloudflare Tunnel mode), run loopback WSS /relay forwarder cleanly.
            // If starting the relay fails, show a clear error and abort launching with an unreachable host.
            if (tcpPing is null)
            {
                try
                {
                    await this.DisposeRelayForwarderAsync().ConfigureAwait(true);
                    var forwarder = this.CreateRelayForwarderForTests?.Invoke() ?? new WssRelayForwarder();
                    this._relayForwarder = forwarder;
                    await forwarder.StartFromWebsiteAsync(siteUri, this._httpClient, this._lifetimeCts.Token).ConfigureAwait(true);
                    if (forwarder.BoundPorts.Contains(port))
                    {
                        connectHost = "127.0.0.1";
                        usedRelay = true;
                    }
                    else
                    {
                        string errorMsg;
                        if (forwarder.Conflicts.Count > 0)
                        {
                            var c = forwarder.Conflicts[0];
                            errorMsg = string.Equals(this._language, "vi", StringComparison.OrdinalIgnoreCase)
                                ? c.MessageVi
                                : c.MessageEn;
                        }
                        else
                        {
                            errorMsg = string.Format(
                                CultureInfo.CurrentCulture,
                                LauncherLocalization.Get("RelayConnectFailed", this._language),
                                port);
                        }

                        await this.DisposeRelayForwarderAsync().ConfigureAwait(true);
                        this.LaunchBlockedCountForTests++;
                        this.ShowMessageBoxOrCapture(errorMsg, "HNMO", MessageBoxIcon.Warning);
                        return (false, connectHost, port, webHost, webScheme, webPort, false);
                    }
                }
                catch (OperationCanceledException) when (this._lifetimeCts.IsCancellationRequested)
                {
                    await this.DisposeRelayForwarderAsync().ConfigureAwait(true);
                    return (false, connectHost, port, webHost, webScheme, webPort, false);
                }
                catch (Exception)
                {
                    await this.DisposeRelayForwarderAsync().ConfigureAwait(true);
                    this.LaunchBlockedCountForTests++;
                    var errorMsg = string.Format(
                        CultureInfo.CurrentCulture,
                        LauncherLocalization.Get("RelayConnectFailed", this._language),
                        port);
                    this.ShowMessageBoxOrCapture(errorMsg, "HNMO", MessageBoxIcon.Error);
                    return (false, connectHost, port, webHost, webScheme, webPort, false);
                }
            }
        }

        return (true, connectHost, port, webHost, webScheme, webPort, usedRelay);
    }

    private async Task DisposeRelayForwarderAsync()
    {
        if (this._relayForwarder is { } forwarder)
        {
            this._relayForwarder = null;
            await forwarder.DisposeAsync().ConfigureAwait(false);
        }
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

    private void UsePasswordButtonClick(object? sender, EventArgs e)
    {
        this._passwordRowPanel.Visible = !this._passwordRowPanel.Visible;
        this._usePasswordButton.Text = LauncherLocalization.Get(
            this._passwordRowPanel.Visible ? "HidePasswordLogin" : "UsePasswordInstead",
            this._language);
        this.RelayoutShellContent();
        if (this._passwordRowPanel.Visible && this._bodyScrollHost.VerticalScroll.Visible)
        {
            this._bodyScrollHost.ScrollControlIntoView(this._passwordRowPanel);
            this._bodyScrollHost.ScrollControlIntoView(this._passwordSignInPlayButton);
        }
    }

    private void ShowPasswordButtonClick(object? sender, EventArgs e)
    {
        this._passwordTextBox.UseSystemPasswordChar = !this._passwordTextBox.UseSystemPasswordChar;
        this._showPasswordButton.Text = LauncherLocalization.Get(
            this._passwordTextBox.UseSystemPasswordChar ? "ShowPassword" : "HidePassword",
            this._language);
    }

    private void PasswordTextBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode != Keys.Enter)
        {
            return;
        }

        e.SuppressKeyPress = true;
        e.Handled = true;
        this.PasswordSignInPlayButtonClick(this._passwordSignInPlayButton, EventArgs.Empty);
    }

    private void PasswordSignInPlayButtonClick(object? sender, EventArgs e)
    {
        if (this._isUpdating || this._isLaunchingGame || this._isSigningInWithPassword || this._selectedServer is not { } s)
        {
            return;
        }

        _ = this.SignInWithPasswordAndPlayAsync(s);
    }

    internal async Task SignInWithPasswordAndPlayAsync(SavedServerEntry s)
    {
        if (this._isUpdating || this._isLaunchingGame || this._isSigningInWithPassword)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(s.WebsiteUrl))
        {
            this.ShowMessageBoxOrCapture(
                LauncherLocalization.Get("PasswordLoginNoWebsite", this._language),
                LauncherLocalization.Get("AppTitle", this._language),
                MessageBoxIcon.Warning);
            return;
        }

        var loginName = this._usernameTextBox.Text.Trim();
        var password = this._passwordTextBox.Text;
        if (string.IsNullOrEmpty(loginName) || string.IsNullOrEmpty(password))
        {
            if (string.IsNullOrEmpty(loginName))
            {
                this._usernameTextBox.Focus();
            }
            else
            {
                this._passwordTextBox.Focus();
            }

            this.ShowMessageBoxOrCapture(
                LauncherLocalization.Get("PasswordLoginMissingFields", this._language),
                LauncherLocalization.Get("AppTitle", this._language),
                MessageBoxIcon.Warning);
            return;
        }

        if (this._rememberMeCheckBox.Checked)
        {
            try
            {
                this._credentialStore.Save(s.GetCredentialKey(), loginName, password);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                this.WarnLoginNotSaved(ex);
            }
        }
        else
        {
            this.ForgetLogin(s);
        }

        if (!await this.EnsureUpdateClearedBeforeLaunchAsync(s).ConfigureAwait(true))
        {
            return;
        }

        var ct = this._lifetimeCts.Token;
        this._isSigningInWithPassword = true;
        this._passwordSignInPlayButton.Enabled = false;
        this.ApplyBrandTheme(this._selectedServer);
        try
        {
            var baseUri = new Uri(s.WebsiteUrl.TrimEnd('/') + "/");
            var (ok, ticketUser, ticket, errorMsg) = await this.RequestDesktopTicketWithPasswordAsync(
                baseUri,
                loginName,
                password,
                string.IsNullOrWhiteSpace(s.ServerId) ? "default" : s.ServerId,
                ServerCatalog.ResolvePreferredSeason(s).SeasonId,
                ct).ConfigureAwait(true);

            if (!this.IsLifetimeAlive(ct) || this._isUpdating || !ReferenceEquals(this._selectedServer, s))
            {
                return;
            }

            if (!ok || string.IsNullOrWhiteSpace(ticket))
            {
                this.ShowMessageBoxOrCapture(
                    errorMsg ?? LauncherLocalization.Get("PasswordLoginWebsiteUnavailable", this._language),
                    LauncherLocalization.Get("AppTitle", this._language),
                    MessageBoxIcon.Warning);
                return;
            }

            var resolvedUser = string.IsNullOrWhiteSpace(ticketUser) ? loginName : ticketUser;
            var (redeemOk, gameTicket, redeemError) = await this.RedeemDesktopTicketAsync(s, resolvedUser, ticket, ct).ConfigureAwait(true);
            if (!this.IsLifetimeAlive(ct) || this._isUpdating || !ReferenceEquals(this._selectedServer, s))
            {
                return;
            }

            if (!redeemOk || string.IsNullOrWhiteSpace(gameTicket))
            {
                this.ShowMessageBoxOrCapture(
                    redeemError ?? LauncherLocalization.Get("PasswordLoginWebsiteUnavailable", this._language),
                    LauncherLocalization.Get("AppTitle", this._language),
                    MessageBoxIcon.Warning);
                return;
            }

            await this.LaunchGameForServerAsync(s, resolvedUser, gameTicket).ConfigureAwait(true);
        }
        finally
        {
            this._isSigningInWithPassword = false;
            if (!this._isClosingOrDisposed && !this._passwordSignInPlayButton.IsDisposed)
            {
                this._passwordSignInPlayButton.Enabled = true;
                this.ApplyBrandTheme(this._selectedServer);
            }
        }
    }

    private async Task<(bool Ok, string? LoginName, string? Ticket, string? ErrorMessage)> RequestDesktopTicketWithPasswordAsync(
        Uri baseUri,
        string loginName,
        string password,
        string serverId,
        string season,
        CancellationToken cancellationToken)
    {
        try
        {
            var ticketUri = new Uri(baseUri, "portal/desktop-ticket");
            var ticketPayload = System.Text.Json.JsonSerializer.Serialize(new
            {
                loginName,
                password,
                serverId,
                season,
            });
            using var ticketReq = new HttpRequestMessage(HttpMethod.Post, ticketUri)
            {
                Content = new StringContent(ticketPayload, System.Text.Encoding.UTF8, "application/json"),
            };

            using var ticketResp = await this._httpClient.SendAsync(ticketReq, cancellationToken).ConfigureAwait(true);
            var ticketBody = await ticketResp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(true);
            if (!ticketResp.IsSuccessStatusCode)
            {
                return (false, null, null, this.MapPasswordLoginFailure(ticketResp.StatusCode, ticketBody));
            }

            using var doc = System.Text.Json.JsonDocument.Parse(ticketBody);
            var root = doc.RootElement;
            if (root.TryGetProperty("ticket", out var t) && !string.IsNullOrWhiteSpace(t.GetString()))
            {
                var returnedUser = root.TryGetProperty("loginName", out var ln) ? ln.GetString() : null;
                return (true, returnedUser, t.GetString(), null);
            }

            return (false, null, null, LauncherLocalization.Get("PasswordLoginWebsiteUnavailable", this._language));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return (false, null, null, null);
        }
        catch (Exception)
        {
            return (false, null, null, LauncherLocalization.Get("PasswordLoginWebsiteUnavailable", this._language));
        }
    }

    private string MapPasswordLoginFailure(System.Net.HttpStatusCode statusCode, string body)
    {
        if (statusCode == System.Net.HttpStatusCode.TooManyRequests)
        {
            return LauncherLocalization.Get("PasswordLoginTooManyTries", this._language);
        }

        if (statusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            return LauncherLocalization.Get("PasswordLoginWrongCredentials", this._language);
        }

        if (statusCode == System.Net.HttpStatusCode.BadRequest)
        {
            return LauncherLocalization.Get("PasswordLoginInvalidFields", this._language);
        }

        if (statusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Conflict)
        {
            var bridgeMessage = TryReadBridgeMessage(body, this._language);
            if (!string.IsNullOrWhiteSpace(bridgeMessage))
            {
                return bridgeMessage;
            }
        }

        return LauncherLocalization.Get("PasswordLoginWebsiteUnavailable", this._language);
    }

    private static string? TryReadBridgeMessage(string body, string language)
    {
        if (string.IsNullOrWhiteSpace(body) || !body.TrimStart().StartsWith('{'))
        {
            return null;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            var root = doc.RootElement;
            var key = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase) ? "messageVi" : "messageEn";
            if (root.TryGetProperty(key, out var msg) && msg.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                return msg.GetString();
            }

            var fallbackKey = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase) ? "messageEn" : "messageVi";
            if (root.TryGetProperty(fallbackKey, out var fallback) && fallback.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                return fallback.GetString();
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // Ignore malformed JSON from error bodies.
        }

        return null;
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

    private void PlayOnPhoneButtonClick(object? sender, EventArgs e)
    {
        if (this._selectedServer is { PhonePlay.Count: > 0 } server)
        {
            using var dialog = this.CreatePhoneDialog(server);
            dialog.ShowDialog(this);
        }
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
        if (!this.TryGetLifetimeToken(out var lifetimeCt))
        {
            return;
        }

        this._isUpdating = true;
        this._repairButton.Enabled = false;
        this._resumeButton.Enabled = false;
        this._updateProgressBar.Visible = true;
        this._updateProgressBar.Value = 5;
        this.SetTransientProgress(LauncherLocalization.Get("RepairingDownloading", this._language));
        this.BindSelectedServer();

        CancellationTokenSource updateCts;
        try
        {
            updateCts = CancellationTokenSource.CreateLinkedTokenSource(lifetimeCt);
        }
        catch (ObjectDisposedException)
        {
            this._isUpdating = false;
            return;
        }

        using var ownedUpdateCts = updateCts;
        this._updateCts = ownedUpdateCts;
        var restartingForHandoff = false;
        var shouldRefreshServer = false;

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
                cancellationToken: ownedUpdateCts.Token).ConfigureAwait(true);

            if (!this.IsLifetimeAlive(lifetimeCt))
            {
                return;
            }

            if (result.RestartRequired)
            {
                restartingForHandoff = true;
                this.SetTransientProgress(LauncherLocalization.Get("RestartingToFinishUpdate", this._language));
                Application.Exit();
                return;
            }

            this.RefreshRecoveryStateFromDisk();
            shouldRefreshServer = result.IsValid || result.FilesRepaired > 0;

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

            if (!this._isClosingOrDisposed && !this.IsDisposed && !this.Disposing && !restartingForHandoff)
            {
                this._repairButton.Enabled = true;
                this._resumeButton.Enabled = !this._isResuming;
                this.ClearTransientProgress();
                this.BindSelectedServer();
            }
        }

        if (shouldRefreshServer
            && !restartingForHandoff
            && this.IsLifetimeAlive(lifetimeCt)
            && this._selectedServer is { } sel
            && (!string.IsNullOrWhiteSpace(sel.WebsiteUrl) || sel.IsLanDiscovered))
        {
            await this.RefreshServerDetailsAsync(sel, preserveStatusWhenInfoUnavailable: true).ConfigureAwait(true);
        }
    }

    private Progress<ClientUpdateProgress> CreateUpdateProgressReporter() =>
        new(p =>
        {
            if (this._isClosingOrDisposed || this.IsDisposed || this.Disposing)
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

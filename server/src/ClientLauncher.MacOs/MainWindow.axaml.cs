// <copyright file="MainWindow.axaml.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using HNMO.ClientLauncher.Core;

/// <summary>
/// Main Mockup V2 launcher window for macOS Desktop Players.
/// Handles saved servers, <c>hnmo-server.json</c> profile loading, <c>hnmo://join</c> deep links,
/// <c>s6</c>/<c>s9</c>/<c>arena</c>/<c>classic</c> realm selection, Ed25519 update/repair checks, and C++ game launch.
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly string _clientRoot;
    private readonly string _updateRoot;
    private readonly string _userDataDir;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly ICredentialStore _credentialStore;
    private IReadOnlyDictionary<SavedServerEntry, (string OldKey, string NewKey)> _movedLogins = new Dictionary<SavedServerEntry, (string OldKey, string NewKey)>();
    private readonly Func<ProcessStartInfo, Process?> _processStarter;
    private readonly ClientSettings _settings;
    private readonly List<SavedServerEntry> _servers = new();

    /// <summary>The files whose last save failed.</summary>
    private readonly HashSet<string> _unsaved = new(StringComparer.Ordinal);

    private LauncherLanguage _language;
    private SavedServerEntry? _selectedServer;
    private bool _isBusy;
    private bool _isSigningInWithPassword;
    private bool _passwordPanelOpen;
    private bool _passwordVisible;
    private bool _localFilesHealthy = true;
    private string _installedVersion = "0.0.0";
    private string? _lastErrorOrInfo;
    private int _serverRefreshGeneration;
    private bool _isClosed;
    private Bitmap? _activeLogoBitmap;
    private CancellationTokenSource _lifecycleCts = new();

    private Button? _optionsButton;
    private Button? _supportButton;
    private Button? _langEnButton;
    private Button? _langViButton;
    private TextBlock? _appTitleText;
    private TextBlock? _appSubtitleText;
    private TextBlock? _heroEyebrowText;
    private TextBlock? _heroStatusLabel;
    private Ellipse? _heroStatusDot;
    private TextBlock? _heroHeadlineText;
    private Button? _viewNewsButton;
    private Button? _resumeSeasonButton;
    private TextBlock? _serverMonogramText;
    private Image? _serverLogoImage;
    private TextBlock? _selectedServerTitleText;
    private TextBlock? _selectedServerMetaText;
    private TextBlock? _selectedServerTaglineText;
    private TextBlock? _noticePreviewTitleText;
    private TextBlock? _noticePreviewSummaryText;
    private TextBlock? _serversHeaderText;
    private StackPanel? _serverListPanel;
    private UniformGrid? _seasonChipsGrid;
    private TextBlock? _statusFeedbackText;
    private ProgressBar? _operationProgressBar;
    private TextBlock? _joinSignInHintText;
    private Button? _primaryCtaButton;
    private Button? _webSignInButton;
    private Button? _playOnWebButton;
    private Button? _playOnPhoneButton;
    private Button? _usePasswordToggleButton;
    private Border? _passwordLoginPanel;
    private TextBlock? _passwordUsernameLabel;
    private TextBox? _passwordUsernameBox;
    private TextBlock? _passwordSecretLabel;
    private TextBox? _passwordSecretBox;
    private CheckBox? _passwordRememberCheckBox;
    private Button? _showPasswordButton;
    private Button? _passwordSignInPlayButton;
    private MenuItem? _menuAddByUrl;
    private MenuItem? _menuAddManual;
    private MenuItem? _menuScanLan;
    private MenuItem? _menuRemoveServer;
    private TextBlock? _developerCreditLabel;
    private Border? _topBarBrandBadge;
    private TextBlock? _topBarBrandGlyph;
    private Border? _langSwitchBorder;

    /// <summary>Optional user config directory override for deterministic tests.</summary>
    internal string? UserConfigRootForTests { get; set; }

    internal Func<bool?>? MacGpuProbeForTests { get; set; }
    private Border? _heroCardBorder;
    private Border? _selectedServerCardBorder;
    private Border? _serverMonogramBorder;
    private Border? _rightColumnCardBorder;
    private Border? _noticePreviewCard;
    private LauncherBrandPalette _palette = LauncherBrandPalette.Default;

    /// <summary>
    /// Initializes a new instance of the <see cref="MainWindow"/> class for XAML designer / default runtime.
    /// </summary>
    public MainWindow()
        : this(initialJoinUri: null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MainWindow"/> class with optional test/startup dependencies.
    /// </summary>
    /// <param name="initialJoinUri">Optional startup <c>hnmo://join?...</c> URI.</param>
    /// <param name="overrideClientRoot">Optional override client root directory.</param>
    /// <param name="overrideUserDataDir">Optional override writable user-data directory.</param>
    /// <param name="httpClient">Optional injected <see cref="HttpClient"/>.</param>
    /// <param name="credentialStore">Optional injected credential store.</param>
    /// <param name="processStarter">Optional injected game starter delegate for tests.</param>
    /// <param name="autoRefreshOnOpen">Whether opening triggers background health/metadata refresh.</param>
    public MainWindow(
        string? initialJoinUri = null,
        string? overrideClientRoot = null,
        string? overrideUserDataDir = null,
        HttpClient? httpClient = null,
        ICredentialStore? credentialStore = null,
        Func<ProcessStartInfo, Process?>? processStarter = null,
        bool autoRefreshOnOpen = true)
    {
        this.InitializeComponent();
        this.TryAssignWindowIcon();

        this._userDataDir = HostProfileLoader.GetUserDataDirectory(overrideUserDataDir);
        this._settings = ClientSettings.Load(ClientSettings.GetDefaultFilePath(this._userDataDir));
        this._clientRoot = string.IsNullOrWhiteSpace(overrideClientRoot)
            ? HostProfileLoader.ResolveClientDataDirectory(HostProfileLoader.LauncherDirectory, this._settings.CustomClientDirectory)
            : System.IO.Path.GetFullPath(overrideClientRoot);
        this._updateRoot = ClientHostUpdater.ResolveUpdateTargetRoot(this._clientRoot, this._userDataDir);

        this._ownsHttpClient = httpClient is null;
        this._httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        this._credentialStore = credentialStore ?? new MacOsCredentialStore(System.IO.Path.Combine(this._userDataDir, "credentials"));
        this._processStarter = processStarter ?? GameLauncher.StartGameClient;
        this._language = LauncherLocalization.ParseLanguageTag(this._settings.Language);

        this.ResolveNamedControls();
        this.WireEvents();

        // Recover any interrupted update journal in writable storage only (never writes inside HNMO.app).
        if (Directory.Exists(this._updateRoot))
        {
            _ = ClientUpdateTransactionStore.RecoverOnStartup(this._updateRoot);
        }

        this._installedVersion = this.ReadActiveInstalledVersion();

        this.LoadInitialServers(initialJoinUri);
        this.RenderAllUi();

        this.Opened += (_, _) =>
        {
            if (autoRefreshOnOpen && !this._isClosed)
            {
                this.RunUiTask(() => this.RefreshAllAsync(this._lifecycleCts.Token));
            }
        };

        this.Closed += (_, _) =>
        {
            this._isClosed = true;
            this._lifecycleCts.Cancel();
            this._lifecycleCts.Dispose();
            this.DisposeActiveLogoBitmap();
            if (this._ownsHttpClient)
            {
                this._httpClient.Dispose();
            }
        };
    }

    /// <summary>Gets the active launcher UI language.</summary>
    public LauncherLanguage CurrentLanguage => this._language;

    /// <summary>Gets the localized developer credit shown in the launcher footer.</summary>
    public string DeveloperCreditText => this._developerCreditLabel?.Text ?? string.Empty;

    /// <summary>Gets the active resolved brand palette (for tests).</summary>
    public LauncherBrandPalette ActiveBrandPalette => this._palette;

    /// <summary>Gets the currently selected server entry, if any.</summary>
    public SavedServerEntry? GetSelectedServer() => this._selectedServer;

    /// <summary>Gets the current server list rendered on the right-hand panel.</summary>
    public IReadOnlyList<SavedServerEntry> GetServers() => this._servers;

    /// <summary>Gets the resolved primary CTA action for the current launcher state.</summary>
    public PrimaryCtaAction GetPrimaryCtaAction() =>
        PakRepairAndUpdater.ResolvePrimaryCta(this._isBusy, this._selectedServer, this._installedVersion, this._localFilesHealthy);

    /// <summary>
    /// Replaces the loaded server list cleanly for deterministic testing or state reset.
    /// </summary>
    /// <param name="servers">Server entries to display.</param>
    /// <param name="selectedStableKey">Optional server stable key to preselect.</param>
    public void SetTestServers(IEnumerable<SavedServerEntry> servers, string? selectedStableKey = null)
    {
        ArgumentNullException.ThrowIfNull(servers);
        this._servers.Clear();
        this._servers.AddRange(servers);
        this._selectedServer = this._servers.FirstOrDefault(s =>
            !string.IsNullOrWhiteSpace(selectedStableKey) &&
            string.Equals(s.GetStableKey(), selectedStableKey, StringComparison.OrdinalIgnoreCase))
            ?? this._servers.FirstOrDefault();
        this.RenderAllUi();
    }

    /// <summary>
    /// Switches the launcher language and persists the selection.
    /// </summary>
    /// <param name="language">Target UI language.</param>
    public void SwitchLanguage(LauncherLanguage language)
    {
        this._language = language;
        this._settings.Language = LauncherLocalization.ToLanguageTag(language);
        this.TrySave("settings", this.SaveSettings);
        this.RenderAllUi();
    }

    /// <summary>
    /// Selects a season (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>) on the active server and updates UI state.
    /// </summary>
    /// <param name="seasonKey">Season key string.</param>
    public void SelectSeason(string seasonKey)
    {
        if (this._selectedServer is null)
        {
            return;
        }

        this._selectedServer.SelectedSeason = UriSchemeRegistrar.NormalizeSeason(seasonKey);
        this.PersistCatalog();
        this.RenderAllUi();
    }

    /// <summary>
    /// Brings the launcher window to focus cleanly across platforms.
    /// </summary>
    public void BringToFront()
    {
        if (!this.IsVisible)
        {
            this.Show();
        }

        if (this.WindowState == WindowState.Minimized)
        {
            this.WindowState = WindowState.Normal;
        }

        this.Activate();
        this.Focus();
    }

    /// <summary>
    /// Handles an incoming <c>hnmo://join?...</c> link received via macOS AppleEvent, CLI, or single-instance IPC.
    /// </summary>
    /// <param name="rawUri">Raw URI string.</param>
    /// <returns><c>true</c> if valid and applied.</returns>
    public bool HandleIncomingJoinUri(string? rawUri)
    {
        if (!UriSchemeRegistrar.TryParseJoinUri(rawUri, out var req) || req is null)
        {
            this._lastErrorOrInfo = LauncherLocalization.Get("ErrorJoinUriInvalid", this._language);
            this.RenderPrimaryActions();
            return false;
        }

        var entry = ServerCatalog.UpsertServer(
            this._servers,
            req.Host,
            req.Port,
            req.Name,
            req.Season,
            req.WebsiteUrl,
            req.ServerId);

        if (!string.IsNullOrWhiteSpace(req.Username))
        {
            entry.LastUsername = req.Username;
        }

        if (!string.IsNullOrWhiteSpace(req.Ticket))
        {
            entry.PendingTicket = req.Ticket;
        }

        this._selectedServer = entry;
        this._settings.SelectedServerKey = entry.GetStableKey();
        this.LoadSavedCredentialsForSelectedServer();
        this.PersistCatalog();
        this.RenderAllUi();

        if (!this._isClosed &&
            !string.IsNullOrWhiteSpace(req.Username) &&
            !string.IsNullOrWhiteSpace(req.Ticket) &&
            !string.IsNullOrWhiteSpace(entry.WebsiteUrl))
        {
            this.RunUiTask(() => this.RefreshAndRedeemJoinAsync(entry, req.Username, req.Ticket, this._lifecycleCts.Token));
        }
        else if (!this._isClosed)
        {
            this.RunUiTask(() => this.RefreshServerAsync(entry, this._lifecycleCts.Token));
        }

        return true;
    }

    /// <summary>
    /// Constructs a validated <see cref="ProcessStartInfo"/> and launches the C++ macOS client
    /// for the currently selected server and season, honoring pending web tickets.
    /// </summary>
    /// <returns><c>true</c> when game launch succeeds.</returns>
    public bool TryLaunchSelectedServer()
    {
        if (this._selectedServer is null)
        {
            return false;
        }

        if (OperatingSystem.IsMacOS() && MacGpuSupport.Check(this.MacGpuProbeForTests) == MacGpuCheckResult.TooOld)
        {
            this._lastErrorOrInfo = LauncherLocalization.Get("ErrorMacGpuTooOld", this._language);
            this.RenderAllUi();
            return false;
        }

        var gameExe = this.ResolveActiveGameExecutable();
        if (gameExe is null)
        {
            this._localFilesHealthy = false;
            this._lastErrorOrInfo = LauncherLocalization.Get("ErrorGameMissing", this._language);
            this.RenderAllUi();
            return false;
        }

        var seasonOption = ServerCatalog.ResolveSelectedSeasonOption(this._selectedServer);
        var host = GameLauncher.ValidateClientHost(this._selectedServer.Host);
        if (host is null)
        {
            this._lastErrorOrInfo = LauncherLocalization.Get("ErrorInvalidHost", this._language);
            this.RenderPrimaryActions();
            return false;
        }

        var activeRoot = this.ResolveActiveClientRoot();
        var workDir = GameLauncher.ResolveGameWorkingDirectory(gameExe, activeRoot);
        var iniPath = ConfigIniSettingsStore.ResolveAndMigrateConfigIniPath(
            activeRoot,
            legacyExeDirectory: System.IO.Path.Combine(activeRoot, "HNMO-game.app", "Contents", "MacOS"),
            userConfigRoot: this.UserConfigRootForTests);
        var launcherLang = this._language == LauncherLanguage.Vietnamese ? "vi" : "en";
        ConfigIniSettingsStore.EnsureDefaultLocaleBeforeLaunch(iniPath, launcherLang);
        var username = this._selectedServer.LastUsername;
        var ticket = this._selectedServer.PendingTicket;

        try
        {
            var (webHost, webScheme, webPort) = GameLauncher.ResolveWebMetadataEndpoint(this._selectedServer.WebsiteUrl);
            var startInfo = GameLauncher.CreateStartInfo(
                gameExe,
                host,
                seasonOption.Port,
                workDir,
                username,
                ticket,
                this._selectedServer.Name,
                seasonOption.Key,
                webHost: webHost,
                webScheme: webScheme,
                webPort: webPort);
            var proc = this._processStarter(startInfo);
            var started = proc is not null || this._processStarter != GameLauncher.StartGameClient;
            if (started)
            {
                this._selectedServer.PendingTicket = null;
                this._lastErrorOrInfo = null;
                this.RenderPrimaryActions();
            }

            return started;
        }
        catch (Exception exception)
        {
            this._lastErrorOrInfo = LauncherLocalization.Get("ErrorLaunchFailed", this._language, exception.Message);
            this.RenderAllUi();
            return false;
        }
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private void TryAssignWindowIcon()
    {
        if (Application.Current is null)
        {
            return;
        }

        try
        {
            var uri = new Uri("avares://HNMO/Assets/HNMO.ico");
            if (AssetLoader.Exists(uri))
            {
                using var stream = AssetLoader.Open(uri);
                this.Icon = new WindowIcon(stream);
            }
        }
        catch (Exception)
        {
        }
    }

    private void ResolveNamedControls()
    {
        this._optionsButton = this.FindControl<Button>("OptionsButton");
        this._supportButton = this.FindControl<Button>("SupportButton");
        this._langEnButton = this.FindControl<Button>("LangEnButton");
        this._langViButton = this.FindControl<Button>("LangViButton");
        this._appTitleText = this.FindControl<TextBlock>("AppTitleText");
        this._appSubtitleText = this.FindControl<TextBlock>("AppSubtitleText");
        this._heroEyebrowText = this.FindControl<TextBlock>("HeroEyebrowText");
        this._heroStatusLabel = this.FindControl<TextBlock>("HeroStatusLabel");
        this._heroStatusDot = this.FindControl<Ellipse>("HeroStatusDot");
        this._heroHeadlineText = this.FindControl<TextBlock>("HeroHeadlineText");
        this._viewNewsButton = this.FindControl<Button>("ViewNewsButton");
        this._resumeSeasonButton = this.FindControl<Button>("ResumeSeasonButton");
        this._serverMonogramText = this.FindControl<TextBlock>("ServerMonogramText");
        this._serverLogoImage = this.FindControl<Image>("ServerLogoImage");
        this._selectedServerTitleText = this.FindControl<TextBlock>("SelectedServerTitleText");
        this._selectedServerMetaText = this.FindControl<TextBlock>("SelectedServerMetaText");
        this._selectedServerTaglineText = this.FindControl<TextBlock>("SelectedServerTaglineText");
        this._noticePreviewTitleText = this.FindControl<TextBlock>("NoticePreviewTitleText");
        this._noticePreviewSummaryText = this.FindControl<TextBlock>("NoticePreviewSummaryText");
        this._serversHeaderText = this.FindControl<TextBlock>("ServersHeaderText");
        this._serverListPanel = this.FindControl<StackPanel>("ServerListPanel");
        this._seasonChipsGrid = this.FindControl<UniformGrid>("SeasonChipsGrid");
        this._statusFeedbackText = this.FindControl<TextBlock>("StatusFeedbackText");
        this._operationProgressBar = this.FindControl<ProgressBar>("OperationProgressBar");
        this._joinSignInHintText = this.FindControl<TextBlock>("JoinSignInHintText");
        this._primaryCtaButton = this.FindControl<Button>("PrimaryCtaButton");
        this._webSignInButton = this.FindControl<Button>("WebSignInButton");
        this._playOnWebButton = this.FindControl<Button>("PlayOnWebButton");
        this._playOnPhoneButton = this.FindControl<Button>("PlayOnPhoneButton");
        this._usePasswordToggleButton = this.FindControl<Button>("UsePasswordToggleButton");
        this._passwordLoginPanel = this.FindControl<Border>("PasswordLoginPanel");
        this._passwordUsernameLabel = this.FindControl<TextBlock>("PasswordUsernameLabel");
        this._passwordUsernameBox = this.FindControl<TextBox>("PasswordUsernameBox");
        this._passwordSecretLabel = this.FindControl<TextBlock>("PasswordSecretLabel");
        this._passwordSecretBox = this.FindControl<TextBox>("PasswordSecretBox");
        this._passwordRememberCheckBox = this.FindControl<CheckBox>("PasswordRememberCheckBox");
        this._showPasswordButton = this.FindControl<Button>("ShowPasswordButton");
        this._passwordSignInPlayButton = this.FindControl<Button>("PasswordSignInPlayButton");
        this._menuAddByUrl = this.FindControl<MenuItem>("MenuAddByUrl");
        this._menuAddManual = this.FindControl<MenuItem>("MenuAddManual");
        this._topBarBrandBadge = this.FindControl<Border>("TopBarBrandBadge");
        this._topBarBrandGlyph = this.FindControl<TextBlock>("TopBarBrandGlyph");
        this._langSwitchBorder = this.FindControl<Border>("LangSwitchBorder");
        this._heroCardBorder = this.FindControl<Border>("HeroCardBorder");
        this._selectedServerCardBorder = this.FindControl<Border>("SelectedServerCardBorder");
        this._serverMonogramBorder = this.FindControl<Border>("ServerMonogramBorder");
        this._rightColumnCardBorder = this.FindControl<Border>("RightColumnCardBorder");
        this._noticePreviewCard = this.FindControl<Border>("NoticePreviewCard");
        this._menuScanLan = this.FindControl<MenuItem>("MenuScanLan");
        this._menuRemoveServer = this.FindControl<MenuItem>("MenuRemoveServer");
        this._developerCreditLabel = this.FindControl<TextBlock>("DeveloperCreditLabel");
    }

    private void WireEvents()
    {
        if (this._langEnButton is not null)
        {
            this._langEnButton.Click += (_, _) => this.SwitchLanguage(LauncherLanguage.English);
        }

        if (this._langViButton is not null)
        {
            this._langViButton.Click += (_, _) => this.SwitchLanguage(LauncherLanguage.Vietnamese);
        }

        if (this._optionsButton is not null)
        {
            this._optionsButton.Click += (_, _) => this.RunUiTask(this.OpenOptionsAsync);
        }

        if (this._supportButton is not null)
        {
            this._supportButton.Click += (_, _) => this.RunUiTask(this.OpenSupportAsync);
        }

        if (this._viewNewsButton is not null)
        {
            this._viewNewsButton.Click += (_, _) => this.RunUiTask(this.OpenNewsModalAsync);
        }

        if (this._resumeSeasonButton is not null)
        {
            this._resumeSeasonButton.Click += (_, _) => this.RunUiTask(this.ExecutePrimaryCtaAsync);
        }

        if (this._primaryCtaButton is not null)
        {
            this._primaryCtaButton.Click += (_, _) => this.RunUiTask(this.ExecutePrimaryCtaAsync);
        }

        if (this._webSignInButton is not null)
        {
            this._webSignInButton.Click += (_, _) =>
            {
                if (this._selectedServer is not null &&
                    !ExternalBrowserOpener.TryOpen(ServerCatalog.BuildWebSignInUrl(this._selectedServer)))
                {
                    this._lastErrorOrInfo = LauncherLocalization.Get("ErrorOpenBrowserFailed", this._language);
                    this.RenderPrimaryActions();
                }
            };
        }

        if (this._playOnPhoneButton is not null)
        {
            this._playOnPhoneButton.Click += (_, _) => this.RunUiTask(this.OpenPhoneWindowAsync);
        }

        if (this._usePasswordToggleButton is not null)
        {
            this._usePasswordToggleButton.Click += (_, _) =>
            {
                this._passwordPanelOpen = !this._passwordPanelOpen;
                this.AdjustHeightForPasswordPanel();
                this.RenderPasswordSignInSection();
                if (this._passwordPanelOpen && this._passwordUsernameBox is not null)
                {
                    this._passwordUsernameBox.Focus();
                }
            };
        }

        if (this._showPasswordButton is not null)
        {
            this._showPasswordButton.Click += (_, _) =>
            {
                this._passwordVisible = !this._passwordVisible;
                if (this._passwordSecretBox is not null)
                {
                    this._passwordSecretBox.PasswordChar = this._passwordVisible ? '\0' : '•';
                }

                this.RenderPasswordSignInSection();
            };
        }

        if (this._passwordUsernameBox is not null)
        {
            this._passwordUsernameBox.KeyDown += (_, e) =>
            {
                if (e.Key == Avalonia.Input.Key.Enter)
                {
                    e.Handled = true;
                    this._passwordSecretBox?.Focus();
                }
            };
        }

        if (this._passwordSecretBox is not null)
        {
            this._passwordSecretBox.KeyDown += (_, e) =>
            {
                if (e.Key == Avalonia.Input.Key.Enter)
                {
                    e.Handled = true;
                    this.RunUiTask(this.SignInWithPasswordAndPlayAsync);
                }
            };
        }

        if (this._passwordSignInPlayButton is not null)
        {
            this._passwordSignInPlayButton.Click += (_, _) => this.RunUiTask(this.SignInWithPasswordAndPlayAsync);
        }

        if (this._playOnWebButton is not null)
        {
            this._playOnWebButton.Click += (_, _) =>
            {
                if (this._selectedServer is not null &&
                    !ExternalBrowserOpener.TryOpen(ServerCatalog.BuildPlayInBrowserUrl(this._selectedServer)))
                {
                    this._lastErrorOrInfo = LauncherLocalization.Get("ErrorOpenBrowserFailed", this._language);
                    this.RenderPrimaryActions();
                }
            };
        }

        if (this._menuAddByUrl is not null)
        {
            this._menuAddByUrl.Click += (_, _) => this.RunUiTask(this.PromptAddServerAsync);
        }

        if (this._menuAddManual is not null)
        {
            this._menuAddManual.Click += (_, _) => this.RunUiTask(this.PromptAddServerAsync);
        }

        if (this._menuScanLan is not null)
        {
            this._menuScanLan.Click += (_, _) =>
            {
                if (!this._isClosed)
                {
                    this.RunUiTask(() => this.ScanLanAsync(this._lifecycleCts.Token));
                }
            };
        }

        if (this._menuRemoveServer is not null)
        {
            this._menuRemoveServer.Click += (_, _) => this.RemoveSelectedServer();
        }
    }

    private void LoadInitialServers(string? initialJoinUri)
    {
        var saved = ServerCatalog.Load(ServerCatalog.GetCatalogFilePath(this._userDataDir));
        this._servers.AddRange(saved);
        this._movedLogins = ServerCatalog.FindMovedLogins(saved, s => s.GetLegacyCredentialKey(), s => s.GetCredentialKey());

        var profileResult = HostProfileLoader.Load(HostProfileLoader.LauncherDirectory);
        if (profileResult.Status == HostProfileStatus.Loaded && profileResult.Profile is { } profile)
        {
            var entry = ServerCatalog.UpsertServer(
                this._servers,
                profile.Host,
                profile.Port,
                profile.DisplayName,
                profile.Season ?? "s6",
                profile.WebsiteUrl,
                profile.ServerId,
                profile.ClientUpdatePublicKeyPem);
            this._selectedServer = entry;
        }
        else if (profileResult.Status == HostProfileStatus.Invalid)
        {
            this._lastErrorOrInfo = LauncherLocalization.Get("ErrorHostProfileInvalid", this._language);
        }

        if (!string.IsNullOrWhiteSpace(initialJoinUri) && this.HandleIncomingJoinUri(initialJoinUri))
        {
            return;
        }

        if (this._selectedServer is null && !string.IsNullOrWhiteSpace(this._settings.SelectedServerKey))
        {
            this._selectedServer = this._servers.FirstOrDefault(s =>
                string.Equals(s.GetStableKey(), this._settings.SelectedServerKey, StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.GetLegacyCredentialKey(), this._settings.SelectedServerKey, StringComparison.OrdinalIgnoreCase));
        }

        this._selectedServer ??= this._servers.FirstOrDefault();
    }

    private void RenderAllUi()
    {
        this.ApplyBrandTheme(this._selectedServer);
        var lang = this._language;
        var brandTitle = !string.IsNullOrWhiteSpace(this._selectedServer?.Name)
            ? this._selectedServer!.Name.Trim()
            : LauncherLocalization.Get("WindowTitle", lang);
        this.Title = brandTitle;
        if (this._appTitleText is not null)
        {
            this._appTitleText.Text = brandTitle;
        }

        if (this._appSubtitleText is not null)
        {
            this._appSubtitleText.Text = LauncherLocalization.Get("HeaderSubtitle", lang);
        }

        if (this._optionsButton is not null)
        {
            this._optionsButton.Content = LauncherLocalization.Get("BtnOptions", lang);
        }

        if (this._supportButton is not null)
        {
            this._supportButton.Content = LauncherLocalization.Get("BtnSupport", lang);
        }

        this.RenderLanguageToggle();

        if (this._heroEyebrowText is not null)
        {
            this._heroEyebrowText.Text = LauncherLocalization.Get("HeroEyebrow", lang);
        }

        if (this._viewNewsButton is not null)
        {
            this._viewNewsButton.Content = LauncherLocalization.Get("ViewServerNews", lang);
            this._viewNewsButton.IsVisible = this._selectedServer is not null;
        }

        if (this._serversHeaderText is not null)
        {
            this._serversHeaderText.Text = LauncherLocalization.Get("ServersHeader", lang);
        }

        if (this._joinSignInHintText is not null)
        {
            this._joinSignInHintText.Text = LauncherLocalization.Get("JoinSignInHint", lang);
        }

        if (this._menuAddByUrl is not null)
        {
            this._menuAddByUrl.Header = LauncherLocalization.Get("MenuAddByUrl", lang);
        }

        if (this._menuAddManual is not null)
        {
            this._menuAddManual.Header = LauncherLocalization.Get("MenuAddManual", lang);
        }

        if (this._menuScanLan is not null)
        {
            this._menuScanLan.Header = LauncherLocalization.Get("MenuScanLan", lang);
        }

        if (this._menuRemoveServer is not null)
        {
            this._menuRemoveServer.Header = LauncherLocalization.Get("MenuRemoveServer", lang);
            this._menuRemoveServer.IsEnabled = this._selectedServer is not null;
        }

        if (this._developerCreditLabel is not null)
        {
            this._developerCreditLabel.Text = LauncherLocalization.Get("PoweredByHnmoDevelopedBy", lang);
            this._developerCreditLabel.IsVisible = true;
        }

        this.RenderSelectedServer();
        this.RenderServerCards();
        this.RenderSeasonChips();
        this.RenderPrimaryActions();
    }

    private void ApplyBrandTheme(SavedServerEntry? server)
    {
        this._palette = server is null
            ? LauncherBrandPalette.Default
            : LauncherBrandPalette.FromBrand(server.AccentColor, server.BackgroundColor, server.PanelColor, server.TextColor);

        var bgWindowBrush = new SolidColorBrush(LauncherThemeColors.ToColor(this._palette.BgWindow));
        var bgCardBrush = new SolidColorBrush(LauncherThemeColors.ToColor(this._palette.BgCard));
        var bgInnerBrush = new SolidColorBrush(LauncherThemeColors.ToColor(this._palette.BgInner));
        var bgButtonBrush = new SolidColorBrush(LauncherThemeColors.ToColor(this._palette.BgButton));
        var borderBrush = new SolidColorBrush(LauncherThemeColors.ToColor(this._palette.BorderMuted));
        var accentBrush = new SolidColorBrush(LauncherThemeColors.ToColor(this._palette.Accent));
        var accentInkBrush = new SolidColorBrush(LauncherThemeColors.ToColor(this._palette.AccentInk));
        var accentOnPanelBrush = new SolidColorBrush(LauncherThemeColors.ToColor(this._palette.AccentOnPanel));
        var textOnWindowBrush = new SolidColorBrush(LauncherThemeColors.ToColor(this._palette.TextOnWindow));
        var textPrimaryBrush = new SolidColorBrush(LauncherThemeColors.ToColor(this._palette.TextPrimary));
        var textMutedBrush = new SolidColorBrush(LauncherThemeColors.ToColor(this._palette.TextMuted));

        this.Background = bgWindowBrush;
        this.Foreground = textOnWindowBrush;
        LauncherThemeColors.ApplyPaletteResources(this, this._palette);

        if (this._topBarBrandBadge is not null)
        {
            this._topBarBrandBadge.Background = accentBrush;
        }

        if (this._topBarBrandGlyph is not null)
        {
            this._topBarBrandGlyph.Foreground = accentInkBrush;
        }

        if (this._appTitleText is not null)
        {
            this._appTitleText.Foreground = textOnWindowBrush;
        }

        if (this._appSubtitleText is not null)
        {
            this._appSubtitleText.Foreground = textOnWindowBrush;
        }

        if (this._developerCreditLabel is not null)
        {
            this._developerCreditLabel.Foreground = textOnWindowBrush;
        }

        if (this._langSwitchBorder is not null)
        {
            this._langSwitchBorder.Background = bgCardBrush;
            this._langSwitchBorder.BorderBrush = borderBrush;
        }

        foreach (var btn in new[] { this._optionsButton, this._supportButton, this._webSignInButton, this._playOnWebButton, this._playOnPhoneButton })
        {
            if (btn is not null)
            {
                btn.Background = bgButtonBrush;
                btn.Foreground = textPrimaryBrush;
                btn.BorderBrush = borderBrush;
            }
        }

        // Hero artwork is always dark, so keep hero overlay buttons dark even in light themes.
        var heroBtnBack = new SolidColorBrush(Color.Parse("#CC191F1B"));
        var heroBtnHover = new SolidColorBrush(Color.Parse("#E6283029"));
        var heroBtnBorder = new SolidColorBrush(Color.Parse("#5A665D"));
        var heroBtnHoverBorder = new SolidColorBrush(Color.Parse("#8A998E"));
        var heroTextLight = new SolidColorBrush(Color.Parse("#ECEFEA"));
        var heroTextGold = new SolidColorBrush(Color.Parse("#F1C67E"));
        foreach (var (heroBtn, heroFg) in new[] { (this._viewNewsButton, heroTextLight), (this._resumeSeasonButton, heroTextGold) })
        {
            if (heroBtn is null)
            {
                continue;
            }

            heroBtn.Resources["HnmoBtnBack"] = heroBtnBack;
            heroBtn.Resources["HnmoBtnHoverBack"] = heroBtnHover;
            heroBtn.Resources["HnmoBtnBorder"] = heroBtnBorder;
            heroBtn.Resources["HnmoBtnHoverBorder"] = heroBtnHoverBorder;
            heroBtn.Resources["HnmoBtnFore"] = heroFg;
            heroBtn.Foreground = heroFg;
        }

        if (this._heroCardBorder is not null)
        {
            this._heroCardBorder.Background = bgCardBrush;
            this._heroCardBorder.BorderBrush = borderBrush;
        }

        if (this._selectedServerCardBorder is not null)
        {
            this._selectedServerCardBorder.Background = bgCardBrush;
            this._selectedServerCardBorder.BorderBrush = borderBrush;
        }

        if (this._serverMonogramBorder is not null)
        {
            this._serverMonogramBorder.Background = bgInnerBrush;
            this._serverMonogramBorder.BorderBrush = borderBrush;
        }

        if (this._serverMonogramText is not null)
        {
            this._serverMonogramText.Foreground = accentOnPanelBrush;
        }

        if (this._selectedServerTitleText is not null)
        {
            this._selectedServerTitleText.Foreground = textPrimaryBrush;
        }

        if (this._selectedServerMetaText is not null)
        {
            this._selectedServerMetaText.Foreground = textMutedBrush;
        }

        if (this._selectedServerTaglineText is not null)
        {
            this._selectedServerTaglineText.Foreground = textPrimaryBrush;
        }

        if (this._noticePreviewCard is not null)
        {
            this._noticePreviewCard.Background = bgInnerBrush;
            this._noticePreviewCard.BorderBrush = borderBrush;
        }

        if (this._noticePreviewTitleText is not null)
        {
            this._noticePreviewTitleText.Foreground = accentOnPanelBrush;
        }

        if (this._noticePreviewSummaryText is not null)
        {
            this._noticePreviewSummaryText.Foreground = textMutedBrush;
        }

        if (this._rightColumnCardBorder is not null)
        {
            this._rightColumnCardBorder.Background = bgCardBrush;
            this._rightColumnCardBorder.BorderBrush = borderBrush;
        }

        if (this._serversHeaderText is not null)
        {
            this._serversHeaderText.Foreground = textPrimaryBrush;
        }

        if (this._statusFeedbackText is not null)
        {
            this._statusFeedbackText.Foreground = textMutedBrush;
        }

        if (this._joinSignInHintText is not null)
        {
            this._joinSignInHintText.Foreground = textMutedBrush;
        }

        if (this._operationProgressBar is not null)
        {
            this._operationProgressBar.Foreground = accentBrush;
            this._operationProgressBar.Background = bgInnerBrush;
        }

        if (this._passwordLoginPanel is not null)
        {
            this._passwordLoginPanel.Background = bgInnerBrush;
            this._passwordLoginPanel.BorderBrush = borderBrush;
        }

        if (this._passwordUsernameLabel is not null)
        {
            this._passwordUsernameLabel.Foreground = textMutedBrush;
        }

        if (this._passwordSecretLabel is not null)
        {
            this._passwordSecretLabel.Foreground = textMutedBrush;
        }

        if (this._passwordUsernameBox is not null)
        {
            this._passwordUsernameBox.Background = bgWindowBrush;
            this._passwordUsernameBox.BorderBrush = borderBrush;
            this._passwordUsernameBox.Foreground = textPrimaryBrush;
        }

        if (this._passwordSecretBox is not null)
        {
            this._passwordSecretBox.Background = bgWindowBrush;
            this._passwordSecretBox.BorderBrush = borderBrush;
            this._passwordSecretBox.Foreground = textPrimaryBrush;
        }

        if (this._passwordRememberCheckBox is not null)
        {
            this._passwordRememberCheckBox.Foreground = textPrimaryBrush;
        }

        if (this._primaryCtaButton is not null)
        {
            this._primaryCtaButton.Background = accentBrush;
            this._primaryCtaButton.Foreground = accentInkBrush;
        }
    }

    private void RenderLanguageToggle()
    {
        var goldBrush = new SolidColorBrush(LauncherThemeColors.ToColor(this._palette.Accent));
        var darkInkBrush = new SolidColorBrush(LauncherThemeColors.ToColor(this._palette.AccentInk));
        var mutedBrush = new SolidColorBrush(LauncherThemeColors.ToColor(this._palette.TextMuted));
        var transparentBrush = new SolidColorBrush(Colors.Transparent);

        if (this._langEnButton is not null)
        {
            var isEn = this._language == LauncherLanguage.English;
            this._langEnButton.Background = isEn ? goldBrush : transparentBrush;
            this._langEnButton.Foreground = isEn ? darkInkBrush : mutedBrush;
        }

        if (this._langViButton is not null)
        {
            var isVi = this._language == LauncherLanguage.Vietnamese;
            this._langViButton.Background = isVi ? goldBrush : transparentBrush;
            this._langViButton.Foreground = isVi ? darkInkBrush : mutedBrush;
        }
    }

    private void RenderSelectedServer()
    {
        var server = this._selectedServer;
        if (server is null)
        {
            if (this._heroHeadlineText is not null)
            {
                this._heroHeadlineText.Text = LauncherLocalization.Get("HeroHeadlineDefault", this._language);
            }

            if (this._heroStatusLabel is not null)
            {
                this._heroStatusLabel.Text = LauncherLocalization.Get("StatusUnknown", this._language);
            }

            if (this._heroStatusDot is not null)
            {
                this._heroStatusDot.Fill = new SolidColorBrush(LauncherThemeColors.StatusChecking);
            }

            if (this._resumeSeasonButton is not null)
            {
                this._resumeSeasonButton.IsVisible = false;
            }

            if (this._selectedServerTitleText is not null)
            {
                this._selectedServerTitleText.Text = LauncherLocalization.Get("SelectedServerEmpty", this._language);
            }

            if (this._selectedServerMetaText is not null)
            {
                this._selectedServerMetaText.Text = $"v{this._installedVersion}";
            }

            if (this._selectedServerTaglineText is not null)
            {
                this._selectedServerTaglineText.IsVisible = false;
            }

            if (this._serverMonogramText is not null)
            {
                this._serverMonogramText.Text = "HN";
            }

            this.DisposeActiveLogoBitmap();

            if (this._noticePreviewTitleText is not null)
            {
                this._noticePreviewTitleText.Text = LauncherLocalization.Get("NoNewsTitle", this._language);
            }

            if (this._noticePreviewSummaryText is not null)
            {
                this._noticePreviewSummaryText.Text = LauncherLocalization.Get(
                    this.GetPrimaryCtaAction() == PrimaryCtaAction.DownloadClient ? "NoNewsSummaryNotReady" : "NoNewsSummary",
                    this._language);
            }

            return;
        }

        var selectedSeason = ServerCatalog.ResolveSelectedSeasonOption(server);
        if (this._heroHeadlineText is not null)
        {
            this._heroHeadlineText.Text = server.Name;
        }

        var (statusText, statusColor) = server.Status.ToLowerInvariant() switch
        {
            "online" => (LauncherLocalization.Get("StatusOnline", this._language), LauncherThemeColors.StatusOnline),
            "offline" => (LauncherLocalization.Get("StatusOffline", this._language), LauncherThemeColors.StatusOffline),
            "checking" => (LauncherLocalization.Get("StatusChecking", this._language), LauncherThemeColors.StatusChecking),
            _ => (LauncherLocalization.Get("StatusUnknown", this._language), LauncherThemeColors.StatusChecking),
        };

        if (this._heroStatusLabel is not null)
        {
            this._heroStatusLabel.Text = statusText;
        }

        if (this._heroStatusDot is not null)
        {
            this._heroStatusDot.Fill = new SolidColorBrush(statusColor);
        }

        if (this._resumeSeasonButton is not null)
        {
            this._resumeSeasonButton.IsVisible = true;
            this._resumeSeasonButton.Content = $"{LauncherLocalization.Get("ResumePrefix", this._language)} {selectedSeason.Label}";
        }

        if (this._selectedServerTitleText is not null)
        {
            this._selectedServerTitleText.Text = server.Name;
        }

        if (this._selectedServerMetaText is not null)
        {
            var pingStr = server.LastPingMs.HasValue
                ? LauncherLocalization.Get("PingMs", this._language, server.LastPingMs.Value)
                : LauncherLocalization.Get("PingUnavailable", this._language);
            var displayVer = ServerCatalog.NormalizeVersionString(server.ServerVersion) ?? this._installedVersion;
            var verStr = $"v{displayVer}";
            this._selectedServerMetaText.Text = $"{server.Host}:{selectedSeason.Port}  •  {verStr}  •  {pingStr}";
        }

        if (this._selectedServerTaglineText is not null)
        {
            this._selectedServerTaglineText.IsVisible = !string.IsNullOrWhiteSpace(server.Tagline);
            this._selectedServerTaglineText.Text = server.Tagline ?? string.Empty;
        }

        if (this._serverMonogramText is not null)
        {
            var trimmed = server.Name.Trim();
            this._serverMonogramText.Text = trimmed.Length >= 2
                ? trimmed[..2].ToUpperInvariant()
                : (trimmed.Length == 1 ? trimmed.ToUpperInvariant() : "HN");
        }

        if (server.Notices.Count > 0)
        {
            var first = server.Notices[0];
            if (this._noticePreviewTitleText is not null)
            {
                this._noticePreviewTitleText.Text = first.Title;
            }

            if (this._noticePreviewSummaryText is not null)
            {
                this._noticePreviewSummaryText.Text = first.Summary ?? first.PublishedAt ?? string.Empty;
            }
        }
        else
        {
            if (this._noticePreviewTitleText is not null)
            {
                this._noticePreviewTitleText.Text = LauncherLocalization.Get("NoNewsTitle", this._language);
            }

            if (this._noticePreviewSummaryText is not null)
            {
                this._noticePreviewSummaryText.Text = LauncherLocalization.Get(
                    this.GetPrimaryCtaAction() == PrimaryCtaAction.DownloadClient ? "NoNewsSummaryNotReady" : "NoNewsSummary",
                    this._language);
            }
        }
    }

    private void RenderServerCards()
    {
        if (this._serverListPanel is null)
        {
            return;
        }

        this._serverListPanel.Children.Clear();
        var selectedKey = this._selectedServer?.GetStableKey();

        foreach (var server in this._servers)
        {
            var isSelected = string.Equals(server.GetStableKey(), selectedKey, StringComparison.OrdinalIgnoreCase);
            var dotColor = server.Status.ToLowerInvariant() switch
            {
                "online" => LauncherThemeColors.StatusOnline,
                "offline" => LauncherThemeColors.StatusOffline,
                _ => LauncherThemeColors.StatusChecking,
            };

            var row = new Grid
            {
                ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,Auto"),
                ColumnSpacing = 10,
            };

            row.Children.Add(new Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = new SolidColorBrush(dotColor),
                VerticalAlignment = VerticalAlignment.Center,
            });

            var center = new StackPanel { Spacing = 1 };
            center.Children.Add(new TextBlock
            {
                Text = server.Name,
                FontWeight = FontWeight.SemiBold,
                FontSize = 13,
                Foreground = new SolidColorBrush(LauncherThemeColors.ToColor(this._palette.TextPrimary)),
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            center.Children.Add(new TextBlock
            {
                Text = $"{server.Host}:{server.Port}",
                FontSize = 11,
                Foreground = new SolidColorBrush(LauncherThemeColors.ToColor(this._palette.TextMuted)),
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            Grid.SetColumn(center, 1);
            row.Children.Add(center);

            var pingLabel = server.LastPingMs.HasValue
                ? LauncherLocalization.Get("PingMs", this._language, server.LastPingMs.Value)
                : string.Empty;
            var right = new TextBlock
            {
                Text = pingLabel,
                FontSize = 11,
                Foreground = new SolidColorBrush(LauncherThemeColors.ToColor(isSelected ? this._palette.AccentOnPanel : this._palette.TextMuted)),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(right, 2);
            row.Children.Add(right);

            var cardButton = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = new SolidColorBrush(LauncherThemeColors.ToColor(isSelected ? this._palette.BgChipSelected : this._palette.BgInner)),
                BorderBrush = new SolidColorBrush(LauncherThemeColors.ToColor(isSelected ? this._palette.AccentOnPanel : this._palette.BorderMuted)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(12, 9),
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
                Content = row,
            };
            cardButton.Click += (_, _) =>
            {
                this._selectedServer = server;
                this._lastErrorOrInfo = null;
                this._settings.SelectedServerKey = server.GetStableKey();
                this.LoadSavedCredentialsForSelectedServer();
                this.TrySave("settings", this.SaveSettings);
                this.RenderAllUi();
                if (this._isClosed)
                {
                    return;
                }

                this.RunUiTask(() => this.RefreshServerAsync(server, this._lifecycleCts.Token));
            };

            this._serverListPanel.Children.Add(cardButton);
        }
    }

    private void RenderSeasonChips()
    {
        if (this._seasonChipsGrid is null)
        {
            return;
        }

        this._seasonChipsGrid.Children.Clear();
        var server = this._selectedServer;
        var seasons = server is not null
            ? (server.Seasons is { Count: > 0 } ? server.Seasons : ServerCatalog.BuildOfflineFallbackSeasons(server.Port, server.SelectedSeason, server.Status))
            : ServerCatalog.BuildOfflineFallbackSeasons(44406, "s6", "unknown");

        this._seasonChipsGrid.Columns = seasons.Count switch
        {
            <= 1 => 1,
            3 => 3,
            _ => 2,
        };
        var activeKey = server is not null ? UriSchemeRegistrar.NormalizeSeason(server.SelectedSeason) : "s6";

        foreach (var season in seasons)
        {
            var key = UriSchemeRegistrar.NormalizeSeason(season.Key);
            var selected = string.Equals(key, activeKey, StringComparison.OrdinalIgnoreCase);
            var label = !string.IsNullOrWhiteSpace(season.Label)
                ? season.Label.Trim()
                : key switch
                {
                    "s9" => LauncherLocalization.Get("SeasonS9", this._language),
                    "arena" => LauncherLocalization.Get("SeasonArena", this._language),
                    "classic" => LauncherLocalization.Get("SeasonClassic", this._language),
                    _ => LauncherLocalization.Get("SeasonS6", this._language),
                };
            var chip = new Button
            {
                Content = label,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Padding = new Thickness(6, 7),
                FontSize = 11.5,
                FontWeight = selected ? FontWeight.Bold : FontWeight.SemiBold,
                Background = new SolidColorBrush(LauncherThemeColors.ToColor(selected ? this._palette.BgChipSelected : this._palette.BgInner)),
                Foreground = new SolidColorBrush(LauncherThemeColors.ToColor(selected ? this._palette.AccentOnPanel : this._palette.TextPrimary)),
                BorderBrush = new SolidColorBrush(LauncherThemeColors.ToColor(selected ? this._palette.AccentOnPanel : this._palette.BorderMuted)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            };
            chip.Click += (_, _) => this.SelectSeason(key);
            this._seasonChipsGrid.Children.Add(chip);
        }
    }

    private void RenderPrimaryActions()
    {
        var cta = this.GetPrimaryCtaAction();
        if (this._primaryCtaButton is not null)
        {
            this._primaryCtaButton.Content = cta switch
            {
                PrimaryCtaAction.UpdateAndPlay => LauncherLocalization.Get("CtaUpdateAndPlay", this._language),
                PrimaryCtaAction.Updating => LauncherLocalization.Get("CtaUpdating", this._language),
                PrimaryCtaAction.CheckConnection => LauncherLocalization.Get("CtaCheckAgain", this._language),
                PrimaryCtaAction.DownloadClient => LauncherLocalization.Get("CtaDownloadClient", this._language),
                _ => LauncherLocalization.Get("CtaPlay", this._language),
            };
            this._primaryCtaButton.IsEnabled = !this._isBusy && (this._selectedServer is not null || cta == PrimaryCtaAction.DownloadClient);
        }

        if (this._statusFeedbackText is not null)
        {
            string statusMessage;
            if (!string.IsNullOrWhiteSpace(this._lastErrorOrInfo))
            {
                statusMessage = this._lastErrorOrInfo;
            }
            else if (this._selectedServer is { Status: "offline" })
            {
                statusMessage = LauncherFailureMessages.ServerOffline(this._language);
            }
            else if (this._selectedServer is not null && cta == PrimaryCtaAction.UpdateAndPlay)
            {
                var reqVer = this._selectedServer.MinClientVersion ?? LauncherLocalization.Get("LatestVersionLabel", this._language);
                statusMessage = LauncherLocalization.Get("StatusUpdateRequired", this._language, reqVer);
            }
            else if (!this._localFilesHealthy)
            {
                statusMessage = LauncherLocalization.Get("StatusIntegrityAlert", this._language);
            }
            else
            {
                statusMessage = this._unsaved.Count > 0 ? string.Empty : $"v{this._installedVersion}";
            }

            if (this._unsaved.Count > 0)
            {
                var notSaved = LauncherLocalization.Get("ErrorSaveFailed", this._language);
                statusMessage = $"{statusMessage} {notSaved}".Trim();
            }

            this._statusFeedbackText.Text = statusMessage;
            ToolTip.SetTip(this._statusFeedbackText, statusMessage);
        }

        if (this._webSignInButton is not null)
        {
            var hasWebsite = !string.IsNullOrWhiteSpace(ServerCatalog.NormalizeWebsiteOrigin(this._selectedServer?.WebsiteUrl));
            this._webSignInButton.IsEnabled = hasWebsite;
            this._webSignInButton.Content = !string.IsNullOrWhiteSpace(this._selectedServer?.LastUsername)
                ? LauncherLocalization.Get("SecondarySignedInAs", this._language, this._selectedServer.LastUsername)
                : LauncherLocalization.Get("SecondaryWebSignIn", this._language);
        }

        if (this._playOnWebButton is not null)
        {
            this._playOnWebButton.IsEnabled = !string.IsNullOrWhiteSpace(ServerCatalog.NormalizeWebsiteOrigin(this._selectedServer?.WebsiteUrl));
            this._playOnWebButton.Content = LauncherLocalization.Get("SecondaryPlayOnWeb", this._language);
        }

        if (this._playOnPhoneButton is not null)
        {
            this._playOnPhoneButton.IsVisible = this._selectedServer is { PhonePlay.Count: > 0, Status: not "offline" };
            this._playOnPhoneButton.Content = LauncherLocalization.Get("PlayOnPhone", this._language);
        }

        this.RenderPasswordSignInSection();
    }

    private void AdjustHeightForPasswordPanel()
    {
        if (this._passwordPanelOpen)
        {
            this.MinHeight = Math.Max(this.MinHeight, 730);
            if (this.Height < 760)
            {
                this.Height = 760;
            }
        }
        else
        {
            this.MinHeight = 570;
            if (this.Height > 630)
            {
                this.Height = 630;
            }
        }
    }

    private void RenderPasswordSignInSection()
    {
        if (this._usePasswordToggleButton is not null)
        {
            this._usePasswordToggleButton.IsEnabled = this._selectedServer is not null && !this._isBusy && !this._isSigningInWithPassword;
            this._usePasswordToggleButton.Content = LauncherLocalization.Get(
                this._passwordPanelOpen ? "HidePasswordLogin" : "UsePasswordInstead",
                this._language);
        }

        if (this._passwordLoginPanel is not null)
        {
            this._passwordLoginPanel.IsVisible = this._passwordPanelOpen;
        }

        if (this._passwordUsernameLabel is not null)
        {
            this._passwordUsernameLabel.Text = LauncherLocalization.Get("SupportAccountUser", this._language);
        }

        if (this._passwordSecretLabel is not null)
        {
            this._passwordSecretLabel.Text = LauncherLocalization.Get("SupportAccountPassword", this._language);
        }

        if (this._passwordRememberCheckBox is not null)
        {
            this._passwordRememberCheckBox.Content = LauncherLocalization.Get("SupportRememberCreds", this._language);
        }

        if (this._showPasswordButton is not null)
        {
            this._showPasswordButton.Content = LauncherLocalization.Get(
                this._passwordVisible ? "HidePassword" : "ShowPassword",
                this._language);
        }

        if (this._passwordSignInPlayButton is not null)
        {
            this._passwordSignInPlayButton.Content = LauncherLocalization.Get("SignInAndPlay", this._language);
            this._passwordSignInPlayButton.IsEnabled = !this._isBusy && !this._isSigningInWithPassword && this._selectedServer is not null;
        }
    }

    private void LoadSavedCredentialsForSelectedServer()
    {
        if (this._passwordUsernameBox is null || this._passwordSecretBox is null)
        {
            return;
        }

        // What was typed or filled in for another server must not stay in the boxes.
        this._passwordUsernameBox.Text = string.Empty;
        this._passwordSecretBox.Text = string.Empty;
        if (this._passwordRememberCheckBox is not null)
        {
            this._passwordRememberCheckBox.IsChecked = false;
        }

        if (this._selectedServer is null)
        {
            return;
        }

        try
        {
            var saved = this._credentialStore.TryLoad(this._selectedServer.GetCredentialKey()) ?? this.TakeMovedLogin(this._selectedServer);
            if (saved is { } pair && !string.IsNullOrEmpty(pair.Username))
            {
                this._passwordUsernameBox.Text = pair.Username;
                this._passwordSecretBox.Text = pair.Password ?? string.Empty;
                if (this._passwordRememberCheckBox is not null)
                {
                    this._passwordRememberCheckBox.IsChecked = true;
                }
            }
        }
        catch (Exception)
        {
            // Keychain read failure must never break server selection.
        }
    }

    // 1.0.9 and older launchers saved the login under the id which the server gave itself.
    private (string Username, string Password)? TakeMovedLogin(SavedServerEntry server)
    {
        if (!this._movedLogins.TryGetValue(server, out var keys)
            || !string.Equals(keys.NewKey, server.GetCredentialKey(), StringComparison.Ordinal)
            || this._credentialStore.TryLoad(keys.OldKey) is not { } login)
        {
            return null;
        }

        if (this._credentialStore.Save(keys.NewKey, login.Username, login.Password))
        {
            this._credentialStore.Delete(keys.OldKey);
        }

        return login;
    }

    internal async Task SignInWithPasswordAndPlayAsync()
    {
        if (this._isBusy || this._isSigningInWithPassword || this._isClosed || this._selectedServer is not { } server)
        {
            return;
        }

        var normalizedOrigin = ServerCatalog.NormalizeWebsiteOrigin(server.WebsiteUrl);
        if (string.IsNullOrWhiteSpace(normalizedOrigin))
        {
            this._lastErrorOrInfo = LauncherLocalization.Get("PasswordLoginNoWebsite", this._language);
            this.RenderPrimaryActions();
            return;
        }

        var loginName = this._passwordUsernameBox?.Text?.Trim() ?? string.Empty;
        var password = this._passwordSecretBox?.Text ?? string.Empty;
        if (string.IsNullOrEmpty(loginName) || string.IsNullOrEmpty(password))
        {
            if (string.IsNullOrEmpty(loginName))
            {
                this._passwordUsernameBox?.Focus();
            }
            else
            {
                this._passwordSecretBox?.Focus();
            }

            this._lastErrorOrInfo = LauncherLocalization.Get("PasswordLoginMissingFields", this._language);
            this.RenderPrimaryActions();
            return;
        }

        try
        {
            if (this._passwordRememberCheckBox?.IsChecked == true)
            {
                this._credentialStore.Save(server.GetCredentialKey(), loginName, password);
            }
            else
            {
                this._credentialStore.Delete(server.GetCredentialKey());
            }
        }
        catch (Exception)
        {
            // Keychain errors should not block sign-in.
        }

        var ct = this._lifecycleCts.Token;
        this._isSigningInWithPassword = true;
        this.RenderPrimaryActions();

        try
        {
            var baseUri = new Uri(normalizedOrigin.TrimEnd('/') + "/");
            var (ok, ticketUser, ticket, errorMsg) = await PasswordLoginHelper.RequestDesktopTicketWithPasswordAsync(
                this._httpClient,
                baseUri,
                loginName,
                password,
                string.IsNullOrWhiteSpace(server.ServerId) ? "default" : server.ServerId,
                UriSchemeRegistrar.NormalizeSeason(server.SelectedSeason),
                this._language,
                ct).ConfigureAwait(true);

            if (this._isClosed || ct.IsCancellationRequested || !ReferenceEquals(this._selectedServer, server))
            {
                return;
            }

            if (!ok || string.IsNullOrWhiteSpace(ticket))
            {
                this._lastErrorOrInfo = errorMsg ?? LauncherLocalization.Get("PasswordLoginWebsiteUnavailable", this._language);
                return;
            }

            var resolvedUser = string.IsNullOrWhiteSpace(ticketUser) ? loginName : ticketUser;
            var redeemed = await ServerCatalog.RedeemDesktopTicketAsync(
                server,
                resolvedUser,
                ticket,
                this._httpClient,
                ct).ConfigureAwait(true);

            if (this._isClosed || ct.IsCancellationRequested || !ReferenceEquals(this._selectedServer, server))
            {
                return;
            }

            if (redeemed is not { } tokenPair || string.IsNullOrWhiteSpace(tokenPair.Ticket))
            {
                this._lastErrorOrInfo = LauncherLocalization.Get("PasswordLoginWebsiteUnavailable", this._language);
                return;
            }

            server.LastUsername = tokenPair.Username;
            server.PendingTicket = tokenPair.Ticket;
            this._lastErrorOrInfo = null;
            this.PersistCatalog();
            this.RenderAllUi();
            this.TryLaunchSelectedServer();
        }
        finally
        {
            this._isSigningInWithPassword = false;
            if (!this._isClosed)
            {
                this.RenderPrimaryActions();
            }
        }
    }

    private void PersistCatalog()
    {
        this.TrySave("servers", () => ServerCatalog.Save(this._servers, ServerCatalog.GetCatalogFilePath(this._userDataDir)));
        this.TrySave("settings", this.SaveSettings);
    }

    private void SaveSettings() => ClientSettings.Save(this._settings, ClientSettings.GetDefaultFilePath(this._userDataDir));

    /// <summary>Saves a file of the player. If that fails, the launcher goes on and says so.</summary>
    private void TrySave(string file, Action save)
    {
        try
        {
            save();
            this._unsaved.Remove(file);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            this._unsaved.Add(file);
        }
    }

    private async Task RefreshAllAsync(CancellationToken cancellationToken)
    {
        var activeRoot = this.ResolveActiveClientRoot();
        var pakCheck = await PakRepairAndUpdater.VerifyLocalFilesAsync(
                activeRoot,
                forceFullHash: false,
                cancellationToken: cancellationToken,
                userDataDirectory: this._userDataDir)
            .ConfigureAwait(true);
        if (this._isClosed || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var hasGameBinary = this.ResolveActiveGameExecutable() is not null;
        this._localFilesHealthy = pakCheck.IsValid && hasGameBinary;
        if (!pakCheck.IsValid)
        {
            this._lastErrorOrInfo = this.LocalizePakVerificationError(pakCheck);
        }

        var snapshot = this._servers.ToList();
        if (snapshot.Count > 0)
        {
            await Task.WhenAll(snapshot.Select(s => this.RefreshServerAsync(s, cancellationToken))).ConfigureAwait(true);
        }

        if (!this._isClosed && !cancellationToken.IsCancellationRequested)
        {
            this.RenderAllUi();
        }
    }

    private async Task RefreshServerAsync(SavedServerEntry server, CancellationToken cancellationToken)
    {
        var generation = ReferenceEquals(server, this._selectedServer)
            ? ++this._serverRefreshGeneration
            : this._serverRefreshGeneration;

        await ServerCatalog.RefreshLauncherInfoAsync(server, this._httpClient, cancellationToken).ConfigureAwait(true);
        if (this._isClosed || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        this.PersistCatalog();
        if (ReferenceEquals(server, this._selectedServer) && generation == this._serverRefreshGeneration)
        {
            if (string.Equals(server.Status, "online", StringComparison.OrdinalIgnoreCase) && this._localFilesHealthy)
            {
                this._lastErrorOrInfo = null;
            }

            await this.LoadServerLogoAsync(server, cancellationToken).ConfigureAwait(true);
            if (this._isClosed || cancellationToken.IsCancellationRequested || generation != this._serverRefreshGeneration)
            {
                return;
            }
        }

        this.RenderAllUi();
    }

    private async Task RefreshAndRedeemJoinAsync(
        SavedServerEntry server,
        string loginName,
        string webTicket,
        CancellationToken cancellationToken)
    {
        var generation = ++this._serverRefreshGeneration;
        await ServerCatalog.RefreshLauncherInfoAsync(server, this._httpClient, cancellationToken).ConfigureAwait(true);
        if (this._isClosed || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var redeemed = await ServerCatalog.RedeemDesktopTicketAsync(server, loginName, webTicket, this._httpClient, cancellationToken)
            .ConfigureAwait(true);
        if (this._isClosed || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        if (redeemed is { } tokenPair)
        {
            server.LastUsername = tokenPair.Username;
            server.PendingTicket = tokenPair.Ticket;
            this._lastErrorOrInfo = null;
        }
        else if (string.Equals(server.PendingTicket, webTicket, StringComparison.Ordinal))
        {
            server.PendingTicket = null;
            this._lastErrorOrInfo = LauncherFailureMessages.SignInRefused(this._language);
        }

        this.PersistCatalog();
        if (ReferenceEquals(server, this._selectedServer) && generation == this._serverRefreshGeneration)
        {
            await this.LoadServerLogoAsync(server, cancellationToken).ConfigureAwait(true);
            if (this._isClosed || cancellationToken.IsCancellationRequested || generation != this._serverRefreshGeneration)
            {
                return;
            }
        }

        this.RenderAllUi();
    }

    private void DisposeActiveLogoBitmap()
    {
        if (this._serverLogoImage is not null)
        {
            this._serverLogoImage.Source = null;
            this._serverLogoImage.IsVisible = false;
        }

        var previous = this._activeLogoBitmap;
        this._activeLogoBitmap = null;
        previous?.Dispose();
    }

    private async Task LoadServerLogoAsync(SavedServerEntry server, CancellationToken cancellationToken)
    {
        if (this._isClosed || cancellationToken.IsCancellationRequested || this._serverLogoImage is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(server.LogoUrl))
        {
            if (ReferenceEquals(server, this._selectedServer))
            {
                this.DisposeActiveLogoBitmap();
            }

            return;
        }

        var cacheKey = $"{server.GetStableKey()}_{server.LogoHash ?? "default"}";
        var bytes = await ServerLogoLoader.FetchValidatedLogoAsync(
            server.LogoUrl,
            cacheKey,
            this._httpClient,
            System.IO.Path.Combine(this._userDataDir, "logo-cache"),
            cancellationToken).ConfigureAwait(true);

        if (this._isClosed || cancellationToken.IsCancellationRequested || !ReferenceEquals(server, this._selectedServer))
        {
            return;
        }

        if (bytes is null)
        {
            this.DisposeActiveLogoBitmap();
            return;
        }

        try
        {
            using var ms = new MemoryStream(bytes);
            var nextBitmap = new Bitmap(ms);
            var previous = this._activeLogoBitmap;
            this._activeLogoBitmap = nextBitmap;
            this._serverLogoImage.Source = nextBitmap;
            this._serverLogoImage.IsVisible = true;
            previous?.Dispose();
        }
        catch (Exception)
        {
            this.DisposeActiveLogoBitmap();
        }
    }

    private async Task ExecutePrimaryCtaAsync()
    {
        if (this._isBusy || this._isClosed)
        {
            return;
        }

        var ct = this._lifecycleCts.Token;
        var cta = this.GetPrimaryCtaAction();
        switch (cta)
        {
            case PrimaryCtaAction.CheckConnection:
                if (this._selectedServer is not null)
                {
                    await this.RefreshServerAsync(this._selectedServer, ct).ConfigureAwait(true);
                }

                break;

            case PrimaryCtaAction.UpdateAndPlay:
                if (OperatingSystem.IsMacOS() && MacGpuSupport.Check(this.MacGpuProbeForTests) == MacGpuCheckResult.TooOld)
                {
                    this._lastErrorOrInfo = LauncherLocalization.Get("ErrorMacGpuTooOld", this._language);
                    this.RenderAllUi();
                    return;
                }

                if (await this.ApplyAvailableUpdateAsync(ct).ConfigureAwait(true) && !this._isClosed && !ct.IsCancellationRequested)
                {
                    this.TryLaunchSelectedServer();
                }

                break;

            case PrimaryCtaAction.DownloadClient:
                if (OperatingSystem.IsMacOS() && MacGpuSupport.Check(this.MacGpuProbeForTests) == MacGpuCheckResult.TooOld)
                {
                    this._lastErrorOrInfo = LauncherLocalization.Get("ErrorMacGpuTooOld", this._language);
                    this.RenderAllUi();
                    return;
                }

                if (this._selectedServer?.SupportLinks?.DownloadUrl is { } dl)
                {
                    _ = ExternalBrowserOpener.TryOpen(dl);
                }
                else
                {
                    await this.RepairLocalFilesAsync(ct).ConfigureAwait(true);
                }

                break;

            default:
                this.TryLaunchSelectedServer();
                break;
        }
    }

    private async Task<bool> ApplyAvailableUpdateAsync(CancellationToken cancellationToken)
    {
        var selected = this._selectedServer;
        var manifestUrl = ClientHostUpdater.BuildManifestUrl(selected);
        if (manifestUrl is null)
        {
            return await this.RepairLocalFilesAsync(cancellationToken).ConfigureAwait(true);
        }

        this._isBusy = true;
        this.SetProgress(0.05, LauncherLocalization.Get("ProgressDownloading", this._language, 5));
        this.RenderPrimaryActions();

        try
        {
            Directory.CreateDirectory(this._updateRoot);
            var plan = await ClientHostUpdater.FetchAndPlanAsync(
                this._updateRoot,
                manifestUrl,
                this._httpClient,
                cancellationToken: cancellationToken,
                server: selected,
                pinDirectory: this._userDataDir)
                .ConfigureAwait(true);
            if (this._isClosed || cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            if (plan.FilesToUpdate.Count == 0)
            {
                this._installedVersion = this.ReadActiveInstalledVersion();
                this._localFilesHealthy = this.ResolveActiveGameExecutable() is not null;
                if (this._localFilesHealthy && selected is not null && !this._isClosed && !cancellationToken.IsCancellationRequested)
                {
                    await this.RefreshServerAsync(selected, cancellationToken).ConfigureAwait(true);
                }

                return this._localFilesHealthy;
            }

            var sizeMb = $"{Math.Max(0.1, plan.TotalDownloadBytes / (1024.0 * 1024.0)):F1} MB";
            var confirmDialog = new UpdateConfirmWindow(plan.TargetVersion, sizeMb, this._language, this._palette);
            var confirmed = await confirmDialog.ShowDialog<bool>(this).ConfigureAwait(true);
            if (!confirmed || this._isClosed || cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            var ok = await ClientHostUpdater.ApplyAndResealAsync(
                this._updateRoot,
                plan,
                this._httpClient,
                frac => Dispatcher.UIThread.Post(() =>
                {
                    if (!this._isClosed)
                    {
                        this.SetProgress(frac, LauncherLocalization.Get("ProgressDownloading", this._language, (int)Math.Round(frac * 100)));
                    }
                }),
                cancellationToken,
                this._clientRoot).ConfigureAwait(true);
            if (this._isClosed || cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            this._installedVersion = this.ReadActiveInstalledVersion();
            this._localFilesHealthy = ok && this.ResolveActiveGameExecutable() is not null;
            if (ok && selected is not null && !this._isClosed && !cancellationToken.IsCancellationRequested)
            {
                this._lastErrorOrInfo = null;
                await this.RefreshServerAsync(selected, cancellationToken).ConfigureAwait(true);
            }

            return this._localFilesHealthy;
        }
        catch (Exception exception)
        {
            if (!this._isClosed)
            {
                this._lastErrorOrInfo = LauncherFailureMessages.FormatException(exception, this._language);
            }

            return false;
        }
        finally
        {
            this._isBusy = false;
            if (!this._isClosed)
            {
                this.HideProgress();
                this.RenderAllUi();
            }
        }
    }

    private async Task<bool> RepairLocalFilesAsync(CancellationToken cancellationToken)
    {
        var selected = this._selectedServer;
        this._isBusy = true;
        this.SetProgress(0.35, LauncherLocalization.Get("ProgressVerifying", this._language, 35));
        this.RenderPrimaryActions();

        try
        {
            var activeRoot = this.ResolveActiveClientRoot();
            var result = await PakRepairAndUpdater.VerifyLocalFilesAsync(
                    activeRoot,
                    forceFullHash: true,
                    cancellationToken: cancellationToken,
                    userDataDirectory: this._userDataDir)
                .ConfigureAwait(true);
            if (this._isClosed || cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            this._installedVersion = this.ReadActiveInstalledVersion();
            var hasGame = this.ResolveActiveGameExecutable() is not null;
            this._localFilesHealthy = result.IsValid && hasGame;
            this._lastErrorOrInfo = this._localFilesHealthy
                ? LauncherLocalization.Get("ProgressRepairComplete", this._language, result.CheckedFileCount)
                : (!result.IsValid ? this.LocalizePakVerificationError(result) : LauncherLocalization.Get("ErrorGameMissing", this._language));
            if (this._localFilesHealthy && selected is not null && !this._isClosed && !cancellationToken.IsCancellationRequested)
            {
                await this.RefreshServerAsync(selected, cancellationToken).ConfigureAwait(true);
            }

            return this._localFilesHealthy;
        }
        catch (Exception exception)
        {
            if (!this._isClosed)
            {
                this._lastErrorOrInfo = LauncherFailureMessages.FormatException(exception, this._language);
            }

            return false;
        }
        finally
        {
            this._isBusy = false;
            if (!this._isClosed)
            {
                this.HideProgress();
                this.RenderAllUi();
            }
        }
    }

    private async Task OpenOptionsAsync()
    {
        if (this._isClosed)
        {
            return;
        }

        var dialog = new SettingsWindow(this.ResolveActiveClientRoot(), this._language, this._settings, this._userDataDir, this._palette);
        _ = await dialog.ShowDialog<bool>(this).ConfigureAwait(true);
    }

    private async Task OpenSupportAsync()
    {
        if (this._isClosed)
        {
            return;
        }

        var activeRoot = this.ResolveActiveClientRoot();
        var dialog = new SupportWindow(
            activeRoot,
            this._language,
            this._selectedServer,
            this._servers,
            this._credentialStore,
            async () =>
            {
                if (this._isClosed)
                {
                    return (false, string.Empty);
                }

                var ok = await this.RepairLocalFilesAsync(this._lifecycleCts.Token).ConfigureAwait(true);
                return (ok, this._lastErrorOrInfo ?? string.Empty);
            },
            () => ProblemReporter.CreateReportArchive(
                activeRoot,
                this._userDataDir,
                this._servers,
                this._selectedServer?.SelectedSeason),
            this._palette);
        await dialog.ShowDialog(this).ConfigureAwait(true);
    }

    private async Task OpenNewsModalAsync()
    {
        if (this._isClosed || this._selectedServer is null)
        {
            return;
        }

        var modal = new NewsModalWindow(this._selectedServer, this._language, this._palette);
        await modal.ShowDialog(this).ConfigureAwait(true);
    }

    private async Task OpenPhoneWindowAsync()
    {
        if (!this._isClosed && this._selectedServer is { PhonePlay.Count: > 0 } server)
        {
            await new PhoneWindow(server, this._language, this._palette).ShowDialog(this).ConfigureAwait(true);
        }
    }

    private async Task PromptAddServerAsync()
    {
        if (this._isClosed)
        {
            return;
        }

        var ct = this._lifecycleCts.Token;
        var dialog = new ServerInputWindow(this._language, this._palette);
        var added = await dialog.ShowDialog<SavedServerEntry?>(this).ConfigureAwait(true);
        if (added is null || this._isClosed || ct.IsCancellationRequested)
        {
            return;
        }

        var upserted = ServerCatalog.UpsertServer(
            this._servers,
            added.Host,
            added.Port,
            added.Name,
            added.SelectedSeason,
            added.WebsiteUrl,
            added.ServerId);
        this._selectedServer = upserted;
        this._settings.SelectedServerKey = upserted.GetStableKey();
        this.LoadSavedCredentialsForSelectedServer();
        this.PersistCatalog();
        this.RenderAllUi();
        await this.RefreshServerAsync(upserted, ct).ConfigureAwait(true);
    }

    private async Task ScanLanAsync(CancellationToken cancellationToken)
    {
        this.SetProgress(0.3, LauncherLocalization.Get("StatusChecking", this._language));
        try
        {
            var found = await LanServerDiscovery.DiscoverAsync(cancellationToken: cancellationToken).ConfigureAwait(true);
            if (this._isClosed || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            foreach (var item in found)
            {
                var merged = ServerCatalog.UpsertServer(this._servers, item.Host, item.Port, item.Name, item.SelectedSeason, item.WebsiteUrl, item.ServerId);
                merged.Status = "online";
                this._selectedServer ??= merged;
            }

            this._lastErrorOrInfo = found.Count == 0
                ? LauncherLocalization.Get("StatusLanScanEmpty", this._language)
                : LauncherLocalization.Get("StatusLanScanFound", this._language, found.Count);
            this.PersistCatalog();
            this.RenderAllUi();
        }
        finally
        {
            if (!this._isClosed)
            {
                this.HideProgress();
            }
        }
    }

    private string ResolveActiveClientRoot() => ClientHostUpdater.ResolveActiveRoot(this._clientRoot, this._updateRoot);

    private string? ResolveActiveGameExecutable() =>
        GameLauncher.LocateGameExecutable(this.ResolveActiveClientRoot()) ?? GameLauncher.LocateGameExecutable(this._clientRoot);

    private string ReadActiveInstalledVersion() => PakRepairAndUpdater.ReadInstalledClientVersion(this.ResolveActiveClientRoot());

    private string LocalizePakVerificationError(PakVerificationResult result)
    {
        var msg = result.ErrorMessage ?? string.Empty;
        if (msg.Contains("unsigned test build", StringComparison.OrdinalIgnoreCase))
        {
            return LauncherLocalization.Get("PakErrorUnsignedBuild", this._language);
        }

        if (msg.Contains("Missing", StringComparison.OrdinalIgnoreCase))
        {
            var files = result.Mismatches.Count > 0 ? string.Join(", ", result.Mismatches) : "Data/hnmo.pak";
            return LauncherLocalization.Get("PakErrorMissingFiles", this._language, files);
        }

        if (msg.Contains("signature", StringComparison.OrdinalIgnoreCase))
        {
            return LauncherLocalization.Get("PakErrorInvalidSignature", this._language);
        }

        if (msg.Contains("manifest", StringComparison.OrdinalIgnoreCase) || msg.Contains("schemaVersion", StringComparison.OrdinalIgnoreCase))
        {
            return LauncherLocalization.Get("PakErrorInvalidManifest", this._language);
        }

        if (msg.Contains("mismatch", StringComparison.OrdinalIgnoreCase))
        {
            return LauncherLocalization.Get("PakErrorMismatch", this._language);
        }

        return !string.IsNullOrWhiteSpace(msg)
            ? msg
            : LauncherLocalization.Get("StatusIntegrityAlert", this._language);
    }

    private void RemoveSelectedServer()
    {
        if (this._selectedServer is null)
        {
            return;
        }

        this._servers.Remove(this._selectedServer);
        this._selectedServer = this._servers.FirstOrDefault();
        this._settings.SelectedServerKey = this._selectedServer?.GetStableKey();
        this.LoadSavedCredentialsForSelectedServer();
        this.PersistCatalog();
        this.RenderAllUi();
    }

    private void SetProgress(double fraction, string statusText)
    {
        if (this._operationProgressBar is not null)
        {
            this._operationProgressBar.IsVisible = true;
            this._operationProgressBar.Value = Math.Clamp(fraction * 100.0, 0.0, 100.0);
        }

        this._lastErrorOrInfo = statusText;
        if (this._statusFeedbackText is not null)
        {
            this._statusFeedbackText.Text = statusText;
            ToolTip.SetTip(this._statusFeedbackText, statusText);
        }
    }

    private void HideProgress()
    {
        if (this._operationProgressBar is not null)
        {
            this._operationProgressBar.IsVisible = false;
            this._operationProgressBar.Value = 0;
        }
    }

    private void RunUiTask(Func<Task> action)
    {
        _ = this.RunUiTaskCoreAsync(action);
    }

    private async Task RunUiTaskCoreAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            if (!this._isClosed)
            {
                this._lastErrorOrInfo = LauncherFailureMessages.FormatException(exception, this._language);
                this.RenderPrimaryActions();
            }
        }
    }
}

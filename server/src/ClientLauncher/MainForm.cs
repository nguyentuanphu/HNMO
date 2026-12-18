// <copyright file="MainForm.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable CA1416
namespace HNMO.ClientLauncher;

using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

/// <summary>
/// The main window of the HNMO desktop launcher.
/// </summary>
public partial class MainForm : Form
{
    private static readonly Color BgDark = Color.FromArgb(18, 22, 31);
    private static readonly Color BgCard = Color.FromArgb(31, 39, 55);
    private static readonly Color BgChipSelected = Color.FromArgb(43, 53, 75);
    private static readonly Color BorderMuted = Color.FromArgb(71, 85, 105);
    private static readonly Color Gold = Color.FromArgb(224, 175, 76);
    private static readonly Color TextLight = Color.FromArgb(229, 231, 235);
    private static readonly Color TextMuted = Color.FromArgb(148, 163, 184);
    private static readonly Color PlayButtonDisabledBackColor = Color.FromArgb(58, 63, 75);
    private static readonly Color PlayButtonDisabledForeColor = Color.FromArgb(203, 213, 225);
    private static readonly Color StatusGreen = Color.FromArgb(74, 222, 128);
    private static readonly Color StatusAmber = Color.FromArgb(251, 191, 36);
    private static readonly Color StatusRed = Color.FromArgb(248, 113, 113);

    private readonly DpapiCredentialStore _credentialStore = new();
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly ServerLogoLoader _logoLoader;
    private readonly bool _ownsLogoLoader;
    private readonly CancellationTokenSource _lifetimeCts = new();
    private readonly List<SavedServerEntry> _servers = new();
    private readonly List<SavedServerEntry> _lanServers = new();
    private readonly HostProfileResult _hostProfile;
    private CancellationTokenSource? _activeLogoCts;
    private SavedServerEntry? _boundLogoServer;
    private string? _boundLogoUrl;
    private int _logoRequestGeneration;
    private string _clientDirectory = HostProfileLoader.LauncherDirectory;
    private string _language = "en";
    private string? _pendingTicketUser;
    private string? _pendingTicket;

    /// <summary>
    /// Initializes a new instance of the <see cref="MainForm"/> class.
    /// </summary>
    /// <param name="joinRequest">Optional <c>hnmo://join?...</c> link from command line.</param>
    public MainForm(JoinRequest? joinRequest = null)
        : this(joinRequest, new ServerLogoLoader(), null, ownsLogoLoader: true, ownsHttpClient: true)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="MainForm"/> class with injected HTTP helpers.
    /// </summary>
    /// <param name="joinRequest">Optional <c>hnmo://join?...</c> link from command line.</param>
    /// <param name="logoLoader">Logo loader instance used for server branding images.</param>
    /// <param name="httpClient">Optional HTTP client used for portal API requests.</param>
    public MainForm(JoinRequest? joinRequest, ServerLogoLoader logoLoader, HttpClient? httpClient = null)
        : this(joinRequest, logoLoader, httpClient, ownsLogoLoader: false, ownsHttpClient: httpClient is null)
    {
    }

    private MainForm(
        JoinRequest? joinRequest,
        ServerLogoLoader logoLoader,
        HttpClient? httpClient,
        bool ownsLogoLoader,
        bool ownsHttpClient)
    {
        ArgumentNullException.ThrowIfNull(logoLoader);
        this._logoLoader = logoLoader;
        this._ownsLogoLoader = ownsLogoLoader;
        this._httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        this._ownsHttpClient = ownsHttpClient;
        this.InitializeComponent();
        this.TryLoadLauncherIcon();
        this._hostProfile = HostProfileLoader.Load();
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

        this.RefreshServerList(selected ?? this._servers.FirstOrDefault());
        this.ApplyLocalization();
    }

    /// <summary>Gets a value indicating whether the password fallback row is currently expanded.</summary>
    public bool IsPasswordRowVisible => this._passwordRowPanel.Visible;

    /// <summary>Gets a value indicating whether the primary Play button is enabled.</summary>
    public bool IsPlayButtonEnabled => this._playButton.Enabled;

    /// <summary>Gets the current text displayed on the primary Play button.</summary>
    public string PlayButtonText => this._playButton.Text;

    /// <summary>Gets the effective foreground color used when painting the Play button in its current state.</summary>
    public Color PlayButtonEffectiveForeColor => this._playButton.Enabled ? this._playButton.ForeColor : PlayButtonDisabledForeColor;

    /// <summary>Gets the current text shown in the transient status/progress label.</summary>
    public string ProgressLabelText => this._progressLabel.Text;

    /// <summary>Gets the localized developer credit shown in the launcher footer.</summary>
    public string DeveloperCreditText => this._developerCreditLabel.Text;

    /// <summary>Gets the image currently displayed in the server logo box.</summary>
    public Image? CurrentServerLogoImage => this._serverLogoBox.Image;

    /// <summary>Gets the configured client sizes of the bottom action buttons for layout verification.</summary>
    public (Size PlaySize, Size SignInSize, Size RepairSize, Size ReportSize) ActionButtonSizes =>
        (this._playButton.Size, this._signInWebsiteButton.Size, this._repairButton.Size, this._reportProblemButton.Size);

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
        this._clientDirectory = clientDirectory;
        this.BindSelectedServer();
    }

    /// <summary>Refreshes a server entry without writing user AppData (for tests).</summary>
    /// <param name="entry">Entry to refresh.</param>
    /// <returns>Completion task for portal metadata refresh (logo load runs in background).</returns>
    public Task RefreshServerDetailsInMemoryAsync(SavedServerEntry entry) =>
        this.RefreshServerDetailsAsync(entry, saveCatalog: false);

    /// <summary>Selects the language (<c>en</c> or <c>vi</c>) and updates all labels.</summary>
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
    }

    /// <summary>Clears any transient progress text and hides the progress bar.</summary>
    public void ClearTransientProgress()
    {
        this._updateProgressBar.Visible = false;
        this._updateProgressBar.Value = 0;
        this._progressLabel.Text = string.Empty;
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

    /// <inheritdoc />
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (this._hostProfile.Status == HostProfileStatus.Invalid)
        {
            MessageBox.Show(
                this,
                $"The server profile can't be used:{Environment.NewLine}{this._hostProfile.Error}",
                "Invalid server profile",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }

        if (this._pendingTicket is not null && this.SelectedServer is { } joined)
        {
            _ = this.HandleJoinedServerAsync(joined);
        }

        _ = this.RefreshSelectedAndDiscoverLanAsync();
    }

    /// <inheritdoc />
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        this._pendingTicket = null;
        this._pendingTicketUser = null;
        this.CancelActiveLogoLoad();
        this._lifetimeCts.Cancel();
        this._lifetimeCts.Dispose();

        var activeImage = this._serverLogoBox.Image;
        this._serverLogoBox.Image = null;
        if (activeImage is not null && !this._logoLoader.ContainsBitmap(activeImage))
        {
            activeImage.Dispose();
        }

        if (this._ownsLogoLoader)
        {
            this._logoLoader.Dispose();
        }

        if (this._ownsHttpClient)
        {
            this._httpClient.Dispose();
        }

        base.OnFormClosed(e);
    }

    private SavedServerEntry? SelectedServer =>
        this._serversListBox.SelectedIndex >= 0 && this._serversListBox.SelectedIndex < this._servers.Count
            ? this._servers[this._serversListBox.SelectedIndex]
            : null;

    private static Bitmap BuildMonogramLogo(string serverName)
    {
        var bmp = new Bitmap(56, 56);
        using var g = Graphics.FromImage(bmp);
        g.Clear(BgCard);
        using var brush = new SolidBrush(Gold);
        g.FillRectangle(brush, 2, 2, 52, 52);

        var words = serverName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var initials = words.Length >= 2
            ? $"{char.ToUpperInvariant(words[0][0])}{char.ToUpperInvariant(words[1][0])}"
            : serverName.Length >= 2
                ? serverName[..2].ToUpperInvariant()
                : serverName.Length == 1
                    ? serverName.ToUpperInvariant()
                    : "HN";

        using var font = new Font("Segoe UI", 16F, FontStyle.Bold);
        using var textBrush = new SolidBrush(BgDark);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(initials, font, textBrush, new RectangleF(0, 0, 56, 56), sf);
        return bmp;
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
        if (this._pendingTicket is { Length: > 0 } ticket && this._pendingTicketUser is { Length: > 0 } user)
        {
            this._pendingTicket = null;
            this._pendingTicketUser = null;
            var launchTicket = ticket;
            if (!string.IsNullOrWhiteSpace(entry.WebsiteUrl))
            {
                var (ok, gameTicket, errorMsg) = await this.RedeemDesktopTicketAsync(entry, user, ticket).ConfigureAwait(true);
                if (!ok || string.IsNullOrWhiteSpace(gameTicket))
                {
                    MessageBox.Show(this, errorMsg ?? "Sign-in ticket rejected.", LauncherLocalization.Get("AppTitle", this._language), MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
                this.Icon = Icon.FromHandle(bmp.GetHicon());
            }
        }
        catch (Exception)
        {
            // Keep default icon if file is missing or unreadable.
        }
    }

    private async Task RefreshSelectedAndDiscoverLanAsync()
    {
        var lanTask = LanServerDiscovery.DiscoverAsync();
        if (this.SelectedServer is { } current)
        {
            await this.RefreshServerDetailsAsync(current).ConfigureAwait(true);
        }

        var found = await lanTask.ConfigureAwait(true);
        this._lanServers.Clear();
        this._lanServers.AddRange(found);
        this._lanListBox.Items.Clear();
        foreach (var item in this._lanServers)
        {
            this._lanListBox.Items.Add($"{item.Name} ({item.Host}:{item.Port})");
        }
    }

    private Task RefreshServerDetailsAsync(SavedServerEntry entry) =>
        this.RefreshServerDetailsAsync(entry, saveCatalog: true);

    private async Task RefreshServerDetailsAsync(SavedServerEntry entry, bool saveCatalog)
    {
        entry.PingMs = await ServerCatalog.MeasurePingAsync(entry.Host, entry.Port).ConfigureAwait(true);
        if (!string.IsNullOrWhiteSpace(entry.WebsiteUrl))
        {
            try
            {
                var live = await ServerCatalog.FetchLauncherInfoAsync(this._httpClient, entry.WebsiteUrl!).ConfigureAwait(true);
                if (live is not null)
                {
                    entry.ServerId = string.IsNullOrWhiteSpace(live.ServerId) ? entry.ServerId : live.ServerId;
                    entry.Name = live.Name;
                    entry.Description = live.Description;
                    entry.News = live.News;
                    entry.Status = live.Status;
                    entry.MaintenanceNote = live.MaintenanceNote;
                    entry.PlayersOnline = live.PlayersOnline;
                    entry.ServerVersion = live.ServerVersion;
                    entry.LogoUrl = live.LogoUrl;
                    entry.Seasons = live.Seasons;
                }
            }
            catch (Exception)
            {
                // Keep cached details if website is unreachable.
            }
        }
        else
        {
            entry.Status = entry.PingMs.HasValue ? "online" : "offline";
        }

        if (saveCatalog)
        {
            ServerCatalog.Save(this._servers);
        }

        this._serversListBox.Invalidate();
        this.BindSelectedServer();
        if (!string.IsNullOrWhiteSpace(entry.LogoUrl))
        {
            _ = this.LoadServerLogoAsync(entry);
        }
    }

    private async Task LoadServerLogoAsync(SavedServerEntry entry)
    {
        if (this.IsDisposed || this.Disposing || this._lifetimeCts.IsCancellationRequested)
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
            if (!this.IsDisposed && !this.Disposing && ReferenceEquals(this.SelectedServer, entry))
            {
                this.SetLogoImage(cached);
            }

            return;
        }

        if (!ReferenceEquals(this.SelectedServer, entry))
        {
            return;
        }

        this.CancelActiveLogoLoad();
        var generation = ++this._logoRequestGeneration;
        var cts = CancellationTokenSource.CreateLinkedTokenSource(this._lifetimeCts.Token);
        this._activeLogoCts = cts;

        try
        {
            var bitmap = await this._logoLoader.FetchAndDecodeAsync(logoUrl, cts.Token).ConfigureAwait(true);
            if (bitmap is null)
            {
                return;
            }

            if (this.IsDisposed
                || this.Disposing
                || generation != this._logoRequestGeneration
                || !ReferenceEquals(this.SelectedServer, entry)
                || !string.Equals(entry.LogoUrl, logoUrl, StringComparison.Ordinal))
            {
                bitmap.Dispose();
                return;
            }

            this._logoLoader.StoreInCache(logoUrl, bitmap, img => ReferenceEquals(this._serverLogoBox.Image, img));
            this.SetLogoImage(bitmap);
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
        this._serversListBox.Items.Clear();
        foreach (var s in this._servers)
        {
            this._serversListBox.Items.Add(s.Name);
        }

        if (selectTarget is not null)
        {
            var idx = this._servers.IndexOf(selectTarget);
            if (idx >= 0)
            {
                this._serversListBox.SelectedIndex = idx;
            }
        }

        this.BindSelectedServer();
    }

    private void ServersListBoxDrawItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= this._servers.Count)
        {
            return;
        }

        var s = this._servers[e.Index];
        var isSelected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
        var rowBg = isSelected ? BgChipSelected : BgCard;
        using var bgBrush = new SolidBrush(rowBg);
        e.Graphics.FillRectangle(bgBrush, e.Bounds);

        var dotColor = s.Status switch
        {
            "online" => StatusGreen,
            "maintenance" => StatusAmber,
            _ => TextMuted,
        };
        using var dotBrush = new SolidBrush(dotColor);
        e.Graphics.FillEllipse(dotBrush, e.Bounds.Left + 10, e.Bounds.Top + 16, 8, 8);

        using var nameFont = new Font("Segoe UI", 9.5F, FontStyle.Bold);
        using var subFont = new Font("Segoe UI", 8F);
        using var nameBrush = new SolidBrush(TextLight);
        using var subBrush = new SolidBrush(TextMuted);
        e.Graphics.DrawString(s.Name, nameFont, nameBrush, e.Bounds.Left + 26, e.Bounds.Top + 6);
        var sub = s.Status == "online"
            ? $"{LauncherLocalization.Get("Online", this._language)} · {s.PlayersOnline} {LauncherLocalization.Get("PlayersShort", this._language)}"
            : LauncherLocalization.Get(s.Status == "maintenance" ? "Maintenance" : "Offline", this._language);
        e.Graphics.DrawString(sub, subFont, subBrush, e.Bounds.Left + 26, e.Bounds.Top + 24);
    }

    private void BindSelectedServer()
    {
        var s = this.SelectedServer;
        if (!ReferenceEquals(s, this._boundLogoServer)
            || !string.Equals(s?.LogoUrl, this._boundLogoUrl, StringComparison.Ordinal))
        {
            this._boundLogoServer = s;
            this._boundLogoUrl = s?.LogoUrl;
            this._logoRequestGeneration++;
            this.CancelActiveLogoLoad();
        }

        if (s is null)
        {
            this._serverNameLabel.Text = LauncherLocalization.Get("AppTitle", this._language);
            this.SetLogoImage(BuildMonogramLogo("HN"));
            this._serverStatusLabel.Text = string.Empty;
            this._serverStatsLabel.Text = string.Empty;
            this._serverDescriptionLabel.Text = LauncherLocalization.Get("NoServersYet", this._language);
            this._newsTextBox.Text = LauncherLocalization.Get("NoNews", this._language);
            this._newsTextBox.ForeColor = TextMuted;
            this.RebuildRealmChips(null);
            this.SetPlayButtonOffline();
            this._signInWebsiteButton.Enabled = false;
            this._playInBrowserLink.Enabled = false;
            return;
        }

        this._serverNameLabel.Text = s.Name;
        if (!string.IsNullOrWhiteSpace(s.LogoUrl) && this._logoLoader.TryGetCached(s.LogoUrl!, out var cachedLogo) && cachedLogo is not null)
        {
            this.SetLogoImage(cachedLogo);
        }
        else
        {
            this.SetLogoImage(BuildMonogramLogo(s.Name));
        }

        var localVersion = ClientHostUpdater.ReadLocalVersion(this._clientDirectory);
        var needsUpdate = PakRepairAndUpdater.NeedsUpdateForServer(localVersion, s.ServerVersion);

        this._serverStatusLabel.Text = s.Status switch
        {
            "maintenance" when !string.IsNullOrWhiteSpace(s.MaintenanceNote) =>
                $"{LauncherLocalization.Get("Maintenance", this._language)} ({s.MaintenanceNote})",
            "maintenance" => LauncherLocalization.Get("Maintenance", this._language),
            "online" => LauncherLocalization.Get("Online", this._language),
            _ => LauncherLocalization.Get("Offline", this._language),
        };
        this._serverStatusLabel.ForeColor = s.Status switch
        {
            "online" => StatusGreen,
            "maintenance" => StatusAmber,
            _ => StatusRed,
        };

        var pingText = s.PingMs.HasValue ? $"{s.PingMs.Value.ToString(CultureInfo.InvariantCulture)} ms" : "--";
        var lastPlayedText = s.LastPlayedUtc.HasValue
            ? s.LastPlayedUtc.Value.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
            : LauncherLocalization.Get("Never", this._language);
        this._serverStatsLabel.Text =
            $"{LauncherLocalization.Get("PlayersOnline", this._language)} {s.PlayersOnline}  |  " +
            $"{LauncherLocalization.Get("Ping", this._language)} {pingText}  |  " +
            $"{LauncherLocalization.Get("LastPlayed", this._language)} {lastPlayedText}";

        this._serverDescriptionLabel.Text = s.Description;
        if (s.News.Count > 0)
        {
            this._newsTextBox.ForeColor = TextLight;
            this._newsTextBox.Text = string.Join(Environment.NewLine, s.News);
        }
        else
        {
            this._newsTextBox.ForeColor = TextMuted;
            this._newsTextBox.Text = LauncherLocalization.Get("NoNews", this._language);
        }

        this._newsTextBox.SelectionStart = 0;
        this._newsTextBox.SelectionLength = 0;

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

        if (string.Equals(s.Status, "offline", StringComparison.OrdinalIgnoreCase))
        {
            this.SetPlayButtonOffline();
        }
        else
        {
            this._playButton.Enabled = true;
            this._playButton.BackColor = Gold;
            this._playButton.ForeColor = BgDark;
            this._playButton.Text = needsUpdate && !string.IsNullOrWhiteSpace(s.ServerVersion)
                ? PakRepairAndUpdater.FormatUpdatePrompt(s.ServerVersion!, this._language)
                : LauncherLocalization.Get("Play", this._language);
        }

        var hasSite = !string.IsNullOrWhiteSpace(s.WebsiteUrl);
        this._signInWebsiteButton.Enabled = hasSite;
        this._playInBrowserLink.Enabled = hasSite;
    }

    private void SetPlayButtonOffline()
    {
        this._playButton.Enabled = false;
        this._playButton.BackColor = PlayButtonDisabledBackColor;
        this._playButton.ForeColor = PlayButtonDisabledForeColor;
        this._playButton.Text = LauncherLocalization.Get("ServerOffline", this._language);
        this._playButton.Invalidate();
    }

    private void PlayButtonPaint(object? sender, PaintEventArgs e)
    {
        if (this._playButton.Enabled)
        {
            return;
        }

        var bounds = this._playButton.ClientRectangle;
        using var bgBrush = new SolidBrush(PlayButtonDisabledBackColor);
        e.Graphics.FillRectangle(bgBrush, bounds);
        ControlPaint.DrawBorder(e.Graphics, bounds, BorderMuted, ButtonBorderStyle.Solid);
        TextRenderer.DrawText(
            e.Graphics,
            this._playButton.Text,
            this._playButton.Font,
            bounds,
            PlayButtonDisabledForeColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
    }

    private void RebuildRealmChips(SavedServerEntry? s)
    {
        this._realmChipsPanel.Controls.Clear();
        var seasons = s is { Seasons.Count: > 0 }
            ? s.Seasons
            : new List<ServerSeasonOption>
            {
                new() { Id = "s6", Name = "Season 6.3", Port = s?.Port ?? 44406, Online = true },
                new() { Id = "s9", Name = "Season 9", Port = s?.Port ?? 44406, Online = true },
            };

        var selectedId = string.IsNullOrWhiteSpace(s?.SelectedSeason) ? seasons[0].Id : s!.SelectedSeason;
        foreach (var season in seasons)
        {
            var isSelected = string.Equals(season.Id, selectedId, StringComparison.OrdinalIgnoreCase);
            var chip = new Button
            {
                AutoSize = true,
                Height = 28,
                Padding = new Padding(10, 0, 10, 0),
                Margin = new Padding(0, 2, 8, 2),
                FlatStyle = FlatStyle.Flat,
                BackColor = isSelected ? BgChipSelected : BgCard,
                ForeColor = isSelected ? Gold : TextLight,
                Font = new Font("Segoe UI", 9F, isSelected ? FontStyle.Bold : FontStyle.Regular),
                Text = season.Name,
                Tag = season,
            };
            chip.FlatAppearance.BorderColor = isSelected ? Gold : BorderMuted;
            chip.FlatAppearance.BorderSize = 1;
            chip.Click += this.RealmChipClick;
            this._realmChipsPanel.Controls.Add(chip);
        }
    }

    private void RealmChipClick(object? sender, EventArgs e)
    {
        if (this.SelectedServer is not { } s || sender is not Button { Tag: ServerSeasonOption season })
        {
            return;
        }

        s.SelectedSeason = season.Id;
        ServerCatalog.Save(this._servers);
        this.RebuildRealmChips(s);
    }

    private void UsePasswordToggleClick(object? sender, EventArgs e)
    {
        this._passwordRowPanel.Visible = !this._passwordRowPanel.Visible;
        this._usePasswordToggleButton.Text = LauncherLocalization.Get(
            this._passwordRowPanel.Visible ? "HidePasswordLogin" : "UsePasswordInstead",
            this._language);
    }

    private void ApplyLocalization()
    {
        this.Text = LauncherLocalization.Get("AppTitle", this._language);
        this._brandTitleLabel.Text = LauncherLocalization.Get("AppTitle", this._language);
        this._serversHeaderLabel.Text = LauncherLocalization.Get("Servers", this._language);
        this._lanHeaderLabel.Text = LauncherLocalization.Get("FoundOnNetwork", this._language);
        this._addServerButton.Text = LauncherLocalization.Get("AddServer", this._language);
        this._settingsButton.Text = LauncherLocalization.Get("Settings", this._language);
        this._newsHeaderLabel.Text = LauncherLocalization.Get("News", this._language);
        this._seasonLabel.Text = LauncherLocalization.Get("Season", this._language);
        this._rememberMeCheckBox.Text = LauncherLocalization.Get("RememberMe", this._language);
        this._usernameLabel.Text = LauncherLocalization.Get("Username", this._language);
        this._passwordLabel.Text = LauncherLocalization.Get("Password", this._language);
        this._usePasswordToggleButton.Text = LauncherLocalization.Get(
            this._passwordRowPanel.Visible ? "HidePasswordLogin" : "UsePasswordInstead",
            this._language);
        this._signInWebsiteButton.Text = LauncherLocalization.Get("SignInOnWebsite", this._language);
        this._repairButton.Text = LauncherLocalization.Get("RepairFiles", this._language);
        this._reportProblemButton.Text = LauncherLocalization.Get("ReportProblem", this._language);
        this._playInBrowserLink.Text = LauncherLocalization.Get("PlayInBrowser", this._language);
        this._developerCreditLabel.Text = LauncherLocalization.Get("DeveloperCredit", this._language);
        this._serversListBox.Invalidate();
        this.BindSelectedServer();
    }

    private void ServersListBoxSelectedIndexChanged(object? sender, EventArgs e)
    {
        this.ClearTransientProgress();
        this.BindSelectedServer();
        if (this.SelectedServer is { LogoUrl.Length: > 0 } selected
            && !this._logoLoader.TryGetCached(selected.LogoUrl!, out _))
        {
            _ = this.LoadServerLogoAsync(selected);
        }
    }

    private void LanListBoxDoubleClick(object? sender, EventArgs e)
    {
        var idx = this._lanListBox.SelectedIndex;
        if (idx < 0 || idx >= this._lanServers.Count)
        {
            return;
        }

        var lan = this._lanServers[idx];
        if (!this._servers.Any(s => string.Equals(s.Host, lan.Host, StringComparison.OrdinalIgnoreCase) && s.Port == lan.Port))
        {
            this._servers.Add(lan);
            ServerCatalog.Save(this._servers);
        }

        this.RefreshServerList(lan);
    }

    private void AddServerButtonClick(object? sender, EventArgs e)
    {
        using var prompt = new Form
        {
            Width = 440,
            Height = 160,
            BackColor = BgDark,
            ForeColor = TextLight,
            Text = LauncherLocalization.Get("AddServer", this._language),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
        };
        var label = new Label { Left = 14, Top = 14, Width = 400, Height = 32, ForeColor = TextLight, Text = LauncherLocalization.Get("EnterServerUrl", this._language) };
        var box = new TextBox { Left = 14, Top = 52, Width = 400, BackColor = BgCard, ForeColor = TextLight, Text = "http://localhost:8080" };
        var ok = new Button { Text = "OK", Left = 334, Width = 80, Top = 84, BackColor = Gold, ForeColor = BgDark, FlatStyle = FlatStyle.Flat, DialogResult = DialogResult.OK };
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
        if (this.SelectedServer is not { } s)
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
        if (this.SelectedServer is not { } s)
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

    private void LaunchGameForServer(SavedServerEntry s, string? ticketUser, string? ticket)
    {
        var clientDir = HostProfileLoader.LauncherDirectory;
        string? exePath = null;

        TryPrepareClientLaunch(
            clientDir,
            resolveExe: () =>
            {
                exePath = GameExeLocator.Resolve(null, clientDir);
                return exePath;
            },
            launchAction: () =>
            {
                var port = s.Port;
                var matched = s.Seasons.FirstOrDefault(x => string.Equals(x.Id, s.SelectedSeason, StringComparison.OrdinalIgnoreCase));
                if (matched is not null)
                {
                    port = matched.Port;
                }

                s.LastPlayedUtc = DateTimeOffset.UtcNow;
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
                this.BindSelectedServer();
            },
            showMissingExe: () => MessageBox.Show(
                this,
                $"Could not find {GameExeLocator.DefaultFileName}. Run Repair files.",
                "HNMO",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error),
            verifyLocalFiles: PakRepairAndUpdater.VerifyLocalFiles,
            promptRunRepair: verify => MessageBox.Show(
                this,
                string.Format(
                    System.Globalization.CultureInfo.CurrentCulture,
                    LauncherLocalization.Get("RepairBeforePlayPrompt", this._language),
                    verify.Message),
                LauncherLocalization.Get("RepairFiles", this._language),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning) == DialogResult.Yes,
            runRepair: () => this.RepairButtonClick(this, EventArgs.Empty));
    }

    private void SignInWebsiteButtonClick(object? sender, EventArgs e)
    {
        if (this.SelectedServer?.WebsiteUrl is not { Length: > 0 } url)
        {
            return;
        }

        var season = string.IsNullOrWhiteSpace(this.SelectedServer.SelectedSeason) ? "s6" : this.SelectedServer.SelectedSeason;
        var target = $"{url.TrimEnd('/')}/account.html?from=launcher&season={Uri.EscapeDataString(season)}";
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // Ignore in headless environments.
        }
    }

    private void RepairButtonClick(object? sender, EventArgs e)
    {
        this._updateProgressBar.Visible = true;
        this._updateProgressBar.Value = 50;
        var result = PakRepairAndUpdater.VerifyLocalFiles(HostProfileLoader.LauncherDirectory);
        this._updateProgressBar.Value = 100;
        this.SetTransientProgress(result.Message);
        MessageBox.Show(
            this,
            result.Message,
            LauncherLocalization.Get("RepairFiles", this._language),
            MessageBoxButtons.OK,
            result.IsValid ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        this.ClearTransientProgress();
    }

    private void ReportProblemButtonClick(object? sender, EventArgs e)
    {
        try
        {
            var result = ProblemReporter.CreateReport(HostProfileLoader.LauncherDirectory);
            this.SetTransientProgress(result.ZipPath);
            var summary = ProblemReporter.FormatReportSummary(result, this._language);
            MessageBox.Show(
                this,
                summary,
                LauncherLocalization.Get("ReportProblem", this._language),
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            this.ClearTransientProgress();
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
            MessageBox.Show(
                this,
                ex.Message,
                LauncherLocalization.Get("ReportProblem", this._language),
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }

    private void PlayInBrowserLinkClicked(object? sender, LinkLabelLinkClickedEventArgs e)
    {
        if (this.SelectedServer?.WebsiteUrl is not { Length: > 0 } url)
        {
            return;
        }

        var target = url.TrimEnd('/') + "/account.html#play";
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // Ignore in headless environments.
        }
    }
}

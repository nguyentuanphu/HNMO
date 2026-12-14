// <copyright file="MainForm.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable CA1416
namespace HNMO.ClientLauncher;

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Forms;

/// <summary>
/// The main window of the HNMO desktop launcher.
/// </summary>
public partial class MainForm : Form
{
    private readonly DpapiCredentialStore _credentialStore = new();
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly List<SavedServerEntry> _servers = new();
    private readonly List<SavedServerEntry> _lanServers = new();
    private readonly HostProfileResult _hostProfile;
    private string _language = "en";

    /// <summary>
    /// Initializes a new instance of the <see cref="MainForm"/> class.
    /// </summary>
    /// <param name="joinRequest">Optional <c>hnmo://join?...</c> link from command line.</param>
    public MainForm(JoinRequest? joinRequest = null)
    {
        this.InitializeComponent();
        this._hostProfile = HostProfileLoader.Load();
        this._servers.AddRange(ServerCatalog.Load());

        if (this._hostProfile.Profile is not null)
        {
            ServerCatalog.UpsertFromHostProfile(this._servers, this._hostProfile.Profile);
        }

        SavedServerEntry? selected = null;
        if (joinRequest is not null)
        {
            selected = ServerCatalog.UpsertFromJoin(this._servers, joinRequest);
            ServerCatalog.Save(this._servers);
        }

        this.RefreshServerList(selected ?? this._servers.FirstOrDefault());
        this.ApplyLocalization();
    }

    /// <summary>Selects the language (<c>en</c> or <c>vi</c>) and updates all labels.</summary>
    public void SetLanguage(string language)
    {
        this._language = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase) ? "vi" : "en";
        this.ApplyLocalization();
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

        _ = this.RefreshSelectedAndDiscoverLanAsync();
    }

    /// <inheritdoc />
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        this._httpClient.Dispose();
        base.OnFormClosed(e);
    }

    private SavedServerEntry? SelectedServer =>
        this._serversListBox.SelectedIndex >= 0 && this._serversListBox.SelectedIndex < this._servers.Count
            ? this._servers[this._serversListBox.SelectedIndex]
            : null;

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

    private async Task RefreshServerDetailsAsync(SavedServerEntry entry)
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

        ServerCatalog.Save(this._servers);
        this.BindSelectedServer();
    }

    private void RefreshServerList(SavedServerEntry? selectTarget)
    {
        this._serversListBox.Items.Clear();
        foreach (var s in this._servers)
        {
            var statusTag = s.Status switch
            {
                "online" => "●",
                "maintenance" => "◐",
                _ => "○",
            };
            this._serversListBox.Items.Add($"{statusTag} {s.Name}");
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

    private void BindSelectedServer()
    {
        var s = this.SelectedServer;
        if (s is null)
        {
            this._serverNameLabel.Text = LauncherLocalization.Get("AppTitle", this._language);
            this._serverStatusLabel.Text = string.Empty;
            this._serverStatsLabel.Text = string.Empty;
            this._serverDescriptionLabel.Text = LauncherLocalization.Get("NoServersYet", this._language);
            this._newsTextBox.Text = string.Empty;
            this._playButton.Enabled = false;
            this._playInBrowserLink.Enabled = false;
            return;
        }

        this._serverNameLabel.Text = s.Name;
        var localVersion = ClientHostUpdater.ReadLocalVersion(HostProfileLoader.LauncherDirectory);
        var needsUpdate = PakRepairAndUpdater.NeedsUpdateForServer(localVersion, s.ServerVersion);

        this._serverStatusLabel.Text = s.Status switch
        {
            "maintenance" when !string.IsNullOrWhiteSpace(s.MaintenanceNote) =>
                $"{LauncherLocalization.Get("Maintenance", this._language)} ({s.MaintenanceNote})",
            "maintenance" => LauncherLocalization.Get("Maintenance", this._language),
            "online" => LauncherLocalization.Get("Online", this._language),
            _ => LauncherLocalization.Get("Offline", this._language),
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
        this._newsTextBox.Text = s.News.Count > 0 ? string.Join(Environment.NewLine, s.News) : string.Empty;

        this._seasonComboBox.Items.Clear();
        if (s.Seasons.Count > 0)
        {
            foreach (var season in s.Seasons)
            {
                this._seasonComboBox.Items.Add(season.Name);
            }

            var idx = s.Seasons.FindIndex(x => string.Equals(x.Id, s.SelectedSeason, StringComparison.OrdinalIgnoreCase));
            this._seasonComboBox.SelectedIndex = idx >= 0 ? idx : 0;
        }
        else
        {
            this._seasonComboBox.Items.Add("Season 6.3");
            this._seasonComboBox.Items.Add("Season 9");
            this._seasonComboBox.SelectedIndex = string.Equals(s.SelectedSeason, "s9", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        }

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

        this._playButton.Enabled = true;
        this._playButton.Text = needsUpdate && !string.IsNullOrWhiteSpace(s.ServerVersion)
            ? PakRepairAndUpdater.FormatUpdatePrompt(s.ServerVersion!, this._language)
            : LauncherLocalization.Get("Play", this._language);
        this._playInBrowserLink.Enabled = !string.IsNullOrWhiteSpace(s.WebsiteUrl);
    }

    private void ApplyLocalization()
    {
        this.Text = LauncherLocalization.Get("AppTitle", this._language);
        this._serversHeaderLabel.Text = LauncherLocalization.Get("Servers", this._language);
        this._lanHeaderLabel.Text = LauncherLocalization.Get("FoundOnNetwork", this._language);
        this._addServerButton.Text = LauncherLocalization.Get("AddServer", this._language);
        this._settingsButton.Text = LauncherLocalization.Get("Settings", this._language);
        this._newsHeaderLabel.Text = LauncherLocalization.Get("News", this._language);
        this._seasonLabel.Text = LauncherLocalization.Get("Season", this._language);
        this._rememberMeCheckBox.Text = LauncherLocalization.Get("RememberMe", this._language);
        this._usernameLabel.Text = LauncherLocalization.Get("Username", this._language);
        this._passwordLabel.Text = LauncherLocalization.Get("Password", this._language);
        this._repairButton.Text = LauncherLocalization.Get("RepairFiles", this._language);
        this._reportProblemButton.Text = LauncherLocalization.Get("ReportProblem", this._language);
        this._playInBrowserLink.Text = LauncherLocalization.Get("PlayInBrowser", this._language);
        this.BindSelectedServer();
    }

    private void ServersListBoxSelectedIndexChanged(object? sender, EventArgs e)
    {
        this.BindSelectedServer();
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
            Text = LauncherLocalization.Get("AddServer", this._language),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
        };
        var label = new Label { Left = 14, Top = 14, Width = 400, Height = 32, Text = LauncherLocalization.Get("EnterServerUrl", this._language) };
        var box = new TextBox { Left = 14, Top = 52, Width = 400, Text = "http://localhost:8080" };
        var ok = new Button { Text = "OK", Left = 334, Width = 80, Top = 84, DialogResult = DialogResult.OK };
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
        using var dialog = new ClientSettingsDialog();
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

        if (this._rememberMeCheckBox.Checked)
        {
            this._credentialStore.Save(s.Key, this._usernameTextBox.Text, this._passwordTextBox.Text);
        }
        else
        {
            this._credentialStore.Clear(s.Key);
        }

        var exePath = GameExeLocator.Resolve(null, HostProfileLoader.LauncherDirectory);
        if (exePath is null)
        {
            MessageBox.Show(
                this,
                $"Could not find {GameExeLocator.DefaultFileName}. Run Repair files.",
                "HNMO",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }

        var port = s.Port;
        if (this._seasonComboBox.SelectedIndex >= 0 && this._seasonComboBox.SelectedIndex < s.Seasons.Count)
        {
            port = s.Seasons[this._seasonComboBox.SelectedIndex].Port;
            s.SelectedSeason = s.Seasons[this._seasonComboBox.SelectedIndex].Id;
        }

        s.LastPlayedUtc = DateTimeOffset.UtcNow;
        ServerCatalog.Save(this._servers);

        var launcher = new Launcher
        {
            HostAddress = s.Host,
            HostPort = port,
            MainExePath = exePath,
            IsRegistryOptional = true,
        };
        launcher.LaunchClient();
        this.BindSelectedServer();
    }

    private void RepairButtonClick(object? sender, EventArgs e)
    {
        this._updateProgressBar.Visible = true;
        this._updateProgressBar.Value = 50;
        var result = PakRepairAndUpdater.VerifyLocalFiles(HostProfileLoader.LauncherDirectory);
        this._updateProgressBar.Value = 100;
        this._progressLabel.Text = result.Message;
        MessageBox.Show(
            this,
            result.Message,
            LauncherLocalization.Get("RepairFiles", this._language),
            MessageBoxButtons.OK,
            result.IsValid ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        this._updateProgressBar.Visible = false;
    }

    private void ReportProblemButtonClick(object? sender, EventArgs e)
    {
        var result = ProblemReporter.CreateReport(HostProfileLoader.LauncherDirectory);
        this._progressLabel.Text = result.ZipPath;
        var summary = string.Format(
            CultureInfo.CurrentCulture,
            LauncherLocalization.Get("ReportSavedPrompt", this._language),
            result.ZipPath,
            string.Join("\n", result.IncludedEntries.Select(name => $"• {name}")));
        MessageBox.Show(
            this,
            summary,
            LauncherLocalization.Get("ReportProblem", this._language),
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{result.ZipPath}\"") { UseShellExecute = true });
        }
        catch (Exception)
        {
            // Ignore in headless environments.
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

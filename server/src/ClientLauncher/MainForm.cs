// <copyright file="MainForm.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable CA1416 // This project is compiled for windows
namespace HNMO.ClientLauncher;

using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows.Forms;
using System.Xml.Serialization;

/// <summary>
/// The main form of the launcher.
/// </summary>
public partial class MainForm : Form
{
    /// <summary>
    /// The remembered settings, next to the launcher executable so a shortcut with another working directory
    /// finds them too.
    /// </summary>
    private static readonly string ConfigFileName = Path.Combine(HostProfileLoader.LauncherDirectory, "launcher.config");

    /// <summary>
    /// The host profile (hnmo-server.json) bundled with the launcher, if any.
    /// </summary>
    private readonly HostProfileResult _hostProfile;

    /// <summary>
    /// Gets or sets the binding list for the configured hosts.
    /// </summary>
    private BindingList<ServerHostSettings> _hostsBindingList = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="MainForm"/> class.
    /// </summary>
    public MainForm()
    {
        this.InitializeComponent();
        this.LoadOptions();
        this._hostProfile = HostProfileLoader.Load();
        this.ApplyHostProfile();
        this.UpdateButtonStates();
    }

    private BindingList<ServerHostSettings> Hosts
    {
        get => this._hostsBindingList;
        set
        {
            this._hostsBindingList = value;
            this._serversComboBox.DataSource = value;
        }
    }

    private BindingList<ClientResolution> Resolutions { get; set; } = new(LauncherSettings.DefaultResolutions);

    /// <inheritdoc />
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (this._hostProfile.Status == HostProfileStatus.Invalid)
        {
            MessageBox.Show(
                this,
                $"The server profile can't be used, so the game can't be started:{Environment.NewLine}{Environment.NewLine}{this._hostProfile.Error}{Environment.NewLine}{Environment.NewLine}File: {this._hostProfile.FilePath}{Environment.NewLine}{Environment.NewLine}Please download the package again or contact your server's host.",
                "Invalid server profile",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    /// <summary>
    /// Launches the game client (main.exe) to connect to the configured address.
    /// </summary>
    /// <param name="sender">The sender.</param>
    /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
    private void LaunchClick(object sender, EventArgs e)
    {
        _ = this.LaunchAsync();
    }

    private async Task LaunchAsync()
    {
        try
        {
            Launcher launcher;
            switch (this._hostProfile.Status)
            {
                case HostProfileStatus.Valid:
                    var profile = this._hostProfile.Profile!;
                    if (!await this.EnsureHostClientUpToDateAsync(profile).ConfigureAwait(true))
                    {
                        return;
                    }

                    launcher = new Launcher { HostAddress = profile.Host, HostPort = profile.Port, IsRegistryOptional = true };
                    break;
                case HostProfileStatus.Invalid:
                    // Never fall back to another server.
                    return;
                default:
                    var selectedHost = (ServerHostSettings)this._serversComboBox.SelectedItem!;
                    launcher = new Launcher { HostAddress = selectedHost.Address, HostPort = selectedHost.Port, IsRegistryOptional = true };
                    break;
            }

            if (this.LocateMainExe() is not { } mainExePath)
            {
                return;
            }

            launcher.MainExePath = mainExePath;
            launcher.LaunchClient();

            this.SaveCurrentOptions();
        }
        catch (UnauthorizedAccessException)
        {
            MessageBox.Show("Can't access Windows Registry. To use the launcher, run it as Administrator.");
        }
        catch (Exception ex)
        {
            MessageBox.Show("Error Starting MU. Path correct?" + Environment.NewLine + ex.Message);
        }
    }

    private async Task<bool> EnsureHostClientUpToDateAsync(HostProfile profile)
    {
        var baseUrl = $"https://{profile.Host}";
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            var manifest = await ClientHostUpdater.FetchManifestAsync(http, baseUrl).ConfigureAwait(true);
            if (manifest is null)
            {
                return true;
            }

            var plan = ClientHostUpdater.PlanUpdate(manifest, HostProfileLoader.LauncherDirectory);
            if (!plan.UpdateAvailable)
            {
                return true;
            }

            var brand = string.IsNullOrWhiteSpace(manifest.BrandName) ? profile.DisplayName : manifest.BrandName;
            var msg = plan.ForceRequired
                ? $"{brand} requires client update {manifest.Version} ({plan.FilesToDownload.Count} file(s)) before playing. Download now?"
                : $"{brand} has client update {manifest.Version} ({plan.FilesToDownload.Count} file(s)). Download now?";
            var answer = MessageBox.Show(this, msg, brand, MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (answer != DialogResult.Yes)
            {
                return !plan.ForceRequired;
            }

            using var dlHttp = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            await ClientHostUpdater.ApplyUpdateAsync(dlHttp, baseUrl, HostProfileLoader.LauncherDirectory, manifest, plan).ConfigureAwait(true);
            return true;
        }
        catch (Exception ex) when (!string.IsNullOrEmpty(ex.Message))
        {
            return true;
        }
    }

    private void LoadOptions()
    {
        this._serversComboBox.DataSource = this.Hosts;
        if (!File.Exists(ConfigFileName))
        {
            return;
        }

        try
        {
            var reader = new XmlSerializer(typeof(LauncherSettings));
            using var file = new StreamReader(ConfigFileName);
            if (reader.Deserialize(file) is LauncherSettings launcherSettings)
            {
                this.MainExePathTextBox.Text = launcherSettings.MainExePath;
                this.Hosts = new BindingList<ServerHostSettings>(launcherSettings.Hosts);
                if (launcherSettings.AvailableResolutions?.Any() is true)
                {
                    this.Resolutions = new(launcherSettings.AvailableResolutions);
                }
                else
                {
                    this.Resolutions = new(LauncherSettings.DefaultResolutions);
                }
            }

            file.Close();
        }
        catch
        {
            this.Hosts.Clear();
            this.Hosts.Add(new ServerHostSettings { Description = "Local ConnectServer", Address = "localhost", Port = 44405 });
            this.Hosts.Add(new ServerHostSettings { Description = "Local GameServer 1", Address = "localhost", Port = 45901 });
        }
    }

    private void SaveCurrentOptions()
    {
        var settings = new LauncherSettings
        {
            Hosts = this._hostsBindingList.ToList(),
            MainExePath = this.MainExePathTextBox.Text,
            AvailableResolutions = this.Resolutions.ToList(),
        };

        var writer = new XmlSerializer(typeof(LauncherSettings));
        using var file = File.Create(ConfigFileName);
        writer.Serialize(file, settings);
        file.Close();
    }

    private void SearchMainExeButtonClick(object sender, EventArgs e)
    {
        var dialogResult = this.openFileDialog.ShowDialog(this);
        if (dialogResult == DialogResult.OK)
        {
            this.MainExePathTextBox.Text = this.openFileDialog.FileName;
        }
    }

    private void ConfigurationDialogButtonClick(object sender, EventArgs e)
    {
        if (OperatingSystem.IsWindows())
        {
            using var configDialog = new ClientSettingsDialog();
            configDialog.Resolutions = this.Resolutions;
            configDialog.ShowDialog(this);
        }
        else
        {
            MessageBox.Show("Changing the configuration of the MU game client is only supported on windows.");
        }
    }

    private void OnAddHostButtonClick(object sender, EventArgs e)
    {
        using var dialog = new HostConfigurationDialog();
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            var settings = dialog.Settings;
            this._hostsBindingList.Add(settings);
            this.SaveCurrentOptions();
            this.UpdateButtonStates();
        }
    }

    private void OnEditHostButtonClick(object sender, EventArgs e)
    {
        var selectedConfiguration = (ServerHostSettings)this._serversComboBox.SelectedItem!;
        using var dialog = new HostConfigurationDialog();
        dialog.Settings = selectedConfiguration;

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            var editedConfiguration = dialog.Settings;
            selectedConfiguration.Port = editedConfiguration.Port;
            selectedConfiguration.Address = editedConfiguration.Address;
            selectedConfiguration.Description = editedConfiguration.Description;
            this.SaveCurrentOptions();
        }
    }

    private void OnRemoveHostButtonClick(object sender, EventArgs e)
    {
        this._hostsBindingList.RemoveAt(this._serversComboBox.SelectedIndex);
        this.SaveCurrentOptions();
    }

    private void OnServersComboBoxSelectedIndexChanged(object sender, EventArgs e)
    {
        this.UpdateButtonStates();
    }

    private void UpdateButtonStates()
    {
        var isServerSelected = this._serversComboBox.SelectedItem is ServerHostSettings;
        this._editHostButton.Enabled = isServerSelected;
        this._removeHostButton.Enabled = isServerSelected;
        this._launchButton.Enabled = this._hostProfile?.Status switch
        {
            HostProfileStatus.Valid => true,
            HostProfileStatus.Invalid => false,
            _ => isServerSelected,
        };
    }

    /// <summary>
    /// With a host profile, the bundled server replaces the server list: it's shown, not chosen.
    /// </summary>
    private void ApplyHostProfile()
    {
        if (this._hostProfile.Status == HostProfileStatus.Missing)
        {
            return;
        }

        this._serversComboBox.Visible = false;
        this._addHostButton.Visible = false;
        this._editHostButton.Visible = false;
        this._removeHostButton.Visible = false;
        this._profileLabel.Visible = true;

        if (this._hostProfile.Profile is { } profile)
        {
            this._profileLabel.Text = $"{profile.DisplayName} ({profile.Endpoint})";
            this.Text = $"{profile.DisplayName} - MU Game Client Launcher";
            this._launchButton.Text = "Play";
        }
        else
        {
            this._profileLabel.ForeColor = System.Drawing.Color.Firebrick;
            this._profileLabel.Text = $"Invalid server profile: {this._hostProfile.Error}";
        }

        new ToolTip().SetToolTip(this._profileLabel, $"{this._profileLabel.Text}{Environment.NewLine}{this._hostProfile.FilePath}");
    }

    /// <summary>
    /// Finds main.exe: the remembered path (relative to the launcher's folder), or Main.exe next to the launcher;
    /// when neither exists, the player chooses it once and it's remembered on launch.
    /// </summary>
    /// <returns>The full path, or <c>null</c> when the player cancelled.</returns>
    private string? LocateMainExe()
    {
        if (GameExeLocator.Resolve(this.MainExePathTextBox.Text, HostProfileLoader.LauncherDirectory) is { } path)
        {
            return path;
        }

        MessageBox.Show(this, $"The game client '{this.MainExePathTextBox.Text}' was not found. Please choose Main.exe.", "Main.exe not found", MessageBoxButtons.OK, MessageBoxIcon.Information);
        if (this.openFileDialog.ShowDialog(this) != DialogResult.OK)
        {
            return null;
        }

        this.MainExePathTextBox.Text = this.openFileDialog.FileName;
        return GameExeLocator.Resolve(this.openFileDialog.FileName, HostProfileLoader.LauncherDirectory);
    }
}
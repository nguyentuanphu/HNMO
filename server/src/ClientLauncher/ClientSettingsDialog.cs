// <copyright file="ClientSettingsDialog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Windows.Forms;
using HNMO.ClientLauncher.Core;

/// <summary>
/// Dark-themed client settings dialog with graphics presets and <c>config.ini</c> sync.
/// </summary>
[SupportedOSPlatform("windows")]
internal partial class ClientSettingsDialog : Form
{
    private readonly string _language;
    private readonly string? _configPath;
    private readonly string? _legacyClientDir;
    private readonly List<ClientResolution> _resolutions = [.. LauncherSettings.DefaultResolutions];
    private int _loadedResolutionIndex = -1;
    private int _loadedPresetIndex = -1;
    private Icon? _ownedIcon;
    private IntPtr _iconHandle;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClientSettingsDialog"/> class.
    /// </summary>
    /// <param name="language">UI language (<c>en</c> or <c>vi</c>).</param>
    /// <param name="configPath">Optional <c>config.ini</c> override (defaults to <see cref="LauncherPaths.UserConfigPath"/>).</param>
    /// <param name="legacyClientDir">The client folder, whose config.ini is taken over once from an older install.</param>
    public ClientSettingsDialog(string language = "en", string? configPath = null, string? legacyClientDir = null)
    {
        this._language = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase) ? "vi" : "en";
        this._configPath = string.IsNullOrWhiteSpace(configPath) ? null : UserGameConfig.Normalize(configPath, nameof(configPath));
        this._legacyClientDir = string.IsNullOrWhiteSpace(legacyClientDir) ? null : legacyClientDir;
        this.InitializeComponent();
        this.clientResolutionComboBox.DisplayMember = nameof(ClientResolution.Caption);
        this.clientResolutionComboBox.ValueMember = nameof(ClientResolution.Index);
        this.clientResolutionComboBox.DataSource = this._resolutions;
        this.graphicsPresetComboBox.Items.AddRange(new object[]
        {
            LauncherLocalization.Get("Low", this._language),
            LauncherLocalization.Get("Medium", this._language),
            LauncherLocalization.Get("High", this._language),
        });
        this._iconHandle = Properties.Resources.Settings_16x.GetHicon();
        this._ownedIcon = Icon.FromHandle(this._iconHandle);
        this.Icon = this._ownedIcon;
        this.ApplyLocalization();

        var config = new ClientSettings();
        config.Load();
        this.ReadConfig(config);
        this.LoadIniOverrides();
    }

    /// <summary>Gets or sets the available client resolutions.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public BindingList<ClientResolution>? Resolutions
    {
        get => this.clientResolutionComboBox.DataSource as BindingList<ClientResolution>;
        set
        {
            if (value?.Count > 0)
            {
                var index = this.clientResolutionComboBox.SelectedIndex;
                this.clientResolutionComboBox.DataSource = value;
                if (value?.Count > index)
                {
                    this.clientResolutionComboBox.SelectedIndex = index;
                }
            }
        }
    }

    /// <summary>Gets or sets what shows the warning (text, title) when saving failed; a message box when null.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Action<string, string>? WarningNotifier { get; set; }

    /// <summary>Gets the caption of the selected resolution (for tests).</summary>
    internal string? SelectedResolutionForTests => (this.clientResolutionComboBox.SelectedItem as ClientResolution)?.Caption;

    /// <summary>Gets a value indicating whether the native window icon handle is still live (for tests).</summary>
    internal bool HasLiveIconHandleForTests => this._iconHandle != IntPtr.Zero;

    /// <summary>Gets or sets the sound volume slider value (0..10) for tests.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int SoundVolumeValueForTests
    {
        get => this.soundVolumeTrackBar.Value;
        set => this.soundVolumeTrackBar.Value = Math.Clamp(value, 0, 10);
    }

    /// <summary>Gets or sets the music volume slider value (0..10) for tests.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int MusicVolumeValueForTests
    {
        get => this.musicVolumeTrackBar.Value;
        set => this.musicVolumeTrackBar.Value = Math.Clamp(value, 0, 10);
    }

    /// <summary>Gets or sets whether sound effects are enabled for tests.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool IsSoundEnabledForTests
    {
        get => this.soundActiveCheckBox.Checked;
        set => this.soundActiveCheckBox.Checked = value;
    }

    /// <summary>Gets or sets whether background music is enabled for tests.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool IsMusicEnabledForTests
    {
        get => this.musicActiveCheckBox.Checked;
        set => this.musicActiveCheckBox.Checked = value;
    }

    /// <summary>Persists settings to <c>config.ini</c> (and registry unless skipped) for tests.</summary>
    internal void SaveForTests(bool saveRegistry = false)
    {
        if (saveRegistry)
        {
            var config = new ClientSettings();
            this.SetConfig(config);
            config.Save();
        }

        this.SaveIniOverrides();
    }

    /// <summary>Returns localized UI strings currently displayed by this dialog for tests.</summary>
    internal IReadOnlyDictionary<string, string> GetLocalizedTextsForTests() => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Title"] = this.Text,
        ["Resolution"] = this.groupBox5.Text,
        ["Graphics"] = this.groupBoxGraphics.Text,
        ["Sound"] = this.groupBox3.Text,
        ["SoundEffects"] = this.soundActiveCheckBox.Text,
        ["BackgroundMusic"] = this.musicActiveCheckBox.Text,
        ["Language"] = this.groupBox4.Text,
        ["WindowMode"] = this.windowModeCheckBox.Text,
        ["Save"] = this.saveButton.Text,
        ["Cancel"] = this.closeButton.Text,
    };

    /// <summary>Clamps dialog bounds to fit within the supplied screen working area while preserving AutoScroll reachability.</summary>
    internal void ApplyResponsiveBounds(Rectangle workingArea, bool clampPosition = false)
    {
        if (workingArea.Width <= 0 || workingArea.Height <= 0)
        {
            return;
        }

        var maxWidth = workingArea.Width;
        var maxHeight = workingArea.Height;
        if (this.MinimumSize != Size.Empty)
        {
            this.MinimumSize = new Size(Math.Min(this.MinimumSize.Width, maxWidth), Math.Min(this.MinimumSize.Height, maxHeight));
        }

        var targetW = Math.Min(this.Width, maxWidth);
        var targetH = Math.Min(this.Height, maxHeight);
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

    internal void ReleaseIconResources(bool disposing)
    {
        if (disposing)
        {
            this._ownedIcon?.Dispose();
        }

        this._ownedIcon = null;
        if (this._iconHandle != IntPtr.Zero)
        {
            DestroyIcon(this._iconHandle);
            this._iconHandle = IntPtr.Zero;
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

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private void ApplyLocalization()
    {
        this.Text = LauncherLocalization.Get("SettingsTitle", this._language);
        this.groupBox5.Text = LauncherLocalization.Get("Resolution", this._language);
        this.groupBoxGraphics.Text = LauncherLocalization.Get("Graphics", this._language).TrimEnd(':');
        this.groupBox3.Text = LauncherLocalization.Get("Sound", this._language);
        this.soundActiveCheckBox.Text = LauncherLocalization.Get("SoundEffects", this._language);
        this.musicActiveCheckBox.Text = LauncherLocalization.Get("BackgroundMusic", this._language);
        this.groupBox4.Text = LauncherLocalization.Get("Language", this._language).TrimEnd(':');
        this.windowModeCheckBox.Text = LauncherLocalization.Get("WindowMode", this._language);
        this.saveButton.Text = LauncherLocalization.Get("Ok", this._language);
        this.closeButton.Text = LauncherLocalization.Get("Cancel", this._language);
    }

    private void SoundVolumeTrackBarValueChanged(object? sender, EventArgs e)
    {
        this.volumeValueLabel.Text = $"{this.soundVolumeTrackBar.Value} / 10";
    }

    private void MusicVolumeTrackBarValueChanged(object? sender, EventArgs e)
    {
        this.musicVolumeValueLabel.Text = $"{this.musicVolumeTrackBar.Value} / 10";
    }

    private void SaveButtonClick(object? sender, EventArgs e)
    {
        var config = new ClientSettings();
        this.SetConfig(config);
        config.Save();
        if (!this.SaveIniOverrides())
        {
            // Stay open, so the player can try again.
            this.DialogResult = DialogResult.None;
        }
    }

    private void ReadConfig(ClientSettings clientSettings)
    {
        this.musicActiveCheckBox.Checked = clientSettings.IsMusicEnabled;
        this.soundActiveCheckBox.Checked = clientSettings.IsSoundEnabled;
        var initialVol = Math.Clamp(clientSettings.VolumeLevel, 0, 10);
        this.soundVolumeTrackBar.Value = initialVol;
        this.volumeValueLabel.Text = $"{initialVol} / 10";
        this.musicVolumeTrackBar.Value = initialVol;
        this.musicVolumeValueLabel.Text = $"{initialVol} / 10";
        this.windowModeCheckBox.Checked = clientSettings.IsWindowModeActive;
        this.clientResolutionComboBox.SelectedIndex = Math.Clamp(clientSettings.ResolutionIndex, 0, Math.Max(0, this.clientResolutionComboBox.Items.Count - 1));
        this.clientLanguageComboBox.SelectedIndex = Math.Clamp((int)clientSettings.LangSelection, 0, this.clientLanguageComboBox.Items.Count - 1);
        this.graphicsPresetComboBox.SelectedIndex = 1;
    }

    private void SetConfig(ClientSettings clientSettings)
    {
        clientSettings.IsMusicEnabled = this.musicActiveCheckBox.Checked;
        clientSettings.IsSoundEnabled = this.soundActiveCheckBox.Checked;
        clientSettings.VolumeLevel = this.soundVolumeTrackBar.Value;
        clientSettings.IsWindowModeActive = this.windowModeCheckBox.Checked;
        if (this.clientResolutionComboBox.SelectedIndex is var index && index >= 0 && index < LauncherSettings.DefaultResolutions.Length)
        {
            clientSettings.ResolutionIndex = index;
        }

        clientSettings.LangSelection = (ClientLanguage)Math.Max(0, this.clientLanguageComboBox.SelectedIndex);
    }

    /// <summary>Finds a resolution of the list by its exact size.</summary>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    /// <returns>The index or -1.</returns>
    internal static int FindResolutionIndex(int width, int height) =>
        Array.FindIndex(LauncherSettings.DefaultResolutions, r => string.Equals(r.Caption, Caption(width, height), StringComparison.OrdinalIgnoreCase));

    /// <summary>Writes the chosen settings to the player's <c>config.ini</c> and tells the player when that fails.</summary>
    /// <returns>True if they were saved.</returns>
    internal bool SaveIniOverrides()
    {
        try
        {
            if (!this.TryPrepareConfig(out var iniPath))
            {
                this.WarnNotSaved(LauncherLocalization.Get("SettingsOldFileBusy", this._language));
                return false;
            }

            var ini = ConfigIniSettingsStore.Load(iniPath);
            ini.Windowed = this.windowModeCheckBox.Checked;
            ini.SoundVolume = this.soundActiveCheckBox.Checked ? this.soundVolumeTrackBar.Value : 0;
            ini.MusicVolume = this.musicActiveCheckBox.Checked ? this.musicVolumeTrackBar.Value : 0;
            ini.Locale = this.clientLanguageComboBox.SelectedIndex == 1 ? "vi" : "en";

            // A preset stands for a set of switches: one the player did not choose must not replace their own mix.
            var preset = Math.Clamp(this.graphicsPresetComboBox.SelectedIndex, 0, 2);
            if (preset != this._loadedPresetIndex)
            {
                ini.ApplyQualityPreset((GraphicsQualityPreset)preset);
            }

            if (this.clientResolutionComboBox.SelectedIndex != this._loadedResolutionIndex
                && this.clientResolutionComboBox.SelectedItem is ClientResolution res)
            {
                var parts = res.Caption.Split('x');
                if (parts.Length == 2
                    && int.TryParse(parts[0].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var w)
                    && int.TryParse(parts[1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var h))
                {
                    ini.Width = w;
                    ini.Height = h;
                }
            }

            ConfigIniSettingsStore.Save(iniPath, ini);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            this.WarnNotSaved(ex.Message);
            return false;
        }
    }

    private static string Caption(int width, int height) => string.Create(CultureInfo.InvariantCulture, $"{width}x{height}");

    private bool TryPrepareConfig(out string iniPath)
    {
        iniPath = this._configPath ?? LauncherPaths.UserConfigPath;
        return UserGameConfig.EnsureSeeded(this._legacyClientDir ?? HostProfileLoader.LauncherDirectory, iniPath);
    }

    private void WarnNotSaved(string reason)
    {
        var title = LauncherLocalization.Get("SettingsSaveWarningTitle", this._language);
        var message = string.Format(
            CultureInfo.CurrentCulture,
            LauncherLocalization.Get("SettingsSaveWarningBody", this._language),
            reason);
        if (this.WarningNotifier is { } notifier)
        {
            notifier(message, title);
        }
        else
        {
            MessageBox.Show(this, message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void LoadIniOverrides()
    {
        try
        {
            if (!this.TryPrepareConfig(out var iniPath) || !File.Exists(iniPath))
            {
                return;
            }

            var ini = ConfigIniSettingsStore.Load(iniPath);
            this.windowModeCheckBox.Checked = ini.Windowed;
            this.soundActiveCheckBox.Checked = ini.SoundVolume > 0;
            this.soundVolumeTrackBar.Value = Math.Clamp(ini.SoundVolume, 0, 10);
            this.volumeValueLabel.Text = $"{this.soundVolumeTrackBar.Value} / 10";
            this.musicActiveCheckBox.Checked = ini.MusicVolume > 0;
            this.musicVolumeTrackBar.Value = Math.Clamp(ini.MusicVolume, 0, 10);
            this.musicVolumeValueLabel.Text = $"{this.musicVolumeTrackBar.Value} / 10";
            this.clientLanguageComboBox.SelectedIndex = string.Equals(ini.Locale, "vi", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

            var index = FindResolutionIndex(ini.Width, ini.Height);
            if (index < 0)
            {
                // The player's own size: offer it too, so saving does not change it.
                index = this._resolutions.Count;
                this._resolutions.Add(new ClientResolution(index, Caption(ini.Width, ini.Height)));
                this.clientResolutionComboBox.DataSource = null;
                this.clientResolutionComboBox.DisplayMember = nameof(ClientResolution.Caption);
                this.clientResolutionComboBox.ValueMember = nameof(ClientResolution.Index);
                this.clientResolutionComboBox.DataSource = this._resolutions;
            }

            this.clientResolutionComboBox.SelectedIndex = index;
            this._loadedResolutionIndex = index;
            this.graphicsPresetComboBox.SelectedIndex = (int)ini.GetQualityPreset();
            this._loadedPresetIndex = this.graphicsPresetComboBox.SelectedIndex;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Keep the registry's values if config.ini is unreadable.
        }
    }
}

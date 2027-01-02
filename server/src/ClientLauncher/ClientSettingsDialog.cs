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
/// Dark-themed client settings dialog with graphics presets and <c>client.ini</c> sync.
/// </summary>
[SupportedOSPlatform("windows")]
internal partial class ClientSettingsDialog : Form
{
    private readonly string _language;
    private readonly string _iniPath;
    private Icon? _ownedIcon;
    private IntPtr _iconHandle;
    private readonly List<ClientResolution> _resolutions = [.. LauncherSettings.DefaultResolutions];
    private int _loadedResolutionIndex = -1;
    private int _loadedPresetIndex = -1;
    private string? _readError;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClientSettingsDialog"/> class.
    /// </summary>
    /// <param name="language">UI language (<c>en</c> or <c>vi</c>).</param>
    /// <param name="iniPath">Optional override path to <c>client.ini</c> (skips migration when provided; used by tests).</param>
    public ClientSettingsDialog(string language = "en", string? iniPath = null)
    {
        this._language = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase) ? "vi" : "en";
        this._iniPath = !string.IsNullOrWhiteSpace(iniPath)
            ? Path.GetFullPath(iniPath)
            : ConfigIniSettingsStore.ResolveAndMigrateConfigIniPath(
                HostProfileLoader.LauncherDirectory,
                legacyExeDirectory: Path.Combine(HostProfileLoader.LauncherDirectory, "game"),
                userConfigRoot: ServerCatalog.HasTestUserDataDirectoryOverride ? ServerCatalog.GetUserDataDirectory() : null);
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

        var isVi = string.Equals(this._language, "vi", StringComparison.OrdinalIgnoreCase);
        var autoReportCheck = new CheckBox
        {
            Name = "autoReportCheckBox",
            Text = isVi ? AutoReportPreference.LabelVi : AutoReportPreference.LabelEn,
            Checked = AutoReportPreference.IsEnabled(),
            AutoSize = true,
            ForeColor = Color.FromArgb(232, 232, 232),
            Location = new Point(16, this.ClientSize.Height - 72),
            AccessibleName = isVi ? AutoReportPreference.LabelVi : AutoReportPreference.LabelEn,
        };
        var hintToolTip = new ToolTip();
        hintToolTip.SetToolTip(autoReportCheck, isVi ? AutoReportPreference.HintVi : AutoReportPreference.HintEn);
        var lastAutoReportValue = autoReportCheck.Checked;
        var revertingAutoReport = false;
        autoReportCheck.CheckedChanged += (_, _) =>
        {
            if (revertingAutoReport)
            {
                return;
            }

            if (AutoReportPreference.TrySave(autoReportCheck.Checked))
            {
                lastAutoReportValue = autoReportCheck.Checked;
                return;
            }

            revertingAutoReport = true;
            try
            {
                autoReportCheck.Checked = lastAutoReportValue;
            }
            finally
            {
                revertingAutoReport = false;
            }

            var message = isVi ? AutoReportPreference.SaveErrorVi : AutoReportPreference.SaveErrorEn;
            var title = isVi ? AutoReportPreference.LabelVi : AutoReportPreference.LabelEn;
            if (this.WarningNotifier is not null)
            {
                this.WarningNotifier(message, title);
            }
            else
            {
                MessageBox.Show(this, message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        this.Height += 28;
        this.Controls.Add(autoReportCheck);
    }

    /// <summary>Gets or sets what shows the warning (text, title) when saving failed; a message box when null.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Action<string, string>? WarningNotifier { get; set; }

    /// <summary>Gets or sets a value indicating whether the OK button also writes the registry; tests turn it off.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool SavesRegistry { get; set; } = true;

    /// <summary>Gets the caption of the selected resolution (for tests).</summary>
    internal string? SelectedResolutionForTests => (this.clientResolutionComboBox.SelectedItem as ClientResolution)?.Caption;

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

    /// <summary>Persists settings to <c>config.ini</c> (and the registry unless skipped).</summary>
    internal void SaveAll(bool saveRegistry = false)
    {
        if (saveRegistry)
        {
            var config = new ClientSettings();
            this.SetConfig(config);
            config.Save();
        }

        this.SaveIniOverridesOrStayOpen();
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

    /// <summary>Persists current dialog values to <c>client.ini</c> (exposed for deterministic unit tests).</summary>
    /// <returns>True if they were saved.</returns>
    internal bool SaveIniOverridesForTests() => this.SaveIniOverrides();

    /// <summary>Gets current dialog INI control values (exposed for deterministic unit tests).</summary>
    internal (bool Windowed, string Locale, GraphicsQualityPreset Preset) GetIniControlValuesForTests() =>
        (
            this.windowModeCheckBox.Checked,
            this.clientLanguageComboBox.SelectedIndex == 1 ? "vi" : "en",
            this.graphicsPresetComboBox.SelectedIndex switch
            {
                0 => GraphicsQualityPreset.Low,
                2 => GraphicsQualityPreset.High,
                _ => GraphicsQualityPreset.Medium,
            });

    /// <summary>Updates dialog INI controls without touching registry state (exposed for deterministic unit tests).</summary>
    internal void SetIniControlValuesForTests(bool windowed, string locale, GraphicsQualityPreset preset)
    {
        this.windowModeCheckBox.Checked = windowed;
        this.clientLanguageComboBox.SelectedIndex = string.Equals(locale, "vi", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        this.graphicsPresetComboBox.SelectedIndex = preset switch
        {
            GraphicsQualityPreset.Low => 0,
            GraphicsQualityPreset.High => 2,
            _ => 1,
        };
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
        this.SaveAll(this.SavesRegistry);
    }

    private void SaveIniOverridesOrStayOpen()
    {
        if (!this.SaveIniOverrides())
        {
            // The player was told; keep the choices on screen, so another try is possible.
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

    private void LoadIniOverrides()
    {
        if (!File.Exists(this._iniPath))
        {
            if (!ClientSettings.HasSavedLanguage())
            {
                this.clientLanguageComboBox.SelectedIndex = string.Equals(this._language, "vi", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            }

            return;
        }

        try
        {
            var ini = ConfigIniSettingsStore.Load(this._iniPath, this._language);
            this.windowModeCheckBox.Checked = ini.Windowed;
            this.soundActiveCheckBox.Checked = ini.SoundVolume > 0;
            this.soundVolumeTrackBar.Value = Math.Clamp(ini.SoundVolume, 0, 10);
            this.volumeValueLabel.Text = $"{this.soundVolumeTrackBar.Value} / 10";
            this.musicActiveCheckBox.Checked = ini.MusicVolume > 0;
            this.musicVolumeTrackBar.Value = Math.Clamp(ini.MusicVolume, 0, 10);
            this.musicVolumeValueLabel.Text = $"{this.musicVolumeTrackBar.Value} / 10";
            this.clientLanguageComboBox.SelectedIndex = string.Equals(ini.Locale, "vi", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

            var size = string.Create(CultureInfo.InvariantCulture, $"{ini.Width}x{ini.Height}");
            var index = this._resolutions.FindIndex(r => string.Equals(r.Caption, size, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                // The player's own size: offer it too, so saving does not change it.
                index = this._resolutions.Count;
                this._resolutions.Add(new ClientResolution(index, size));
                this.clientResolutionComboBox.DataSource = null;
                this.clientResolutionComboBox.DisplayMember = nameof(ClientResolution.Caption);
                this.clientResolutionComboBox.ValueMember = nameof(ClientResolution.Index);
                this.clientResolutionComboBox.DataSource = this._resolutions;
            }

            this.clientResolutionComboBox.SelectedIndex = index;
            this._loadedResolutionIndex = index;
            this.graphicsPresetComboBox.SelectedIndex = (int)ini.GetQualityPreset();
            this._loadedPresetIndex = this.graphicsPresetComboBox.SelectedIndex;
            this._readError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The window shows defaults now, not the player's settings: they must not be saved over client.ini.
            this._readError = ex.Message;
        }
    }

    /// <summary>Writes the chosen settings to <c>client.ini</c> and tells the player when that fails.</summary>
    /// <returns>True if they were saved.</returns>
    private bool SaveIniOverrides()
    {
        if (string.IsNullOrWhiteSpace(this._iniPath))
        {
            this.WarnNotSaved("client.ini");
            return false;
        }

        if (this._readError is { } readError)
        {
            // Show the player's settings if they can be read by now; the next click on OK saves them.
            this.LoadIniOverrides();
            this.WarnNotSaved(readError);
            return false;
        }

        try
        {
            var ini = File.Exists(this._iniPath)
                ? ConfigIniSettingsStore.Load(this._iniPath)
                : new ConfigIniSettings();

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
                if (parts.Length == 2 &&
                    int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var w) &&
                    int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var h))
                {
                    ini.Width = w;
                    ini.Height = h;
                }
            }

            ConfigIniSettingsStore.Save(this._iniPath, ini);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.WarnNotSaved(ex.Message);
            return false;
        }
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
}

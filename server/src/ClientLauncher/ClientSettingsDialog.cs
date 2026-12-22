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
    private readonly string _iniPath;
    private Icon? _ownedIcon;
    private IntPtr _iconHandle;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClientSettingsDialog"/> class.
    /// </summary>
    /// <param name="language">UI language (<c>en</c> or <c>vi</c>).</param>
    /// <param name="iniPath">Optional override path to <c>config.ini</c> (used by tests).</param>
    public ClientSettingsDialog(string language = "en", string? iniPath = null)
    {
        this._language = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase) ? "vi" : "en";
        this._iniPath = string.IsNullOrWhiteSpace(iniPath)
            ? ConfigIniSettingsStore.GetConfigIniPath(HostProfileLoader.LauncherDirectory)
            : iniPath;
        this.InitializeComponent();
        this.clientResolutionComboBox.DisplayMember = nameof(ClientResolution.Caption);
        this.clientResolutionComboBox.ValueMember = nameof(ClientResolution.Index);
        this.clientResolutionComboBox.DataSource = LauncherSettings.DefaultResolutions;
        this.colorDepthComboBox.Items.AddRange(new object[]
        {
            LauncherLocalization.Get("ColorDepth16", this._language),
            LauncherLocalization.Get("ColorDepth32", this._language),
        });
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

    /// <summary>Gets a value indicating whether the native window icon handle is still live (for tests).</summary>
    internal bool HasLiveIconHandleForTests => this._iconHandle != IntPtr.Zero;

    /// <summary>Gets or sets the selected color depth index (0 = 16-bit, 1 = 32-bit) for tests.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int SelectedColorDepthIndexForTests
    {
        get => this.colorDepthComboBox.SelectedIndex;
        set => this.colorDepthComboBox.SelectedIndex = Math.Clamp(value, 0, Math.Max(0, this.colorDepthComboBox.Items.Count - 1));
    }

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
        ["ColorDepth"] = this.groupBox1.Text,
        ["ColorDepth16"] = this.colorDepthComboBox.Items.Count > 0 ? this.colorDepthComboBox.Items[0]?.ToString() ?? string.Empty : string.Empty,
        ["ColorDepth32"] = this.colorDepthComboBox.Items.Count > 1 ? this.colorDepthComboBox.Items[1]?.ToString() ?? string.Empty : string.Empty,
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
        this.groupBox1.Text = LauncherLocalization.Get("ColorDepth", this._language);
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
        this.SaveIniOverrides();
    }

    private void ReadConfig(ClientSettings clientSettings)
    {
        this.colorDepthComboBox.SelectedIndex = clientSettings.ClientColorDepth == ClientColorDepth.Bit16 ? 0 : 1;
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
        clientSettings.ClientColorDepth = (ClientColorDepth)Math.Max(0, this.colorDepthComboBox.SelectedIndex);
        clientSettings.IsMusicEnabled = this.musicActiveCheckBox.Checked;
        clientSettings.IsSoundEnabled = this.soundActiveCheckBox.Checked;
        clientSettings.VolumeLevel = this.soundVolumeTrackBar.Value;
        clientSettings.IsWindowModeActive = this.windowModeCheckBox.Checked;
        clientSettings.ResolutionIndex = Math.Max(0, this.clientResolutionComboBox.SelectedIndex);
        clientSettings.LangSelection = (ClientLanguage)Math.Max(0, this.clientLanguageComboBox.SelectedIndex);
    }

    private void LoadIniOverrides()
    {
        if (!File.Exists(this._iniPath))
        {
            return;
        }

        try
        {
            var ini = ConfigIniSettingsStore.Load(this._iniPath);
            this.colorDepthComboBox.SelectedIndex = ini.ColorDepth == 16 ? 0 : 1;
            this.windowModeCheckBox.Checked = ini.Windowed;
            this.soundActiveCheckBox.Checked = ini.SoundVolume > 0;
            this.soundVolumeTrackBar.Value = Math.Clamp(ini.SoundVolume, 0, 10);
            this.volumeValueLabel.Text = $"{this.soundVolumeTrackBar.Value} / 10";
            this.musicActiveCheckBox.Checked = ini.MusicVolume > 0;
            this.musicVolumeTrackBar.Value = Math.Clamp(ini.MusicVolume, 0, 10);
            this.musicVolumeValueLabel.Text = $"{this.musicVolumeTrackBar.Value} / 10";
            this.clientLanguageComboBox.SelectedIndex = string.Equals(ini.Locale, "vi", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

            var idx = 0;
            foreach (var res in LauncherSettings.DefaultResolutions)
            {
                if (res.Caption.Contains($"{ini.Width}x{ini.Height}", StringComparison.OrdinalIgnoreCase))
                {
                    this.clientResolutionComboBox.SelectedIndex = idx;
                    break;
                }

                idx++;
            }

            this.graphicsPresetComboBox.SelectedIndex = (int)ini.GetQualityPreset();
        }
        catch (Exception)
        {
            // Keep registry defaults if config.ini is unreadable.
        }
    }

    private void SaveIniOverrides()
    {
        try
        {
            var ini = File.Exists(this._iniPath)
                ? ConfigIniSettingsStore.Load(this._iniPath)
                : new ConfigIniSettings();

            ini.ColorDepth = this.colorDepthComboBox.SelectedIndex == 0 ? 16 : 32;
            ini.Windowed = this.windowModeCheckBox.Checked;
            ini.SoundVolume = this.soundActiveCheckBox.Checked ? this.soundVolumeTrackBar.Value : 0;
            ini.MusicVolume = this.musicActiveCheckBox.Checked ? this.musicVolumeTrackBar.Value : 0;
            ini.Locale = this.clientLanguageComboBox.SelectedIndex == 1 ? "vi" : "en";
            ini.ApplyQualityPreset((GraphicsQualityPreset)Math.Clamp(this.graphicsPresetComboBox.SelectedIndex, 0, 2));

            if (this.clientResolutionComboBox.SelectedItem is ClientResolution res)
            {
                var parts = res.Caption.Split('x');
                if (parts.Length == 2 && int.TryParse(parts[0].Trim(), out var w) && int.TryParse(parts[1].Trim(), out var h))
                {
                    ini.Width = w;
                    ini.Height = h;
                }
            }

            ConfigIniSettingsStore.Save(this._iniPath, ini);
        }
        catch (Exception)
        {
            // Non-fatal if config.ini is read-only.
        }
    }
}

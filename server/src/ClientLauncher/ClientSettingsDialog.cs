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

/// <summary>
/// Dark-themed client settings dialog with graphics presets and <c>config.ini</c> sync.
/// </summary>
[SupportedOSPlatform("windows")]
internal partial class ClientSettingsDialog : Form
{
    private readonly string _language;
    private readonly string? _configPath;
    private readonly string? _legacyClientDir;
    private Icon? _ownedIcon;
    private IntPtr _iconHandle;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClientSettingsDialog"/> class.
    /// </summary>
    /// <param name="language">UI language (<c>en</c> or <c>vi</c>).</param>
    /// <param name="configPath">Optional per-user <c>config.ini</c> override (defaults to <see cref="LauncherPaths.UserConfigPath"/>).</param>
    /// <param name="legacyClientDir">Optional legacy client directory used for one-time migration.</param>
    public ClientSettingsDialog(string language = "en", string? configPath = null, string? legacyClientDir = null)
    {
        this._language = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase) ? "vi" : "en";
        this._configPath = configPath;
        this._legacyClientDir = legacyClientDir;
        this.InitializeComponent();
        this.clientResolutionComboBox.DisplayMember = nameof(ClientResolution.Caption);
        this.clientResolutionComboBox.ValueMember = nameof(ClientResolution.Index);
        this.clientResolutionComboBox.DataSource = LauncherSettings.DefaultResolutions;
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

    private void SaveButtonClick(object? sender, EventArgs e)
    {
        var config = new ClientSettings();
        this.SetConfig(config);
        config.Save();
        this.SaveIniOverrides();
    }

    private void ReadConfig(ClientSettings clientSettings)
    {
        this.colorDepthComboBox.SelectedIndex = clientSettings.ClientColorDepth == 0 ? 1 : 1;
        this.musicActiveCheckBox.Checked = clientSettings.IsMusicEnabled;
        this.soundActiveCheckBox.Checked = clientSettings.IsSoundEnabled;
        this.soundVolumeTrackBar.Value = Math.Clamp(clientSettings.VolumeLevel, 0, 10);
        this.volumeValueLabel.Text = $"{this.soundVolumeTrackBar.Value} / 10";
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

    internal static void ApplyIniUpdates(
        string iniPath,
        IReadOnlyDictionary<string, (string Section, string Value)> updates)
    {
        var lines = File.Exists(iniPath)
            ? File.ReadAllLines(iniPath).ToList()
            : new List<string>();
        var applied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < lines.Count; i++)
        {
            var eq = lines[i].IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0)
            {
                continue;
            }

            var key = lines[i][..eq].Trim();
            if (updates.TryGetValue(key, out var entry))
            {
                lines[i] = $"{key}={entry.Value}";
                applied.Add(key);
            }
        }

        foreach (var (key, entry) in updates)
        {
            if (applied.Contains(key))
            {
                continue;
            }

            var sectionHeader = $"[{entry.Section}]";
            var sectionIndex = lines.FindIndex(l =>
                string.Equals(l.Trim(), sectionHeader, StringComparison.OrdinalIgnoreCase));
            if (sectionIndex >= 0)
            {
                lines.Insert(sectionIndex + 1, $"{key}={entry.Value}");
            }
            else
            {
                if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1]))
                {
                    lines.Add(string.Empty);
                }

                lines.Add(sectionHeader);
                lines.Add($"{key}={entry.Value}");
            }
        }

        var parent = Path.GetDirectoryName(iniPath);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        File.WriteAllLines(iniPath, lines);
    }

    private void LoadIniOverrides()
    {
        string iniPath;
        try
        {
            iniPath = LauncherPaths.EnsureUserConfigSeeded(
                this._legacyClientDir ?? HostProfileLoader.LauncherDirectory,
                this._configPath);
        }
        catch (Exception)
        {
            return;
        }

        if (!File.Exists(iniPath))
        {
            return;
        }

        try
        {
            int? width = null;
            int? height = null;
            var enhanced = true;
            var dynamicLights = true;
            var postProcessing = true;
            foreach (var raw in File.ReadAllLines(iniPath))
            {
                var line = raw.Trim();
                var eq = line.IndexOf('=', StringComparison.Ordinal);
                if (eq <= 0)
                {
                    continue;
                }

                var key = line[..eq].Trim();
                var val = line[(eq + 1)..].Trim();
                if (string.Equals(key, "Width", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var w))
                {
                    width = w;
                }
                else if (string.Equals(key, "Height", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var h))
                {
                    height = h;
                }
                else if (string.Equals(key, "Windowed", StringComparison.OrdinalIgnoreCase))
                {
                    this.windowModeCheckBox.Checked = val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase);
                }
                else if (string.Equals(key, "SoundVolume", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sv))
                {
                    this.soundActiveCheckBox.Checked = sv > 0;
                    this.soundVolumeTrackBar.Value = Math.Clamp(sv, 0, 10);
                }
                else if (string.Equals(key, "MusicVolume", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mv))
                {
                    this.musicActiveCheckBox.Checked = mv > 0;
                }
                else if (string.Equals(key, "Locale", StringComparison.OrdinalIgnoreCase))
                {
                    this.clientLanguageComboBox.SelectedIndex = string.Equals(val, "vi", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                }
                else if (string.Equals(key, "EnhancedLighting", StringComparison.OrdinalIgnoreCase))
                {
                    enhanced = val == "1";
                }
                else if (string.Equals(key, "DynamicLights", StringComparison.OrdinalIgnoreCase))
                {
                    dynamicLights = val == "1";
                }
                else if (string.Equals(key, "PostProcessing", StringComparison.OrdinalIgnoreCase))
                {
                    postProcessing = val == "1";
                }
            }

            if (width.HasValue && height.HasValue)
            {
                var idx = 0;
                foreach (var res in LauncherSettings.DefaultResolutions)
                {
                    if (res.Caption.Contains($"{width.Value}x{height.Value}", StringComparison.OrdinalIgnoreCase))
                    {
                        this.clientResolutionComboBox.SelectedIndex = idx;
                        break;
                    }

                    idx++;
                }
            }

            this.graphicsPresetComboBox.SelectedIndex = !enhanced && !dynamicLights ? 0 : postProcessing && enhanced ? 2 : 1;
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
            var iniPath = LauncherPaths.EnsureUserConfigSeeded(
                this._legacyClientDir ?? HostProfileLoader.LauncherDirectory,
                this._configPath);
            var preset = Math.Clamp(this.graphicsPresetComboBox.SelectedIndex, 0, 2);
            var (enhanced, dynamicLights, post) = preset switch
            {
                0 => ("0", "0", "0"),
                2 => ("1", "1", "1"),
                _ => ("1", "1", "0"),
            };

            var updates = new Dictionary<string, (string Section, string Value)>(StringComparer.OrdinalIgnoreCase)
            {
                ["Windowed"] = ("Window", this.windowModeCheckBox.Checked ? "1" : "0"),
                ["SoundVolume"] = ("Audio", (this.soundActiveCheckBox.Checked ? this.soundVolumeTrackBar.Value : 0).ToString(CultureInfo.InvariantCulture)),
                ["MusicVolume"] = ("Audio", (this.musicActiveCheckBox.Checked ? this.soundVolumeTrackBar.Value : 0).ToString(CultureInfo.InvariantCulture)),
                ["Locale"] = ("UI", this.clientLanguageComboBox.SelectedIndex == 1 ? "vi" : "en"),
                ["EnhancedLighting"] = ("Render", enhanced),
                ["DynamicLights"] = ("Render", dynamicLights),
                ["PostProcessing"] = ("Render", post),
            };

            if (this.clientResolutionComboBox.SelectedItem is ClientResolution res)
            {
                var parts = res.Caption.Split('x');
                if (parts.Length == 2 && int.TryParse(parts[0].Trim(), out var w) && int.TryParse(parts[1].Trim(), out var h))
                {
                    updates["Width"] = ("Window", w.ToString(CultureInfo.InvariantCulture));
                    updates["Height"] = ("Window", h.ToString(CultureInfo.InvariantCulture));
                }
            }

            ApplyIniUpdates(iniPath, updates);
        }
        catch (Exception)
        {
            // Non-fatal if config.ini is read-only.
        }
    }
}

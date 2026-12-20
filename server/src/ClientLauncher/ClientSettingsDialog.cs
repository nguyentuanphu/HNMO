// <copyright file="ClientSettingsDialog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Windows.Forms;

/// <summary>
/// Dark-themed client settings dialog with graphics presets and <c>config.ini</c> sync.
/// </summary>
[SupportedOSPlatform("windows")]
internal partial class ClientSettingsDialog : Form
{
    private static readonly ConcurrentDictionary<string, object> IniPathLocks = new(StringComparer.OrdinalIgnoreCase);
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private readonly string _language;
    private readonly string? _configPath;
    private readonly string? _legacyClientDir;
    private int? _loadedMusicVolume;
    private bool _volumeChangedByUser;
    private bool _isLoaded;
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
        this._configPath = string.IsNullOrWhiteSpace(configPath)
            ? null
            : LauncherPaths.NormalizeExplicitConfigPath(configPath, nameof(configPath));
        this._legacyClientDir = string.IsNullOrWhiteSpace(legacyClientDir) ? null : legacyClientDir.Trim();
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
        this._isLoaded = true;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Action<string, string>? WarningNotifier { get; set; }

    internal string? LastSaveWarningForTests { get; private set; }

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
        if (this._isLoaded)
        {
            this._volumeChangedByUser = true;
        }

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

    internal static int FindResolutionIndex(int width, int height)
    {
        var targetCaption = $"{width.ToString(CultureInfo.InvariantCulture)}x{height.ToString(CultureInfo.InvariantCulture)}";
        var idx = 0;
        foreach (var res in LauncherSettings.DefaultResolutions)
        {
            if (string.Equals(res.Caption.Trim(), targetCaption, StringComparison.OrdinalIgnoreCase))
            {
                return idx;
            }

            idx++;
        }

        return -1;
    }

    internal static int ResolveMusicVolumeToSave(
        bool musicEnabled,
        int sliderValue,
        int? loadedMusicVolume,
        bool volumeChangedByUser)
    {
        if (!musicEnabled)
        {
            return 0;
        }

        if (!volumeChangedByUser && loadedMusicVolume is > 0)
        {
            return Math.Clamp(loadedMusicVolume.Value, 1, 10);
        }

        if (sliderValue > 0 || volumeChangedByUser)
        {
            return Math.Clamp(sliderValue, 0, 10);
        }

        return 5;
    }

    internal static void ApplyIniUpdates(
        string iniPath,
        IReadOnlyDictionary<string, (string Section, string Value)> updates)
    {
        var fullIniPath = LauncherPaths.NormalizeExplicitConfigPath(iniPath, nameof(iniPath));
        var normalizedUpdates = new Dictionary<string, (string Section, string Value)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (rawKey, entry) in updates)
        {
            ValidateIniEntry(rawKey, entry.Section, entry.Value);
            normalizedUpdates[rawKey.Trim()] = (entry.Section.Trim(), entry.Value);
        }

        var pathLock = IniPathLocks.GetOrAdd(fullIniPath, static _ => new object());
        lock (pathLock)
        {
            // Reads and writes UTF-8 (no BOM). Legacy ANSI-only INI files containing non-UTF-8
            // bytes may decode with replacement characters on non-ASCII values; standard keys are ASCII.
            var lines = File.Exists(fullIniPath)
                ? File.ReadAllLines(fullIniPath).ToList()
                : new List<string>();
            var applied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string? currentSection = null;

            for (var i = 0; i < lines.Count; i++)
            {
                var trimmed = lines[i].Trim();
                if (trimmed.Length == 0 || trimmed[0] == ';' || trimmed[0] == '#')
                {
                    continue;
                }

                if (TryParseSectionHeader(trimmed, out var header))
                {
                    currentSection = header;
                    continue;
                }

                var eq = trimmed.IndexOf('=', StringComparison.Ordinal);
                if (eq <= 0 || currentSection is null)
                {
                    continue;
                }

                var key = trimmed[..eq].Trim();
                if (normalizedUpdates.TryGetValue(key, out var entry)
                    && string.Equals(currentSection, entry.Section, StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = $"{key}={entry.Value}";
                    applied.Add(key);
                }
            }

            foreach (var (key, entry) in normalizedUpdates)
            {
                if (applied.Contains(key))
                {
                    continue;
                }

                var targetSection = entry.Section;
                var sectionIndex = -1;
                for (var i = 0; i < lines.Count; i++)
                {
                    if (TryParseSectionHeader(lines[i], out var header)
                        && string.Equals(header, targetSection, StringComparison.OrdinalIgnoreCase))
                    {
                        sectionIndex = i;
                        break;
                    }
                }

                if (sectionIndex >= 0)
                {
                    var insertIndex = sectionIndex + 1;
                    while (insertIndex < lines.Count && !TryParseSectionHeader(lines[insertIndex], out _))
                    {
                        insertIndex++;
                    }

                    while (insertIndex > sectionIndex + 1 && string.IsNullOrWhiteSpace(lines[insertIndex - 1]))
                    {
                        insertIndex--;
                    }

                    lines.Insert(insertIndex, $"{key}={entry.Value}");
                }
                else
                {
                    if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1]))
                    {
                        lines.Add(string.Empty);
                    }

                    lines.Add($"[{targetSection}]");
                    lines.Add($"{key}={entry.Value}");
                }
            }

            var parent = Path.GetDirectoryName(fullIniPath);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            var tempDir = string.IsNullOrEmpty(parent) ? Directory.GetCurrentDirectory() : parent;
            var tempPath = Path.Combine(tempDir, $".{Path.GetFileName(fullIniPath)}.{Guid.NewGuid():N}.tmp");
            try
            {
                using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                using (var writer = new StreamWriter(fs, Utf8NoBom))
                {
                    foreach (var line in lines)
                    {
                        writer.WriteLine(line);
                    }

                    writer.Flush();
                    fs.Flush(flushToDisk: true);
                }

                if (File.Exists(fullIniPath))
                {
                    File.Replace(tempPath, fullIniPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                }
                else
                {
                    try
                    {
                        File.Move(tempPath, fullIniPath, overwrite: false);
                    }
                    catch (IOException) when (File.Exists(fullIniPath))
                    {
                        File.Replace(tempPath, fullIniPath, destinationBackupFileName: null, ignoreMetadataErrors: true);
                    }
                }
            }
            catch
            {
                TryDeleteFile(tempPath);
                throw;
            }
        }
    }

    internal static IniSettingsOverrides ReadIniOverrides(string iniPath)
    {
        int? width = null;
        int? height = null;
        bool? windowed = null;
        int? soundVolume = null;
        int? musicVolume = null;
        string? locale = null;
        bool? enhanced = null;
        bool? dynamicLights = null;
        bool? postProcessing = null;
        string? currentSection = null;

        foreach (var raw in File.ReadAllLines(iniPath))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == ';' || line[0] == '#')
            {
                continue;
            }

            if (TryParseSectionHeader(line, out var header))
            {
                currentSection = header;
                continue;
            }

            var eq = line.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0 || currentSection is null)
            {
                continue;
            }

            var key = line[..eq].Trim();
            var val = line[(eq + 1)..].Trim();
            if (string.Equals(currentSection, "Window", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(key, "Width", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var w))
                {
                    width = w;
                }
                else if (string.Equals(key, "Height", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var h))
                {
                    height = h;
                }
                else if (string.Equals(key, "Windowed", StringComparison.OrdinalIgnoreCase))
                {
                    windowed = val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase);
                }
            }
            else if (string.Equals(currentSection, "Audio", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(key, "SoundVolume", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sv))
                {
                    soundVolume = sv;
                }
                else if (string.Equals(key, "MusicVolume", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mv))
                {
                    musicVolume = mv;
                }
            }
            else if (string.Equals(currentSection, "UI", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(key, "Locale", StringComparison.OrdinalIgnoreCase))
                {
                    locale = val;
                }
            }
            else if (string.Equals(currentSection, "Render", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(key, "EnhancedLighting", StringComparison.OrdinalIgnoreCase))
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
        }

        return new IniSettingsOverrides(
            width,
            height,
            windowed,
            soundVolume,
            musicVolume,
            locale,
            enhanced,
            dynamicLights,
            postProcessing);
    }

    private static bool ContainsIniLineBreakOrNull(string text) =>
        text.IndexOfAny(['\r', '\n', '\0']) >= 0;

    private static void ValidateIniEntry(string key, string section, string value)
    {
        if (string.IsNullOrWhiteSpace(key) || ContainsIniLineBreakOrNull(key) || key.Contains('=', StringComparison.Ordinal))
        {
            throw new ArgumentException("INI key must be non-empty and must not contain '=', CR, LF, or NUL.", nameof(key));
        }

        if (string.IsNullOrWhiteSpace(section)
            || ContainsIniLineBreakOrNull(section)
            || section.Contains('[', StringComparison.Ordinal)
            || section.Contains(']', StringComparison.Ordinal))
        {
            throw new ArgumentException("INI section must be non-empty and must not contain '[', ']', CR, LF, or NUL.", nameof(section));
        }

        if (value is null || ContainsIniLineBreakOrNull(value))
        {
            throw new ArgumentException("INI value must not be null or contain CR, LF, or NUL.", nameof(value));
        }
    }

    private static bool TryParseSectionHeader(string rawLine, out string sectionName)
    {
        var trimmed = rawLine.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '[' && trimmed[^1] == ']')
        {
            sectionName = trimmed[1..^1].Trim();
            return true;
        }

        sectionName = string.Empty;
        return false;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup for temporary files.
        }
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return;
        }

        if (!File.Exists(iniPath))
        {
            return;
        }

        try
        {
            var overrides = ReadIniOverrides(iniPath);
            if (overrides.Windowed.HasValue)
            {
                this.windowModeCheckBox.Checked = overrides.Windowed.Value;
            }

            if (overrides.SoundVolume.HasValue)
            {
                var sv = overrides.SoundVolume.Value;
                this.soundActiveCheckBox.Checked = sv > 0;
                this.soundVolumeTrackBar.Value = Math.Clamp(sv, 0, 10);
                this.volumeValueLabel.Text = $"{this.soundVolumeTrackBar.Value} / 10";
            }

            if (overrides.MusicVolume.HasValue)
            {
                this._loadedMusicVolume = overrides.MusicVolume.Value;
                this.musicActiveCheckBox.Checked = overrides.MusicVolume.Value > 0;
            }

            if (overrides.Locale is not null)
            {
                this.clientLanguageComboBox.SelectedIndex = string.Equals(overrides.Locale, "vi", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            }

            if (overrides.Width.HasValue && overrides.Height.HasValue)
            {
                var matchedIdx = FindResolutionIndex(overrides.Width.Value, overrides.Height.Value);
                if (matchedIdx >= 0)
                {
                    this.clientResolutionComboBox.SelectedIndex = matchedIdx;
                }
            }

            var enhanced = overrides.EnhancedLighting ?? true;
            var dynamicLights = overrides.DynamicLights ?? true;
            var postProcessing = overrides.PostProcessing ?? true;
            this.graphicsPresetComboBox.SelectedIndex = !enhanced && !dynamicLights ? 0 : postProcessing && enhanced ? 2 : 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            // Keep registry defaults if config.ini is unreadable.
        }
    }

    internal bool SaveIniOverrides()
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

            var musicVolume = ResolveMusicVolumeToSave(
                this.musicActiveCheckBox.Checked,
                this.soundVolumeTrackBar.Value,
                this._loadedMusicVolume,
                this._volumeChangedByUser);

            var updates = new Dictionary<string, (string Section, string Value)>(StringComparer.OrdinalIgnoreCase)
            {
                ["Windowed"] = ("Window", this.windowModeCheckBox.Checked ? "1" : "0"),
                ["SoundVolume"] = ("Audio", (this.soundActiveCheckBox.Checked ? this.soundVolumeTrackBar.Value : 0).ToString(CultureInfo.InvariantCulture)),
                ["MusicVolume"] = ("Audio", musicVolume.ToString(CultureInfo.InvariantCulture)),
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
            this._loadedMusicVolume = musicVolume;
            this.LastSaveWarningForTests = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            var title = LauncherLocalization.Get("SettingsSaveWarningTitle", this._language);
            var message = string.Format(
                CultureInfo.CurrentCulture,
                LauncherLocalization.Get("SettingsSaveWarningBody", this._language),
                ex.Message);
            this.LastSaveWarningForTests = message;
            if (this.WarningNotifier is { } notifier)
            {
                notifier(message, title);
            }
            else
            {
                MessageBox.Show(this, message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            return false;
        }
    }

    internal sealed record IniSettingsOverrides(
        int? Width,
        int? Height,
        bool? Windowed,
        int? SoundVolume,
        int? MusicVolume,
        string? Locale,
        bool? EnhancedLighting,
        bool? DynamicLights,
        bool? PostProcessing);
}

// <copyright file="SettingsWindow.axaml.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs;

using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using HNMO.ClientLauncher.Core;

/// <summary>
/// Options dialog editing resolution, windowed/fullscreen, graphics preset, audio, and game language in <c>client.ini</c>.
/// </summary>
public sealed partial class SettingsWindow : Window
{
    private readonly string _clientRoot;
    private readonly string _iniPath;
    private readonly LauncherLanguage _uiLanguage;
    private readonly ConfigIniSettings _iniSettings;
    private readonly ClientSettings _clientSettings;
    private readonly bool _isWritable;

    private readonly ComboBox? _resolutionCombo;
    private readonly CheckBox? _windowedCheckBox;
    private readonly ComboBox? _graphicsCombo;
    private readonly ComboBox? _languageCombo;
    private readonly CheckBox? _soundCheckBox;
    private readonly CheckBox? _musicCheckBox;
    private readonly Slider? _volumeSlider;
    private readonly TextBlock? _volumeValueText;

    /// <summary>
    /// Initializes a new instance of the <see cref="SettingsWindow"/> class for XAML designer use.
    /// </summary>
    public SettingsWindow()
        : this(HostProfileLoader.ResolveClientDataDirectory(), LauncherLanguage.English, new ClientSettings())
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SettingsWindow"/> class.
    /// </summary>
    /// <param name="clientRoot">Resolved client directory containing <c>config.ini</c>.</param>
    /// <param name="uiLanguage">Current launcher UI language.</param>
    /// <param name="clientSettings">Launcher settings tracking mute restore volumes.</param>
    public SettingsWindow(string clientRoot, LauncherLanguage uiLanguage, ClientSettings clientSettings)
    {
        this.InitializeComponent();
        this._clientRoot = clientRoot;
        this._uiLanguage = uiLanguage;
        this._clientSettings = clientSettings;

        this._iniPath = ConfigIniSettingsStore.ResolveAndMigrateConfigIniPath(
            clientRoot,
            legacyExeDirectory: System.IO.Path.Combine(clientRoot, "HNMO-game.app", "Contents", "MacOS"));
        this._iniSettings = ConfigIniSettingsStore.Load(this._iniPath);
        this._isWritable = ConfigIniSettingsStore.IsConfigFileWritable(this._iniPath);

        this.Title = LauncherLocalization.Get("SettingsTitle", uiLanguage);

        this._resolutionCombo = this.FindControl<ComboBox>("ResolutionCombo");
        this._windowedCheckBox = this.FindControl<CheckBox>("WindowedCheckBox");
        this._graphicsCombo = this.FindControl<ComboBox>("GraphicsCombo");
        this._languageCombo = this.FindControl<ComboBox>("LanguageCombo");
        this._soundCheckBox = this.FindControl<CheckBox>("SoundCheckBox");
        this._musicCheckBox = this.FindControl<CheckBox>("MusicCheckBox");
        this._volumeSlider = this.FindControl<Slider>("VolumeSlider");
        this._volumeValueText = this.FindControl<TextBlock>("VolumeValueText");

        this.PopulateLabels();
        this.PopulateControls();

        if (this.FindControl<Button>("CancelButton") is { } cancel)
        {
            cancel.Click += (_, _) => this.Close(false);
        }

        if (this.FindControl<Button>("SaveButton") is { } save)
        {
            save.IsEnabled = this._isWritable;
            save.Click += (_, _) => this.SaveAndClose();
        }
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private void PopulateLabels()
    {
        this.SetText("ResolutionLabel", LauncherLocalization.Get("SettingsResolution", this._uiLanguage));
        this.SetText("WindowModeLabel", LauncherLocalization.Get("SettingsWindowMode", this._uiLanguage));
        this.SetText("GraphicsLabel", LauncherLocalization.Get("SettingsGraphicsPreset", this._uiLanguage));
        this.SetText("LanguageLabel", LauncherLocalization.Get("SettingsLanguage", this._uiLanguage));
        this.SetText("VolumeLabel", LauncherLocalization.Get("SettingsVolume", this._uiLanguage));
        this.SetText("ClientFolderLabel", LauncherLocalization.Get("SettingsClientFolder", this._uiLanguage));

        if (this.FindControl<Button>("CancelButton") is { } cancel)
        {
            cancel.Content = LauncherLocalization.Get("SettingsCancel", this._uiLanguage);
        }

        if (this.FindControl<Button>("SaveButton") is { } save)
        {
            save.Content = LauncherLocalization.Get("SettingsSave", this._uiLanguage);
        }

        if (this.FindControl<Border>("ReadOnlyWarningBanner") is { } banner &&
            this.FindControl<TextBlock>("ReadOnlyWarningText") is { } warningText)
        {
            banner.IsVisible = !this._isWritable;
            warningText.Text = LauncherLocalization.Get("SettingsReadOnlyWarning", this._uiLanguage);
        }

        if (this.FindControl<TextBox>("ClientFolderBox") is { } folderBox)
        {
            folderBox.Text = this._clientRoot;
        }
    }

    private void PopulateControls()
    {
        if (this._resolutionCombo is not null)
        {
            var items = new List<string>();
            var selectedIdx = 2; // 1280x720 default
            for (var i = 0; i < ConfigIniSettingsStore.StandardResolutions.Length; i++)
            {
                var (w, h) = ConfigIniSettingsStore.StandardResolutions[i];
                items.Add($"{w} x {h}");
                if (w == this._iniSettings.Width && h == this._iniSettings.Height)
                {
                    selectedIdx = i;
                }
            }

            this._resolutionCombo.ItemsSource = items;
            this._resolutionCombo.SelectedIndex = selectedIdx;
        }

        if (this._windowedCheckBox is not null)
        {
            this._windowedCheckBox.Content = LauncherLocalization.Get("SettingsWindowed", this._uiLanguage);
            this._windowedCheckBox.IsChecked = this._iniSettings.Windowed;
        }

        if (this._graphicsCombo is not null)
        {
            this._graphicsCombo.ItemsSource = new[]
            {
                LauncherLocalization.Get("PresetLow", this._uiLanguage),
                LauncherLocalization.Get("PresetMedium", this._uiLanguage),
                LauncherLocalization.Get("PresetHigh", this._uiLanguage),
            };
            this._graphicsCombo.SelectedIndex = this._iniSettings.GetQualityPreset() switch
            {
                GraphicsQualityPreset.Low => 0,
                GraphicsQualityPreset.Medium => 1,
                _ => 2,
            };
        }

        if (this._languageCombo is not null)
        {
            this._languageCombo.ItemsSource = new[] { "English (en)", "Tiếng Việt (vi)" };
            this._languageCombo.SelectedIndex =
                string.Equals(this._iniSettings.Locale, "vi", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        }

        if (this._soundCheckBox is not null)
        {
            this._soundCheckBox.Content = LauncherLocalization.Get("SettingsSound", this._uiLanguage);
            this._soundCheckBox.IsChecked = this._iniSettings.SoundVolume > 0;
        }

        if (this._musicCheckBox is not null)
        {
            this._musicCheckBox.Content = LauncherLocalization.Get("SettingsMusic", this._uiLanguage);
            this._musicCheckBox.IsChecked = this._iniSettings.MusicVolume > 0;
        }

        var sliderVol = Math.Max(this._iniSettings.SoundVolume, this._iniSettings.MusicVolume);
        if (sliderVol == 0)
        {
            sliderVol = Math.Clamp(Math.Max(this._clientSettings.LastAudibleSoundVolume, this._clientSettings.LastAudibleMusicVolume), 1, 10);
        }

        if (this._volumeSlider is not null)
        {
            this._volumeSlider.Value = sliderVol;
            this._volumeSlider.ValueChanged += (_, args) =>
            {
                if (this._volumeValueText is not null)
                {
                    this._volumeValueText.Text = ((int)Math.Round(args.NewValue)).ToString(CultureInfo.InvariantCulture);
                }
            };
        }

        if (this._volumeValueText is not null)
        {
            this._volumeValueText.Text = sliderVol.ToString(CultureInfo.InvariantCulture);
        }
    }

    private void SaveAndClose()
    {
        if (this._resolutionCombo is not null &&
            this._resolutionCombo.SelectedIndex >= 0 &&
            this._resolutionCombo.SelectedIndex < ConfigIniSettingsStore.StandardResolutions.Length)
        {
            var (w, h) = ConfigIniSettingsStore.StandardResolutions[this._resolutionCombo.SelectedIndex];
            this._iniSettings.Width = w;
            this._iniSettings.Height = h;
        }

        if (this._windowedCheckBox is not null)
        {
            this._iniSettings.Windowed = this._windowedCheckBox.IsChecked ?? true;
        }

        if (this._graphicsCombo is not null)
        {
            this._iniSettings.ApplyQualityPreset(this._graphicsCombo.SelectedIndex switch
            {
                0 => GraphicsQualityPreset.Low,
                1 => GraphicsQualityPreset.Medium,
                _ => GraphicsQualityPreset.High,
            });
        }

        if (this._languageCombo is not null)
        {
            this._iniSettings.Locale = this._languageCombo.SelectedIndex == 1 ? "vi" : "en";
        }

        var chosenVolume = this._volumeSlider is not null ? Math.Clamp((int)Math.Round(this._volumeSlider.Value), 0, 10) : 10;
        var audibleVolume = Math.Max(1, chosenVolume);
        this._clientSettings.LastAudibleSoundVolume = audibleVolume;
        this._clientSettings.LastAudibleMusicVolume = audibleVolume;

        this._iniSettings.SoundVolume = (this._soundCheckBox?.IsChecked ?? true) ? chosenVolume : 0;
        this._iniSettings.MusicVolume = (this._musicCheckBox?.IsChecked ?? true) ? chosenVolume : 0;

        ConfigIniSettingsStore.Save(this._iniPath, this._iniSettings);
        ClientSettings.Save(this._clientSettings);
        this.Close(true);
    }

    private void SetText(string controlName, string text)
    {
        if (this.FindControl<TextBlock>(controlName) is { } tb)
        {
            tb.Text = text;
        }
    }
}

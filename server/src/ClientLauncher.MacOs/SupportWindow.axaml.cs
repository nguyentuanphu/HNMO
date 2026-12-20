// <copyright file="SupportWindow.axaml.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using HNMO.ClientLauncher.Core;

/// <summary>
/// Support dialog offering integrity repair, redacted report export, community links,
/// macOS Gatekeeper guidance, and optional Keychain fallback credential management.
/// </summary>
public sealed partial class SupportWindow : Window
{
    private readonly string _clientRoot;
    private readonly LauncherLanguage _uiLanguage;
    private readonly SavedServerEntry? _server;
    private readonly IReadOnlyList<SavedServerEntry> _servers;
    private readonly ICredentialStore _credentialStore;
    private readonly Func<Task<string>> _onRepairRequested;
    private readonly Func<string> _onExportReportRequested;

    private readonly TextBlock? _feedbackText;
    private readonly TextBox? _userBox;
    private readonly TextBox? _passwordBox;
    private readonly CheckBox? _rememberCheckBox;

    /// <summary>
    /// Initializes a new instance of the <see cref="SupportWindow"/> class for XAML designer use.
    /// </summary>
    public SupportWindow()
        : this(
            HostProfileLoader.ResolveClientDataDirectory(),
            LauncherLanguage.English,
            null,
            Array.Empty<SavedServerEntry>(),
            new MacOsCredentialStore(),
            () => Task.FromResult("OK"),
            () => string.Empty)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SupportWindow"/> class.
    /// </summary>
    /// <param name="clientRoot">Resolved client directory.</param>
    /// <param name="uiLanguage">Active UI language.</param>
    /// <param name="server">Currently selected server, if any.</param>
    /// <param name="servers">All saved servers for report generation.</param>
    /// <param name="credentialStore">Keychain credential store.</param>
    /// <param name="onRepairRequested">Repair callback returning human-readable result message.</param>
    /// <param name="onExportReportRequested">Report export callback returning archive path.</param>
    public SupportWindow(
        string clientRoot,
        LauncherLanguage uiLanguage,
        SavedServerEntry? server,
        IReadOnlyList<SavedServerEntry> servers,
        ICredentialStore credentialStore,
        Func<Task<string>> onRepairRequested,
        Func<string> onExportReportRequested)
    {
        this.InitializeComponent();
        this._clientRoot = clientRoot;
        this._uiLanguage = uiLanguage;
        this._server = server;
        this._servers = servers;
        this._credentialStore = credentialStore;
        this._onRepairRequested = onRepairRequested;
        this._onExportReportRequested = onExportReportRequested;

        this._feedbackText = this.FindControl<TextBlock>("ActionFeedbackText");
        this._userBox = this.FindControl<TextBox>("AccountUserBox");
        this._passwordBox = this.FindControl<TextBox>("AccountPasswordBox");
        this._rememberCheckBox = this.FindControl<CheckBox>("RememberCredsCheckBox");

        this.Title = LauncherLocalization.Get("SupportTitle", uiLanguage);
        this.PopulateUi();
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private void PopulateUi()
    {
        if (this.FindControl<Button>("RepairButton") is { } repairBtn)
        {
            repairBtn.Content = LauncherLocalization.Get("SupportRepairFiles", this._uiLanguage);
            repairBtn.Click += (_, _) => _ = this.RunRepairAsync(repairBtn);
        }

        if (this.FindControl<Button>("ReportButton") is { } reportBtn)
        {
            reportBtn.Content = LauncherLocalization.Get("SupportReportProblem", this._uiLanguage);
            reportBtn.Click += (_, _) => this.RunExportReport();
        }

        if (this.FindControl<TextBlock>("LinksHeaderText") is { } linksHdr)
        {
            linksHdr.Text = LauncherLocalization.Get("SupportCommunityLinks", this._uiLanguage);
        }

        if (this.FindControl<TextBlock>("GatekeeperTipText") is { } tipText)
        {
            tipText.Text = LauncherLocalization.Get("SupportMacGatekeeperTip", this._uiLanguage);
        }

        this.PopulateCommunityLinks();
        this.PopulateCredentialSection();
    }

    private void PopulateCommunityLinks()
    {
        var panel = this.FindControl<WrapPanel>("LinksPanel");
        var card = this.FindControl<Border>("LinksCard");
        if (panel is null || card is null)
        {
            return;
        }

        panel.Children.Clear();
        var links = new List<(string Label, string? Url)>
        {
            ("Website", this._server?.WebsiteUrl),
            ("Discord", this._server?.SupportLinks?.DiscordUrl),
            ("Facebook", this._server?.SupportLinks?.FacebookUrl),
            ("Register", this._server?.SupportLinks?.RegisterUrl),
            ("Support", this._server?.SupportLinks?.SupportUrl),
        };

        foreach (var (label, url) in links)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            var btn = new Button
            {
                Content = label,
                Classes = { "secondary" },
            };
            btn.Click += (_, _) => _ = ExternalBrowserOpener.TryOpen(url);
            panel.Children.Add(btn);
        }

        card.IsVisible = panel.Children.Count > 0;
    }

    private void PopulateCredentialSection()
    {
        if (this.FindControl<Expander>("PasswordFallbackExpander") is { } exp)
        {
            exp.Header = LauncherLocalization.Get("SupportAccountFallback", this._uiLanguage);
            exp.IsVisible = this._server is not null;
        }

        if (this.FindControl<TextBlock>("AccountUserLabel") is { } ul)
        {
            ul.Text = LauncherLocalization.Get("SupportAccountUser", this._uiLanguage);
        }

        if (this.FindControl<TextBlock>("AccountPasswordLabel") is { } pl)
        {
            pl.Text = LauncherLocalization.Get("SupportAccountPassword", this._uiLanguage);
        }

        if (this._rememberCheckBox is not null)
        {
            this._rememberCheckBox.Content = LauncherLocalization.Get("SupportRememberCreds", this._uiLanguage);
            this._rememberCheckBox.IsChecked = true;
        }

        if (this._server is not null && this._credentialStore.TryLoad(this._server.GetStableKey()) is { } creds)
        {
            if (this._userBox is not null)
            {
                this._userBox.Text = creds.Username;
            }

            if (this._passwordBox is not null)
            {
                this._passwordBox.Text = creds.Password;
            }
        }

        if (this.FindControl<Button>("SaveCredsButton") is { } saveCredsBtn)
        {
            saveCredsBtn.Content = LauncherLocalization.Get("SettingsSave", this._uiLanguage);
            saveCredsBtn.Click += (_, _) =>
            {
                if (this._server is null || this._userBox is null || this._passwordBox is null)
                {
                    return;
                }

                var key = this._server.GetStableKey();
                if (this._rememberCheckBox?.IsChecked == true &&
                    !string.IsNullOrWhiteSpace(this._userBox.Text) &&
                    !string.IsNullOrEmpty(this._passwordBox.Text))
                {
                    var saved = this._credentialStore.Save(key, this._userBox.Text.Trim(), this._passwordBox.Text);
                    this.ShowFeedback(saved ? "Saved in Keychain." : "Unable to access Keychain.", !saved);
                }
                else
                {
                    this._credentialStore.Delete(key);
                    this.ShowFeedback("Cleared.", isError: false);
                }
            };
        }

        if (this.FindControl<Button>("ClearCredsButton") is { } clearBtn)
        {
            clearBtn.Content = LauncherLocalization.Get("SupportClearCreds", this._uiLanguage);
            clearBtn.Click += (_, _) =>
            {
                if (this._server is null)
                {
                    return;
                }

                this._credentialStore.Delete(this._server.GetStableKey());
                if (this._userBox is not null)
                {
                    this._userBox.Text = string.Empty;
                }

                if (this._passwordBox is not null)
                {
                    this._passwordBox.Text = string.Empty;
                }

                this.ShowFeedback("Cleared.", isError: false);
            };
        }
    }

    private async Task RunRepairAsync(Button repairButton)
    {
        repairButton.IsEnabled = false;
        try
        {
            var message = await this._onRepairRequested().ConfigureAwait(true);
            this.ShowFeedback(message, isError: false);
        }
        catch (Exception exception)
        {
            this.ShowFeedback(exception.Message, isError: true);
        }
        finally
        {
            repairButton.IsEnabled = true;
        }
    }

    private void RunExportReport()
    {
        try
        {
            var path = this._onExportReportRequested();
            this.ShowFeedback(LauncherLocalization.Get("ProgressReportSaved", this._uiLanguage, path), isError: false);
        }
        catch (Exception exception)
        {
            this.ShowFeedback(exception.Message, isError: true);
        }
    }

    private void ShowFeedback(string text, bool isError)
    {
        if (this._feedbackText is null)
        {
            return;
        }

        this._feedbackText.IsVisible = true;
        this._feedbackText.Text = text;
        this._feedbackText.Foreground = new SolidColorBrush(isError ? LauncherThemeColors.StatusOffline : LauncherThemeColors.StatusOnline);
    }
}

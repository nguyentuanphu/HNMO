// <copyright file="SupportWindow.axaml.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using HNMO.ClientLauncher.Core;

/// <summary>
/// Support dialog offering integrity repair, redacted report export, community links,
/// macOS Gatekeeper guidance, and optional Keychain fallback credential management.
/// </summary>
public sealed partial class SupportWindow : Window
{
    /// <summary>The macOS command shown in the support tip and copied by its button.</summary>
    public const string GatekeeperCommand = "xattr -cr /Applications/HNMO.app";

    private readonly LauncherLanguage _uiLanguage;
    private readonly LauncherBrandPalette _palette;
    private readonly SavedServerEntry? _server;
    private readonly ICredentialStore _credentialStore;
    private readonly Func<Task<(bool Ok, string Message)>> _onRepairRequested;
    private readonly Func<string> _onExportReportRequested;

    private readonly TextBlock? _feedbackText;
    private readonly TextBox? _userBox;
    private readonly TextBox? _passwordBox;
    private readonly CheckBox? _rememberCheckBox;
    private readonly Button? _saveCredsButton;
    private readonly Button? _clearCredsButton;
    private bool _isClosed;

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
            () => Task.FromResult((true, "OK")),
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
    /// <param name="onRepairRequested">Repair callback returning success status and human-readable result message.</param>
    /// <param name="onExportReportRequested">Report export callback returning archive path.</param>
    /// <param name="palette">Optional active brand palette.</param>
    public SupportWindow(
        string clientRoot,
        LauncherLanguage uiLanguage,
        SavedServerEntry? server,
        IReadOnlyList<SavedServerEntry> servers,
        ICredentialStore credentialStore,
        Func<Task<(bool Ok, string Message)>> onRepairRequested,
        Func<string> onExportReportRequested,
        LauncherBrandPalette? palette = null)
    {
        this.InitializeComponent();
        _ = clientRoot;
        _ = servers;
        this._uiLanguage = uiLanguage;
        this._palette = palette ?? LauncherBrandPalette.Default;
        this._server = server;
        this._credentialStore = credentialStore;
        this._onRepairRequested = onRepairRequested;
        this._onExportReportRequested = onExportReportRequested;

        this._feedbackText = this.FindControl<TextBlock>("ActionFeedbackText");
        this._userBox = this.FindControl<TextBox>("AccountUserBox");
        this._passwordBox = this.FindControl<TextBox>("AccountPasswordBox");
        this._rememberCheckBox = this.FindControl<CheckBox>("RememberCredsCheckBox");
        this._saveCredsButton = this.FindControl<Button>("SaveCredsButton");
        this._clearCredsButton = this.FindControl<Button>("ClearCredsButton");

        this.Title = LauncherLocalization.Get("SupportTitle", uiLanguage);
        this.Closed += (_, _) => this._isClosed = true;
        this.PopulateUi();

        if (this._server is not null)
        {
            _ = this.LoadSavedCredentialsAsync(this._server.GetCredentialKey());
        }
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

        if (this.FindControl<Button>("CopyGatekeeperCommandButton") is { } copyBtn)
        {
            copyBtn.Content = LauncherLocalization.Get("SupportCopyCommand", this._uiLanguage);
            copyBtn.Click += (_, _) => _ = this.CopyGatekeeperCommandAsync();
        }

        this.PopulateCommunityLinks();
        this.PopulateCredentialSection();
        LauncherThemeColors.ApplyWindowPalette(this, this._palette);
    }

    private async Task CopyGatekeeperCommandAsync()
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is null)
            {
                this.ShowFeedback(GatekeeperCommand, isError: false);
                return;
            }

            await clipboard.SetTextAsync(GatekeeperCommand).ConfigureAwait(true);
            if (!this._isClosed)
            {
                this.ShowFeedback(LauncherLocalization.Get("SupportCommandCopied", this._uiLanguage), isError: false);
            }
        }
        catch (Exception exception)
        {
            if (!this._isClosed)
            {
                this.ShowFeedback(LauncherFailureMessages.FormatException(exception, this._uiLanguage), isError: true);
            }
        }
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
            (LauncherLocalization.Get("LinkWebsite", this._uiLanguage), this._server?.WebsiteUrl),
            (LauncherLocalization.Get("LinkDiscord", this._uiLanguage), this._server?.SupportLinks?.DiscordUrl),
            (LauncherLocalization.Get("LinkFacebook", this._uiLanguage), this._server?.SupportLinks?.FacebookUrl),
            (LauncherLocalization.Get("LinkRegister", this._uiLanguage), this._server?.SupportLinks?.RegisterUrl),
            (LauncherLocalization.Get("LinkSupport", this._uiLanguage), this._server?.SupportLinks?.SupportUrl),
        };

        foreach (var (label, url) in links)
        {
            if (string.IsNullOrWhiteSpace(url) || !ExternalBrowserOpener.IsAllowedUrl(url, out _))
            {
                continue;
            }

            var btn = new Button
            {
                Content = label,
                Classes = { "secondary" },
            };
            btn.Click += (_, _) =>
            {
                if (!ExternalBrowserOpener.TryOpen(url))
                {
                    this.ShowFeedback(LauncherLocalization.Get("ErrorOpenBrowserFailed", this._uiLanguage), isError: true);
                }
            };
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

        if (this._saveCredsButton is not null)
        {
            this._saveCredsButton.Content = LauncherLocalization.Get("SupportSaveLogin", this._uiLanguage);
            this._saveCredsButton.Click += (_, _) => _ = this.SaveCredentialsAsync();
        }

        if (this._clearCredsButton is not null)
        {
            this._clearCredsButton.Content = LauncherLocalization.Get("SupportClearCreds", this._uiLanguage);
            this._clearCredsButton.Click += (_, _) => _ = this.ClearCredentialsAsync();
        }
    }

    private async Task LoadSavedCredentialsAsync(string serverKey)
    {
        this.SetCredentialButtonsEnabled(false);
        try
        {
            CredentialLoadResult result;
            if (this._credentialStore is MacOsCredentialStore macStore)
            {
                result = await macStore.TryLoadAsync(serverKey).ConfigureAwait(true);
            }
            else
            {
                var loaded = await Task.Run(() => this._credentialStore.TryLoad(serverKey)).ConfigureAwait(true);
                result = loaded is { } pair
                    ? new CredentialLoadResult(CredentialStoreStatus.Found, pair)
                    : new CredentialLoadResult(CredentialStoreStatus.NotFound);
            }

            if (this._isClosed)
            {
                return;
            }

            if (result.Status == CredentialStoreStatus.Found && result.Credentials is { } creds)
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
            else if (result.Status is not CredentialStoreStatus.NotFound and not CredentialStoreStatus.Found)
            {
                this.ShowFeedback(LauncherFailureMessages.KeychainStatus(result.Status, this._uiLanguage), isError: true);
            }
        }
        catch (Exception exception)
        {
            if (!this._isClosed)
            {
                this.ShowFeedback(LauncherFailureMessages.FormatException(exception, this._uiLanguage), isError: true);
            }
        }
        finally
        {
            if (!this._isClosed)
            {
                this.SetCredentialButtonsEnabled(true);
            }
        }
    }

    private async Task SaveCredentialsAsync()
    {
        if (this._server is null || this._userBox is null || this._passwordBox is null)
        {
            return;
        }

        var key = this._server.GetCredentialKey();
        if (this._rememberCheckBox?.IsChecked != true ||
            string.IsNullOrWhiteSpace(this._userBox.Text) ||
            string.IsNullOrEmpty(this._passwordBox.Text))
        {
            await this.ClearCredentialsAsync().ConfigureAwait(true);
            return;
        }

        var user = this._userBox.Text.Trim();
        var pass = this._passwordBox.Text;
        this.SetCredentialButtonsEnabled(false);
        try
        {
            CredentialSaveResult result;
            if (this._credentialStore is MacOsCredentialStore macStore)
            {
                result = await macStore.SaveAsync(key, user, pass).ConfigureAwait(true);
            }
            else
            {
                var ok = await Task.Run(() => this._credentialStore.Save(key, user, pass)).ConfigureAwait(true);
                result = ok
                    ? new CredentialSaveResult(CredentialStoreStatus.Saved, Saved: true)
                    : new CredentialSaveResult(CredentialStoreStatus.Error, Saved: false);
            }

            if (this._isClosed)
            {
                return;
            }

            this.ShowFeedback(
                LauncherFailureMessages.KeychainStatus(result.Status, this._uiLanguage),
                isError: !result.Saved);
        }
        catch (Exception exception)
        {
            if (!this._isClosed)
            {
                this.ShowFeedback(LauncherFailureMessages.FormatException(exception, this._uiLanguage), isError: true);
            }
        }
        finally
        {
            if (!this._isClosed)
            {
                this.SetCredentialButtonsEnabled(true);
            }
        }
    }

    private async Task ClearCredentialsAsync()
    {
        if (this._server is null)
        {
            return;
        }

        var key = this._server.GetCredentialKey();
        this.SetCredentialButtonsEnabled(false);
        try
        {
            await Task.Run(() => this._credentialStore.Delete(key)).ConfigureAwait(true);
            if (this._isClosed)
            {
                return;
            }

            if (this._userBox is not null)
            {
                this._userBox.Text = string.Empty;
            }

            if (this._passwordBox is not null)
            {
                this._passwordBox.Text = string.Empty;
            }

            this.ShowFeedback(LauncherLocalization.Get("KeychainCleared", this._uiLanguage), isError: false);
        }
        catch (Exception exception)
        {
            if (!this._isClosed)
            {
                this.ShowFeedback(LauncherFailureMessages.FormatException(exception, this._uiLanguage), isError: true);
            }
        }
        finally
        {
            if (!this._isClosed)
            {
                this.SetCredentialButtonsEnabled(true);
            }
        }
    }

    private void SetCredentialButtonsEnabled(bool enabled)
    {
        if (this._saveCredsButton is not null)
        {
            this._saveCredsButton.IsEnabled = enabled;
        }

        if (this._clearCredsButton is not null)
        {
            this._clearCredsButton.IsEnabled = enabled;
        }
    }

    private async Task RunRepairAsync(Button repairButton)
    {
        repairButton.IsEnabled = false;
        try
        {
            var (ok, message) = await this._onRepairRequested().ConfigureAwait(true);
            if (!this._isClosed)
            {
                this.ShowFeedback(message, isError: !ok);
            }
        }
        catch (Exception exception)
        {
            if (!this._isClosed)
            {
                this.ShowFeedback(LauncherFailureMessages.FormatException(exception, this._uiLanguage), isError: true);
            }
        }
        finally
        {
            if (!this._isClosed)
            {
                repairButton.IsEnabled = true;
            }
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
            this.ShowFeedback(LauncherFailureMessages.FormatException(exception, this._uiLanguage), isError: true);
        }
    }

    private void ShowFeedback(string text, bool isError)
    {
        if (this._feedbackText is null)
        {
            return;
        }

        var isLight = LauncherThemeColors.IsLight(this._palette.BgWindow);
        var color = isError
            ? (isLight ? Color.Parse("#A12A1C") : LauncherThemeColors.StatusOffline)
            : (isLight ? Color.Parse("#1D6B38") : LauncherThemeColors.StatusOnline);
        this._feedbackText.IsVisible = true;
        this._feedbackText.Text = text;
        this._feedbackText.Foreground = new SolidColorBrush(color);
    }
}

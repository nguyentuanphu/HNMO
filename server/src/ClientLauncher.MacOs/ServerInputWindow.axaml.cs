// <copyright file="ServerInputWindow.axaml.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs;

using System;
using System.Net;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using HNMO.ClientLauncher.Core;

/// <summary>
/// Modal prompt allowing players to add a server by website URL or <c>host[:port]</c>.
/// </summary>
public sealed partial class ServerInputWindow : Window
{
    private readonly LauncherLanguage _language;
    private readonly TextBox? _inputBox;
    private readonly TextBlock? _errorLabel;

    /// <summary>
    /// Initializes a new instance of the <see cref="ServerInputWindow"/> class for XAML designer use.
    /// </summary>
    public ServerInputWindow()
        : this(LauncherLanguage.English)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ServerInputWindow"/> class.
    /// </summary>
    /// <param name="language">Active launcher UI language.</param>
    /// <param name="palette">Optional active brand palette.</param>
    public ServerInputWindow(LauncherLanguage language, LauncherBrandPalette? palette = null)
    {
        this.InitializeComponent();
        this._language = language;
        this.Title = LauncherLocalization.Get("AddServerTitle", language);
        this._inputBox = this.FindControl<TextBox>("ServerInputBox");
        this._errorLabel = this.FindControl<TextBlock>("ErrorLabel");

        if (this.FindControl<TextBlock>("PromptLabel") is { } prompt)
        {
            prompt.Text = LauncherLocalization.Get("AddServerPrompt", language);
        }

        if (this._inputBox is not null)
        {
            this._inputBox.PlaceholderText = LauncherLocalization.Get("AddServerPlaceholder", language);
        }

        if (this.FindControl<Button>("CancelButton") is { } cancel)
        {
            cancel.Content = LauncherLocalization.Get("SettingsCancel", language);
            cancel.Click += (_, _) => this.Close(null);
        }

        if (this.FindControl<Button>("ConfirmButton") is { } confirm)
        {
            confirm.Content = LauncherLocalization.Get("AddServerButton", language);
            confirm.Click += (_, _) => this.TryConfirm();
        }

        LauncherThemeColors.ApplyWindowPalette(this, palette ?? LauncherBrandPalette.Default);
    }

    /// <summary>
    /// Parses a user-entered website URL or <c>host[:port]</c> (including IPv6 literals) into a <see cref="SavedServerEntry"/>.
    /// </summary>
    /// <param name="rawInput">User-entered URL or address.</param>
    /// <returns>Parsed server entry or <c>null</c> when invalid.</returns>
    public static SavedServerEntry? ParseServerInput(string? rawInput) =>
        TryParseServerInput(rawInput, out var entry, out _) ? entry : null;

    /// <summary>
    /// Parses a user-entered server address and returns a localization key when rejected.
    /// </summary>
    /// <param name="rawInput">User-entered URL or address.</param>
    /// <param name="entry">Parsed entry when valid; otherwise <c>null</c>.</param>
    /// <param name="errorKey">Localization key describing the validation failure.</param>
    /// <returns><c>true</c> if valid; otherwise <c>false</c>.</returns>
    public static bool TryParseServerInput(string? rawInput, out SavedServerEntry? entry, out string? errorKey)
    {
        entry = null;
        errorKey = "AddServerInvalid";

        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return false;
        }

        var trimmed = rawInput.Trim();
        if (trimmed.StartsWith("hnmo://", StringComparison.OrdinalIgnoreCase))
        {
            if (UriSchemeRegistrar.TryParseJoinUri(trimmed, out var join) && join is not null)
            {
                entry = new SavedServerEntry
                {
                    ServerId = join.ServerId ?? string.Empty,
                    Name = join.Name,
                    Host = join.Host,
                    Port = join.Port,
                    WebsiteUrl = join.WebsiteUrl,
                    SelectedSeason = join.Season,
                    Seasons = ServerCatalog.BuildOfflineFallbackSeasons(join.Port, join.Season, "unknown"),
                };
                errorKey = null;
                return true;
            }

            errorKey = "ErrorJoinUriInvalid";
            return false;
        }

        if (trimmed.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
            {
                return false;
            }

            var isHttps = string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
            var isLoopbackHttp = string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && uri.IsLoopback;
            if (!isHttps && !isLoopbackHttp)
            {
                errorKey = string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                    ? "AddServerHttpNotAllowed"
                    : "AddServerInvalid";
                return false;
            }

            var rawHost = uri.Host.Trim('[', ']');
            var host = GameLauncher.ValidateClientHost(rawHost);
            if (host is null)
            {
                return false;
            }

            entry = new SavedServerEntry
            {
                Name = host,
                Host = host,
                Port = 44406,
                WebsiteUrl = uri.GetLeftPart(UriPartial.Authority),
                SelectedSeason = "s6",
                Seasons = ServerCatalog.BuildOfflineFallbackSeasons(44406, "s6", "unknown"),
            };
            errorKey = null;
            return true;
        }

        string hostPart;
        var port = 44406;
        if (trimmed.StartsWith('['))
        {
            var closeIdx = trimmed.IndexOf(']');
            if (closeIdx <= 1)
            {
                return false;
            }

            hostPart = trimmed[1..closeIdx];
            if (!IPAddress.TryParse(hostPart, out var bracketIp) || bracketIp.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
            {
                return false;
            }

            var remainder = trimmed[(closeIdx + 1)..];
            if (remainder.Length > 0)
            {
                if (!remainder.StartsWith(':') ||
                    !int.TryParse(remainder[1..], out port) ||
                    port < 1 ||
                    port > 65535)
                {
                    return false;
                }
            }
        }
        else if (IPAddress.TryParse(trimmed, out var bareIp))
        {
            hostPart = bareIp.ToString();
        }
        else
        {
            var colonIdx = trimmed.LastIndexOf(':');
            hostPart = trimmed;
            if (colonIdx > 0 && colonIdx < trimmed.Length - 1)
            {
                hostPart = trimmed[..colonIdx];
                if (!int.TryParse(trimmed[(colonIdx + 1)..], out port) || port < 1 || port > 65535)
                {
                    return false;
                }
            }
            else if (colonIdx == trimmed.Length - 1)
            {
                return false;
            }
        }

        var validated = GameLauncher.ValidateClientHost(hostPart);
        if (validated is null)
        {
            return false;
        }

        var websiteGuess = validated.Contains('.', StringComparison.Ordinal) &&
                           !IPAddress.TryParse(validated, out _)
            ? $"https://{validated}"
            : null;

        entry = new SavedServerEntry
        {
            Name = validated,
            Host = validated,
            Port = port,
            WebsiteUrl = websiteGuess,
            SelectedSeason = "s6",
            Seasons = ServerCatalog.BuildOfflineFallbackSeasons(port, "s6", "unknown"),
        };
        errorKey = null;
        return true;
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private void TryConfirm()
    {
        if (!TryParseServerInput(this._inputBox?.Text, out var parsed, out var errorKey) || parsed is null)
        {
            if (this._errorLabel is not null)
            {
                this._errorLabel.Text = LauncherLocalization.Get(errorKey ?? "AddServerInvalid", this._language);
                this._errorLabel.IsVisible = true;
            }

            return;
        }

        this.Close(parsed);
    }
}

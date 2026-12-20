// <copyright file="ServerInputWindow.axaml.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs;

using System;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using HNMO.ClientLauncher.Core;

/// <summary>
/// Modal prompt allowing players to add a server by website URL or <c>host[:port]</c>.
/// </summary>
public sealed partial class ServerInputWindow : Window
{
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
    public ServerInputWindow(LauncherLanguage language)
    {
        this.InitializeComponent();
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
    }

    /// <summary>
    /// Parses a user-entered website URL or <c>host[:port]</c> string into a <see cref="SavedServerEntry"/>.
    /// </summary>
    /// <param name="rawInput">User-entered URL or address.</param>
    /// <returns>Parsed server entry or <c>null</c> when invalid.</returns>
    public static SavedServerEntry? ParseServerInput(string? rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return null;
        }

        var trimmed = rawInput.Trim();
        if (trimmed.StartsWith("hnmo://", StringComparison.OrdinalIgnoreCase))
        {
            if (UriSchemeRegistrar.TryParseJoinUri(trimmed, out var join) && join is not null)
            {
                return new SavedServerEntry
                {
                    ServerId = join.ServerId ?? string.Empty,
                    Name = join.Name,
                    Host = join.Host,
                    Port = join.Port,
                    WebsiteUrl = join.WebsiteUrl,
                    SelectedSeason = join.Season,
                    Seasons = ServerCatalog.BuildOfflineFallbackSeasons(join.Port, join.Season, "unknown"),
                };
            }

            return null;
        }

        if (trimmed.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
                (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }

            var host = GameLauncher.ValidateClientHost(uri.Host);
            if (host is null)
            {
                return null;
            }

            return new SavedServerEntry
            {
                Name = host,
                Host = host,
                Port = 44406,
                WebsiteUrl = uri.GetLeftPart(UriPartial.Authority),
                SelectedSeason = "s6",
                Seasons = ServerCatalog.BuildOfflineFallbackSeasons(44406, "s6", "unknown"),
            };
        }

        var colonIdx = trimmed.LastIndexOf(':');
        var hostPart = trimmed;
        var port = 44406;
        if (colonIdx > 0 && colonIdx < trimmed.Length - 1)
        {
            hostPart = trimmed[..colonIdx];
            if (!int.TryParse(trimmed[(colonIdx + 1)..], out port) || port < 1 || port > 65535)
            {
                return null;
            }
        }

        var validated = GameLauncher.ValidateClientHost(hostPart);
        if (validated is null)
        {
            return null;
        }

        var websiteGuess = validated.Contains('.', StringComparison.Ordinal) &&
                           !System.Net.IPAddress.TryParse(validated, out _)
            ? $"https://{validated}"
            : null;

        return new SavedServerEntry
        {
            Name = validated,
            Host = validated,
            Port = port,
            WebsiteUrl = websiteGuess,
            SelectedSeason = "s6",
            Seasons = ServerCatalog.BuildOfflineFallbackSeasons(port, "s6", "unknown"),
        };
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private void TryConfirm()
    {
        var parsed = ParseServerInput(this._inputBox?.Text);
        if (parsed is null)
        {
            if (this._errorLabel is not null)
            {
                this._errorLabel.Text = "Invalid URL or host:port.";
                this._errorLabel.IsVisible = true;
            }

            return;
        }

        this.Close(parsed);
    }
}

// <copyright file="NewsModalWindow.axaml.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs;

using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using HNMO.ClientLauncher.Core;

/// <summary>
/// Displays cached or live server announcements in a dedicated dark-olive modal window.
/// </summary>
public sealed partial class NewsModalWindow : Window
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NewsModalWindow"/> class for XAML designer use.
    /// </summary>
    public NewsModalWindow()
        : this(new SavedServerEntry { Name = "HNMO" }, LauncherLanguage.English)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="NewsModalWindow"/> class.
    /// </summary>
    /// <param name="server">Target server containing notices.</param>
    /// <param name="language">UI language.</param>
    /// <param name="palette">Optional active brand palette.</param>
    public NewsModalWindow(SavedServerEntry server, LauncherLanguage language, LauncherBrandPalette? palette = null)
    {
        this.InitializeComponent();
        this.Title = server.Name;
        if (this.FindControl<Button>("CloseButton") is { } closeBtn)
        {
            closeBtn.Content = LauncherLocalization.Get("BtnOk", language);
            closeBtn.Click += (_, _) => this.Close();
        }

        if (this.FindControl<StackPanel>("NewsContainer") is { } container)
        {
            this.PopulateNotices(container, server.Notices, language);
        }

        LauncherThemeColors.ApplyWindowPalette(this, palette ?? LauncherBrandPalette.Default);
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private void PopulateNotices(StackPanel container, IReadOnlyList<ServerNoticeItem> notices, LauncherLanguage language)
    {
        if (notices.Count == 0)
        {
            container.Children.Add(this.BuildNoticeCard(
                LauncherLocalization.Get("NoNewsTitle", language),
                LauncherLocalization.Get("NoNewsSummary", language),
                null,
                null,
                language));
            return;
        }

        foreach (var item in notices)
        {
            container.Children.Add(this.BuildNoticeCard(item.Title, item.Summary, item.PublishedAt, item.Url, language));
        }
    }

    private Border BuildNoticeCard(string title, string? summary, string? publishedAt, string? url, LauncherLanguage language)
    {
        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontWeight = FontWeight.Bold,
            Foreground = new SolidColorBrush(LauncherThemeColors.Gold),
            TextWrapping = TextWrapping.Wrap,
        });

        if (!string.IsNullOrWhiteSpace(publishedAt))
        {
            stack.Children.Add(new TextBlock
            {
                Text = publishedAt,
                FontSize = 11,
                Foreground = new SolidColorBrush(LauncherThemeColors.TextMuted),
            });
        }

        if (!string.IsNullOrWhiteSpace(summary))
        {
            stack.Children.Add(new TextBlock
            {
                Text = summary,
                Foreground = new SolidColorBrush(LauncherThemeColors.TextPrimary),
                TextWrapping = TextWrapping.Wrap,
            });
        }

        if (!string.IsNullOrWhiteSpace(url) && ExternalBrowserOpener.IsAllowedUrl(url, out _))
        {
            var openBtn = new Button
            {
                Content = LauncherLocalization.Get("NewsOpenInBrowser", language),
                Classes = { "secondary" },
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 6, 0, 0),
            };
            openBtn.Click += (_, _) => _ = ExternalBrowserOpener.TryOpen(url);
            stack.Children.Add(openBtn);
        }

        return new Border
        {
            Background = new SolidColorBrush(LauncherThemeColors.BgCard),
            BorderBrush = new SolidColorBrush(LauncherThemeColors.BorderMuted),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14),
            Child = stack,
        };
    }
}

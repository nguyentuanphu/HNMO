// <copyright file="PhoneWindow.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs;

using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using HNMO.ClientLauncher.Core;

/// <summary>The window with the QR codes with which a phone opens the web game of a server.</summary>
public sealed class PhoneWindow : Window
{
    /// <summary>Initializes a new instance of the <see cref="PhoneWindow"/> class.</summary>
    /// <param name="server">The server.</param>
    /// <param name="language">The language.</param>
    /// <param name="palette">Optional active brand palette.</param>
    public PhoneWindow(SavedServerEntry server, LauncherLanguage language, LauncherBrandPalette? palette = null)
    {
        ArgumentNullException.ThrowIfNull(server);
        this.Title = $"{server.Name} — {LauncherLocalization.Get("PhoneTitle", language)}";
        this.SizeToContent = SizeToContent.WidthAndHeight;
        this.CanResize = false;
        this.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.Background = new SolidColorBrush(LauncherThemeColors.BgWindow);
        this.Foreground = new SolidColorBrush(LauncherThemeColors.TextPrimary);

        var cards = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        foreach (var address in server.PhonePlay)
        {
            cards.Children.Add(CreateCard(address, language));
        }

        var close = new Button
        {
            Content = LauncherLocalization.Get("BtnOk", language),
            Classes = { "secondary" },
            MinWidth = 96,
            HorizontalAlignment = HorizontalAlignment.Right,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        close.Click += (_, _) => this.Close();
        this.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = LauncherLocalization.Get("PhoneHint", language), TextWrapping = TextWrapping.Wrap, MaxWidth = 268 * server.PhonePlay.Count },
                cards,
                close,
            },
        };
        LauncherThemeColors.ApplyWindowPalette(this, palette ?? LauncherBrandPalette.Default);
    }

    private static Border CreateCard(PhonePlayAddress address, LauncherLanguage language)
    {
        var rows = new StackPanel { Spacing = 8, Width = 232 };
        rows.Children.Add(new TextBlock
        {
            Text = address.NeedsTailscale ? "Tailscale" : LauncherLocalization.Get("PhoneHome", language),
            FontWeight = FontWeight.Bold,
            Foreground = new SolidColorBrush(LauncherThemeColors.Gold),
        });
        if (ReadPicture(address.QrPng) is { } picture)
        {
            var image = new Image { Source = picture, Width = 220, Height = 220 };
            RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.None);
            rows.Children.Add(new Border
            {
                Background = Brushes.White,
                Padding = new Thickness(6),
                CornerRadius = new CornerRadius(6),
                HorizontalAlignment = HorizontalAlignment.Center,
                Tag = "QrFrame",
                Child = image,
            });
        }

        rows.Children.Add(new TextBlock { Text = address.Url, TextWrapping = TextWrapping.Wrap });
        rows.Children.Add(new TextBlock
        {
            Text = LauncherLocalization.Get(address.NeedsTailscale ? "PhoneTailscaleHint" : "PhoneHomeHint", language),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11.5,
            Foreground = new SolidColorBrush(LauncherThemeColors.TextMuted),
        });
        return new Border
        {
            Background = new SolidColorBrush(LauncherThemeColors.BgCard),
            BorderBrush = new SolidColorBrush(LauncherThemeColors.BorderMuted),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14),
            Child = rows,
        };
    }

    /// <summary>Reads the picture; a server may send one which isn't any, then only the address stands there.</summary>
    private static Bitmap? ReadPicture(byte[] png)
    {
        try
        {
            using var stream = new MemoryStream(png);
            return new Bitmap(stream);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }
}

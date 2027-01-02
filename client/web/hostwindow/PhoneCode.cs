// <copyright file="PhoneCode.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.HostWindow;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

/// <summary>One QR code for phones with its name above and its address below.</summary>
internal sealed class PhoneCode : StackPanel
{
    private readonly TextBlock _title = Ui.Text(string.Empty, bold: true);
    private readonly TextBlock _address = Ui.Text(string.Empty, brush: Ui.Muted);
    private readonly Image _picture = new() { Width = 168, Height = 168, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Border _pictureFrame;
    private byte[]? _shown;

    public PhoneCode()
    {
        this.Width = 230;
        this.Spacing = 6;
        this.Margin = new Thickness(0, 0, 18, 8);
        RenderOptions.SetBitmapInterpolationMode(this._picture, BitmapInterpolationMode.None);
        this._pictureFrame = new Border
        {
            Background = Brushes.White,
            Padding = new Thickness(6),
            CornerRadius = new CornerRadius(6),
            HorizontalAlignment = HorizontalAlignment.Left,
            Tag = HNMO.Tray.ThemeRole.Fixed,
            Child = this._picture,
        };
        this.Children.AddRange([this._title, this._pictureFrame, this._address]);
    }

    /// <summary>Gets a value indicating whether a code is shown.</summary>
    internal bool HasPicture => this._pictureFrame.IsVisible && this._picture.Source is not null;

    /// <summary>Gets the text below the code.</summary>
    internal string AddressText => this._address.Text ?? string.Empty;

    /// <summary>Shows an address.</summary>
    /// <param name="title">The name of the way.</param>
    /// <param name="url">The address, if there is one.</param>
    /// <param name="png">The picture of the code.</param>
    /// <param name="missing">What stands there without an address.</param>
    public void Set(string title, string? url, byte[]? png, string missing)
    {
        this._title.Text = title;
        var showAddressText = png is null || string.IsNullOrWhiteSpace(url);
        this._address.Text = showAddressText ? (url ?? missing) : string.Empty;
        this._address.IsVisible = showAddressText;
        this._pictureFrame.IsVisible = png is not null;
        if (png is null || (this._shown is { } shown && shown.AsSpan().SequenceEqual(png)))
        {
            return;
        }

        using var stream = new MemoryStream(png);
        var old = this._picture.Source as Bitmap;
        this._picture.Source = new Bitmap(stream);
        this._shown = png;
        old?.Dispose();
    }
}

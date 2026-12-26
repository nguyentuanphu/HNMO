// <copyright file="Ui.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.HostWindow;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>The kinds of buttons of the Windows window.</summary>
internal enum ButtonKind
{
    Normal,
    Primary,
    Danger,
}

/// <summary>Colours and building blocks, the same as in the Windows window.</summary>
internal static class Ui
{
    public static readonly IBrush Dark = Brush.Parse("#111613");
    public static readonly IBrush Card = Brush.Parse("#191f1b");
    public static readonly IBrush CardInner = Brush.Parse("#1d251f");
    public static readonly IBrush Line = Brush.Parse("#303b32");
    public static readonly IBrush Light = Brush.Parse("#edf1e9");
    public static readonly IBrush Muted = Brush.Parse("#a3b1a6");
    public static readonly IBrush Green = Brush.Parse("#9ed6ae");
    public static readonly IBrush GreenBack = Brush.Parse("#24372b");
    public static readonly IBrush Amber = Brush.Parse("#f1c67e");
    public static readonly IBrush AmberBack = Brush.Parse("#3a2f21");
    public static readonly IBrush Red = Brush.Parse("#f5a68f");
    public static readonly IBrush RedBack = Brush.Parse("#3c2923");
    public static readonly IBrush NeutralBack = Brush.Parse("#29312b");
    public static readonly IBrush NoticeBack = Brush.Parse("#29251e");
    public static readonly IBrush NoticeLight = Brush.Parse("#f3d9a9");
    private static readonly IBrush ButtonBack = Brush.Parse("#37483c");
    private static readonly IBrush ButtonBorder = Brush.Parse("#85a38d");
    private static readonly IBrush DangerBorder = Brush.Parse("#b5705c");
    private static readonly IBrush PrimaryText = Brush.Parse("#182019");

    public static TextBlock Text(string text, double size = 12.5, IBrush? brush = null, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = brush ?? Light,
        FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>A text inside a row of buttons and pills.</summary>
    public static TextBlock Inline(string text, double size = 12.5, IBrush? brush = null, bool bold = false)
    {
        var block = Text(text, size, brush, bold);
        block.Margin = new Thickness(0, 2, 10, 6);
        return block;
    }

    public static WrapPanel Flow(params Control[] items)
    {
        var flow = new WrapPanel();
        flow.Children.AddRange(items);
        return flow;
    }

    public static Border CardOf(IBrush back, params Control[] rows)
    {
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.AddRange(rows);
        return new Border
        {
            Background = back,
            BorderBrush = Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = back == CardInner ? new Thickness(12, 8) : new Thickness(16, 12),
            Margin = new Thickness(0, 0, 0, back == CardInner ? 0 : 12),
            Child = stack,
        };
    }

    public static Button Button(string text, ButtonKind kind = ButtonKind.Normal, HNMO.Tray.HostWindowTheme? theme = null)
    {
        var button = new Button
        {
            Content = text,
            Tag = kind,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(12, 6),
            Margin = new Thickness(0, 0, 6, 6),
            FontSize = 12.5,
        };
        Style(button, kind, theme);
        return button;
    }

    public static void Style(Button button, ButtonKind kind, HNMO.Tray.HostWindowTheme? theme = null)
    {
        button.Tag = kind;
        var (back, fore, border) = kind switch
        {
            ButtonKind.Primary when theme is not null => (ToBrush(theme.Accent), ToBrush(theme.AccentInk), ToBrush(theme.Accent)),
            ButtonKind.Primary => (Green, PrimaryText, Green),
            ButtonKind.Danger => (RedBack, Red, DangerBorder),
            _ when theme is not null => (ToBrush(theme.ButtonBack), ToBrush(theme.ButtonFore), ToBrush(theme.ButtonBorder)),
            _ => (ButtonBack, Light, ButtonBorder),
        };
        Paint(button, back, fore, border, theme);
    }

    public static bool IsLightRgb(HNMO.ClientLauncher.Core.BrandRgb rgb) =>
        (0.299 * rgb.R) + (0.587 * rgb.G) + (0.114 * rgb.B) >= 140;

    public static SolidColorBrush ToBrush(HNMO.ClientLauncher.Core.BrandRgb rgb) =>
        new(Color.FromRgb(rgb.R, rgb.G, rgb.B));

    /// <summary>Gives a button its colours, also under the mouse and while it is locked.</summary>
    public static void Paint(Button button, IBrush back, IBrush fore, IBrush border, HNMO.Tray.HostWindowTheme? theme = null)
    {
        var hoverBorder = theme is not null ? ToBrush(theme.TextPrimary) : Light;
        var disabledBack = theme is not null ? ToBrush(theme.BgInner) : CardInner;
        var disabledFore = theme is not null ? ToBrush(theme.TextMuted) : Muted;
        var disabledBorder = theme is not null ? ToBrush(theme.DisabledBorder) : Line;
        button.Background = back;
        button.Foreground = fore;
        button.BorderBrush = border;
        foreach (var state in new[] { "PointerOver", "Pressed" })
        {
            button.Resources["ButtonBackground" + state] = back;
            button.Resources["ButtonForeground" + state] = fore;
            button.Resources["ButtonBorderBrush" + state] = hoverBorder;
        }

        button.Resources["ButtonBackgroundDisabled"] = disabledBack;
        button.Resources["ButtonForegroundDisabled"] = disabledFore;
        button.Resources["ButtonBorderBrushDisabled"] = disabledBorder;
    }

    public static CheckBox Check(string text, bool on) => new() { Content = text, IsChecked = on, Foreground = Light, FontSize = 12.5, Margin = new Thickness(0, 0, 10, 0), MinHeight = 28 };

    public static (IBrush Back, IBrush Fore) Tone(string tone) => tone switch
    {
        "healthy" => (GreenBack, Green),
        "warn" => (AmberBack, Amber),
        "bad" => (RedBack, Red),
        _ => (NeutralBack, Muted),
    };

    public static (IBrush Back, IBrush Fore) RealmTone(string state) => state switch
    {
        "ready" => (GreenBack, Green),
        "starting" or "restarting" => (AmberBack, Amber),
        _ => (NeutralBack, Muted),
    };

    public static ScrollViewer Page(params Control[] rows)
    {
        var stack = new StackPanel { Margin = new Thickness(6, 14, 18, 6) };
        stack.Children.AddRange(rows);
        return new ScrollViewer { Content = stack, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    /// <summary>Three cards of the same width.</summary>
    public static Grid Thirds(params Control[] cards)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*,12,*") };
        for (var i = 0; i < cards.Length; i++)
        {
            Grid.SetColumn(cards[i], i * 2);
            grid.Children.Add(cards[i]);
        }

        return grid;
    }
}

/// <summary>A short state in a coloured rounded field.</summary>
internal sealed class Pill : Border
{
    private readonly TextBlock _text = Ui.Text(string.Empty, 11.5, null, true);

    public Pill()
    {
        this.CornerRadius = new CornerRadius(10);
        this.Padding = new Thickness(10, 3);
        this.Margin = new Thickness(0, 0, 10, 6);
        this.VerticalAlignment = VerticalAlignment.Center;
        this.Child = this._text;
    }

    public string Text => this._text.Text ?? string.Empty;

    public void Set(string text, IBrush back, IBrush fore)
    {
        this._text.Text = text;
        this._text.Foreground = fore;
        this.Background = back;
    }
}

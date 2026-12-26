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

    public static readonly FontFamily MacDefaultFont = new(".AppleSystemUIFont");
    public const double VietnameseLineHeightFactor = 1.5;
    private static bool _vietnameseTypographyRegistered;

    /// <summary>Returns the minimum line height that keeps stacked uppercase Vietnamese marks unclipped.</summary>
    public static double VietnameseLineHeight(double fontSize) => Math.Ceiling(fontSize * VietnameseLineHeightFactor);

    /// <summary>Registers global TextBlock handlers so every control gets readable Vietnamese font metrics and line height.</summary>
    public static void ApplyVietnameseTypography()
    {
        if (_vietnameseTypographyRegistered)
        {
            return;
        }

        _vietnameseTypographyRegistered = true;
        Control.LoadedEvent.AddClassHandler<TextBlock>((tb, _) => EnsureVietnameseLineHeight(tb));
        TextBlock.TextProperty.Changed.AddClassHandler<TextBlock>((tb, _) => EnsureVietnameseLineHeight(tb));
        TextBlock.FontSizeProperty.Changed.AddClassHandler<TextBlock>((tb, _) => EnsureVietnameseLineHeight(tb));
    }

    private static void EnsureVietnameseLineHeight(TextBlock tb)
    {
        if (OperatingSystem.IsMacOS() &&
            (tb.FontFamily == FontFamily.Default
             || string.Equals(tb.FontFamily.Name, "Helvetica", StringComparison.OrdinalIgnoreCase)
             || string.Equals(tb.FontFamily.Name, "Inter", StringComparison.OrdinalIgnoreCase)))
        {
            tb.FontFamily = MacDefaultFont;
        }

        var size = tb.FontSize;
        if (double.IsNaN(size) || size <= 0)
        {
            return;
        }

        var minLine = VietnameseLineHeight(size);
        if (double.IsNaN(tb.LineHeight) || tb.LineHeight < minLine)
        {
            tb.LineHeight = minLine;
        }
    }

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
            ButtonKind.Danger when theme is not null => (RedBackFor(theme), RedFor(theme), RedBorderFor(theme)),
            ButtonKind.Danger => (RedBack, Red, DangerBorder),
            _ when theme is not null => (ToBrush(theme.ButtonBack), ToBrush(theme.ButtonFore), ToBrush(theme.ButtonBorder)),
            _ => (ButtonBack, Light, ButtonBorder),
        };
        Paint(button, back, fore, border, theme);
    }

    public static bool IsLight(HNMO.Tray.HostWindowTheme theme) => IsLightRgb(theme.BgWindow);

    public static bool IsLightRgb(HNMO.ClientLauncher.Core.BrandRgb rgb) =>
        (0.299 * rgb.R) + (0.587 * rgb.G) + (0.114 * rgb.B) >= 140;

    public static SolidColorBrush ToBrush(HNMO.ClientLauncher.Core.BrandRgb rgb) =>
        new(Color.FromRgb(rgb.R, rgb.G, rgb.B));

    public static IBrush GreenFor(HNMO.Tray.HostWindowTheme theme) => IsLight(theme) ? LightGreen : Green;

    public static IBrush GreenBackFor(HNMO.Tray.HostWindowTheme theme) => IsLight(theme) ? LightGreenBack : GreenBack;

    public static IBrush GreenBorderFor(HNMO.Tray.HostWindowTheme theme) => IsLight(theme) ? LightGreenBorder : Line;

    public static IBrush AmberFor(HNMO.Tray.HostWindowTheme theme) => IsLight(theme) ? LightAmber : Amber;

    public static IBrush AmberBackFor(HNMO.Tray.HostWindowTheme theme) => IsLight(theme) ? LightAmberBack : AmberBack;

    public static IBrush RedFor(HNMO.Tray.HostWindowTheme theme) => IsLight(theme) ? LightRed : Red;

    public static IBrush RedBackFor(HNMO.Tray.HostWindowTheme theme) => IsLight(theme) ? LightRedBack : RedBack;

    public static IBrush RedBorderFor(HNMO.Tray.HostWindowTheme theme) => IsLight(theme) ? LightRedBorder : DangerBorder;

    public static IBrush NoticeBackFor(HNMO.Tray.HostWindowTheme theme) => IsLight(theme) ? LightNoticeBack : NoticeBack;

    public static IBrush NoticeBorderFor(HNMO.Tray.HostWindowTheme theme) => IsLight(theme) ? LightNoticeBorder : DarkNoticeBorder;

    public static IBrush NoticeForeFor(HNMO.Tray.HostWindowTheme theme) => IsLight(theme) ? LightNoticeFore : NoticeLight;

    public static IBrush NeutralBackFor(HNMO.Tray.HostWindowTheme theme) => IsLight(theme) ? LightNeutralBack : NeutralBack;

    public static IBrush MutedFor(HNMO.Tray.HostWindowTheme theme) => ToBrush(theme.TextMuted);

    public static IBrush TrackFor(HNMO.Tray.HostWindowTheme theme) => IsLight(theme) ? LightTrack : CardInner;

    private static readonly IBrush LightGreen = Brush.Parse("#1d6b38");
    private static readonly IBrush LightGreenBack = Brush.Parse("#e1f2e6");
    private static readonly IBrush LightGreenBorder = Brush.Parse("#95c7a4");
    private static readonly IBrush LightAmber = Brush.Parse("#8a5700");
    private static readonly IBrush LightAmberBack = Brush.Parse("#fdf2dc");
    private static readonly IBrush LightRed = Brush.Parse("#a12a1c");
    private static readonly IBrush LightRedBack = Brush.Parse("#fbe6e2");
    private static readonly IBrush LightRedBorder = Brush.Parse("#e0a69c");
    private static readonly IBrush LightNoticeBack = Brush.Parse("#fbf3e1");
    private static readonly IBrush LightNoticeBorder = Brush.Parse("#e2c78c");
    private static readonly IBrush DarkNoticeBorder = Brush.Parse("#594a33");
    private static readonly IBrush LightNoticeFore = Brush.Parse("#6b4a08");
    private static readonly IBrush LightNeutralBack = Brush.Parse("#e4e9ee");
    private static readonly IBrush LightTrack = Brush.Parse("#dde3ea");
    private static readonly IBrush DisabledDarkBack = Brush.Parse("#222824");
    private static readonly IBrush DisabledDarkFore = Brush.Parse("#6f7a72");
    private static readonly IBrush DisabledDarkBorder = Brush.Parse("#36403a");
    private static readonly IBrush DisabledLightBack = Brush.Parse("#e6eaef");
    private static readonly IBrush DisabledLightFore = Brush.Parse("#747e88");
    private static readonly IBrush DisabledLightBorder = Brush.Parse("#c7cfd8");

    /// <summary>Gives a button its colours, also under the mouse and while it is locked.</summary>
    public static void Paint(Button button, IBrush back, IBrush fore, IBrush border, HNMO.Tray.HostWindowTheme? theme = null)
    {
        var light = theme is not null && IsLight(theme);
        var hoverBorder = theme is not null ? ToBrush(theme.TextPrimary) : Light;
        var disabledBack = light ? DisabledLightBack : DisabledDarkBack;
        var disabledFore = light ? DisabledLightFore : DisabledDarkFore;
        var disabledBorder = light ? DisabledLightBorder : DisabledDarkBorder;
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

    public static (IBrush Back, IBrush Fore) Tone(string tone) => Tone(tone, HNMO.Tray.HostWindowTheme.Default);

    public static (IBrush Back, IBrush Fore) Tone(string tone, HNMO.Tray.HostWindowTheme theme) => tone switch
    {
        "healthy" => (GreenBackFor(theme), GreenFor(theme)),
        "warn" => (AmberBackFor(theme), AmberFor(theme)),
        "bad" => (RedBackFor(theme), RedFor(theme)),
        _ => (NeutralBackFor(theme), MutedFor(theme)),
    };

    public static (IBrush Back, IBrush Fore) RealmTone(string state) => RealmTone(state, HNMO.Tray.HostWindowTheme.Default);

    public static (IBrush Back, IBrush Fore) RealmTone(string state, HNMO.Tray.HostWindowTheme theme) => state switch
    {
        "ready" => (GreenBackFor(theme), GreenFor(theme)),
        "starting" or "restarting" => (AmberBackFor(theme), AmberFor(theme)),
        _ => (NeutralBackFor(theme), MutedFor(theme)),
    };

    public static StackPanel Page(params Control[] rows)
    {
        var stack = new StackPanel { Margin = new Thickness(6, 14, 18, 12) };
        stack.Children.AddRange(rows);
        return stack;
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

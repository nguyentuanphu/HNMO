// <copyright file="LauncherThemeColors.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using HNMO.ClientLauncher.Core;

/// <summary>
/// Canonical Mockup V2 dark olive + gold color palette for the macOS desktop launcher.
/// </summary>
public static class LauncherThemeColors
{
    /// <summary>Minimum line-height factor keeping stacked uppercase Vietnamese diacritics unclipped on macOS.</summary>
    public const double VietnameseLineHeightFactor = 1.5;

    private static readonly FontFamily MacSystemFont = new(".AppleSystemUIFont");
    private static bool _vietnameseTypographyRegistered;

    /// <summary>Primary window background hex (<c>#111613</c>).</summary>
    public const string BgWindowHex = "#111613";

    /// <summary>Elevated card surface hex (<c>#191F1B</c>).</summary>
    public const string BgCardHex = "#191F1B";

    /// <summary>Inner recessed card/list surface hex (<c>#1D251F</c>).</summary>
    public const string BgInnerHex = "#1D251F";

    /// <summary>Secondary button fill hex (<c>#232C25</c>).</summary>
    public const string BgButtonHex = "#232C25";

    /// <summary>Selected chip/card surface hex (<c>#283029</c>).</summary>
    public const string BgChipSelectedHex = "#283029";

    /// <summary>Muted olive border stroke hex (<c>#303B32</c>).</summary>
    public const string BorderMutedHex = "#303B32";

    /// <summary>Signature HNMO gold accent hex (<c>#F1C67E</c>).</summary>
    public const string GoldHex = "#F1C67E";

    /// <summary>Gold hover state hex (<c>#F7D496</c>).</summary>
    public const string GoldHoverHex = "#F7D496";

    /// <summary>Dark ink used on gold primary CTA buttons (<c>#1B1710</c>).</summary>
    public const string DarkInkHex = "#1B1710";

    /// <summary>Primary light text hex (<c>#ECEFEA</c>).</summary>
    public const string TextPrimaryHex = "#ECEFEA";

    /// <summary>Muted sage label text hex (<c>#98A29A</c>).</summary>
    public const string TextMutedHex = "#98A29A";

    /// <summary>Online status indicator green (<c>#59C47A</c>).</summary>
    public const string StatusOnlineHex = "#59C47A";

    /// <summary>Offline status indicator coral (<c>#D96B5E</c>).</summary>
    public const string StatusOfflineHex = "#D96B5E";

    /// <summary>Checking/warning status amber (<c>#E2B75B</c>).</summary>
    public const string StatusCheckingHex = "#E2B75B";

    /// <summary>Gets the window background color.</summary>
    public static Color BgWindow => Color.Parse(BgWindowHex);

    /// <summary>Gets the card background color.</summary>
    public static Color BgCard => Color.Parse(BgCardHex);

    /// <summary>Gets the inner surface color.</summary>
    public static Color BgInner => Color.Parse(BgInnerHex);

    /// <summary>Gets the secondary button color.</summary>
    public static Color BgButton => Color.Parse(BgButtonHex);

    /// <summary>Gets the selected chip/card color.</summary>
    public static Color BgChipSelected => Color.Parse(BgChipSelectedHex);

    /// <summary>Gets the muted border color.</summary>
    public static Color BorderMuted => Color.Parse(BorderMutedHex);

    /// <summary>Gets the signature HNMO gold accent color.</summary>
    public static Color Gold => Color.Parse(GoldHex);

    /// <summary>Gets the gold hover color.</summary>
    public static Color GoldHover => Color.Parse(GoldHoverHex);

    /// <summary>Gets the dark ink color for gold CTA text.</summary>
    public static Color DarkInk => Color.Parse(DarkInkHex);

    /// <summary>Gets the primary light foreground color.</summary>
    public static Color TextPrimary => Color.Parse(TextPrimaryHex);

    /// <summary>Gets the muted text color.</summary>
    public static Color TextMuted => Color.Parse(TextMutedHex);

    /// <summary>Gets the online green dot color.</summary>
    public static Color StatusOnline => Color.Parse(StatusOnlineHex);

    /// <summary>Gets the offline coral dot color.</summary>
    public static Color StatusOffline => Color.Parse(StatusOfflineHex);

    /// <summary>Gets the checking amber dot color.</summary>
    public static Color StatusChecking => Color.Parse(StatusCheckingHex);

    /// <summary>Returns the minimum line height for <paramref name="fontSize"/> so stacked uppercase Vietnamese marks fit inside the line.</summary>
    /// <param name="fontSize">The font size in DIPs.</param>
    /// <returns>The minimum line height in DIPs.</returns>
    public static double VietnameseLineHeight(double fontSize) => Math.Ceiling(fontSize * VietnameseLineHeightFactor);

    /// <summary>Registers global <see cref="TextBlock"/> class handlers applying macOS system font and Vietnamese-safe line height.</summary>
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

    /// <summary>Converts a <see cref="BrandRgb"/> to an Avalonia <see cref="Color"/>.</summary>
    /// <param name="rgb">The RGB color.</param>
    /// <returns>The Avalonia color.</returns>
    public static Color ToColor(BrandRgb rgb) => Color.FromRgb(rgb.R, rgb.G, rgb.B);

    /// <summary>Returns whether a background color is light enough for dark text and light theme controls.</summary>
    /// <param name="rgb">The RGB color.</param>
    /// <returns><c>true</c> for light backgrounds; otherwise <c>false</c>.</returns>
    public static bool IsLight(BrandRgb rgb) =>
        (0.299 * rgb.R) + (0.587 * rgb.G) + (0.114 * rgb.B) >= 140;

    /// <summary>Sets button, CheckBox, and Slider dynamic resource brushes on a window for the active palette.</summary>
    /// <param name="window">The window whose resources should be updated.</param>
    /// <param name="palette">The active brand palette.</param>
    public static void ApplyPaletteResources(Window window, LauncherBrandPalette palette)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(palette);

        var bgButton = new SolidColorBrush(ToColor(palette.BgButton));
        var bgHover = new SolidColorBrush(ToColor(palette.BgChipSelected));
        var borderMuted = new SolidColorBrush(ToColor(palette.BorderMuted));
        var borderHover = new SolidColorBrush(ToColor(palette.ControlBorder));
        var accent = new SolidColorBrush(ToColor(palette.Accent));
        var accentHover = new SolidColorBrush(ToColor(palette.AccentHover));
        var accentInk = new SolidColorBrush(ToColor(palette.AccentInk));
        var accentDisabledBack = new SolidColorBrush(ToColor(palette.PlayDisabledBack));
        var accentDisabledFore = new SolidColorBrush(ToColor(palette.PlayDisabledFore));
        var textPrimary = new SolidColorBrush(ToColor(palette.TextPrimary));

        var isLight = IsLight(palette.BgWindow);
        var btnDisabledBack = new SolidColorBrush(ToColor(isLight ? palette.PlayDisabledBack : palette.BgInner));
        var btnDisabledFore = new SolidColorBrush(ToColor(isLight ? palette.PlayDisabledFore : palette.TextMuted));
        window.Resources["HnmoBtnBack"] = bgButton;
        window.Resources["HnmoBtnHoverBack"] = bgHover;
        window.Resources["HnmoBtnFore"] = textPrimary;
        window.Resources["HnmoBtnBorder"] = borderMuted;
        window.Resources["HnmoBtnHoverBorder"] = borderHover;
        window.Resources["HnmoBtnDisabledBack"] = btnDisabledBack;
        window.Resources["HnmoBtnDisabledFore"] = btnDisabledFore;
        window.Resources["HnmoBtnDisabledBorder"] = borderMuted;
        window.Resources["HnmoAccent"] = accent;
        window.Resources["HnmoAccentHover"] = accentHover;
        window.Resources["HnmoAccentInk"] = accentInk;
        window.Resources["HnmoAccentDisabledBack"] = accentDisabledBack;
        window.Resources["HnmoAccentDisabledFore"] = accentDisabledFore;

        // Replace default Fluent OS blue accents on CheckBox and Slider with the active brand accent.
        foreach (var state in new[] { string.Empty, "PointerOver", "Pressed" })
        {
            window.Resources["CheckBoxCheckBackgroundFillChecked" + state] = accent;
            window.Resources["CheckBoxCheckBackgroundStrokeChecked" + state] = accent;
            window.Resources["CheckBoxCheckGlyphForegroundChecked" + state] = accentInk;
            window.Resources["SliderTrackValueFill" + state] = accent;
            window.Resources["SliderThumbBackground" + state] = state == "PointerOver" ? accentHover : accent;
            window.Resources["SliderTrackFill" + state] = borderMuted;
        }

        window.Resources["CheckBoxForegroundUnchecked"] = textPrimary;
        window.Resources["CheckBoxForegroundUncheckedPointerOver"] = textPrimary;
        window.Resources["CheckBoxForegroundChecked"] = textPrimary;
        window.Resources["CheckBoxForegroundCheckedPointerOver"] = textPrimary;
    }

    /// <summary>Applies the active brand palette and matching CheckBox/Slider resources to a sub-window.</summary>
    /// <param name="window">The window to theme.</param>
    /// <param name="palette">The active brand palette.</param>
    public static void ApplyWindowPalette(Window window, LauncherBrandPalette palette)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(palette);

        var isLight = IsLight(palette.BgWindow);
        window.RequestedThemeVariant = isLight ? ThemeVariant.Light : ThemeVariant.Dark;

        var bgWindow = new SolidColorBrush(ToColor(palette.BgWindow));
        var bgCard = new SolidColorBrush(ToColor(palette.BgCard));
        var bgInner = new SolidColorBrush(ToColor(palette.BgInner));
        var bgButton = new SolidColorBrush(ToColor(palette.BgButton));
        var bgHover = new SolidColorBrush(ToColor(palette.BgChipSelected));
        var borderMuted = new SolidColorBrush(ToColor(palette.BorderMuted));
        var accent = new SolidColorBrush(ToColor(palette.Accent));
        var accentHover = new SolidColorBrush(ToColor(palette.AccentHover));
        var accentInk = new SolidColorBrush(ToColor(palette.AccentInk));
        var accentOnPanel = new SolidColorBrush(ToColor(palette.AccentOnPanel));
        var textPrimary = new SolidColorBrush(ToColor(palette.TextPrimary));
        var textMuted = new SolidColorBrush(ToColor(palette.TextMuted));
        var warnBg = new SolidColorBrush(isLight ? Color.Parse("#FBE6E2") : Color.Parse("#2A2018"));
        var warnText = new SolidColorBrush(isLight ? Color.Parse("#8E2419") : Color.Parse("#F6C8C1"));
        var errorText = new SolidColorBrush(isLight ? Color.Parse("#A12A1C") : StatusOffline);

        window.Background = bgWindow;
        window.Foreground = new SolidColorBrush(ToColor(palette.TextOnWindow));
        ApplyPaletteResources(window, palette);

        if (window.Content is Control root)
        {
            ApplyControlPalette(
                root,
                bgWindow,
                bgCard,
                bgInner,
                bgButton,
                bgHover,
                borderMuted,
                accent,
                accentHover,
                accentInk,
                accentOnPanel,
                textPrimary,
                textMuted,
                warnBg,
                warnText,
                errorText);
        }
    }

    private static void EnsureVietnameseLineHeight(TextBlock tb)
    {
        if (OperatingSystem.IsMacOS() &&
            (tb.FontFamily == FontFamily.Default
             || string.Equals(tb.FontFamily.Name, "Helvetica", StringComparison.OrdinalIgnoreCase)
             || string.Equals(tb.FontFamily.Name, "Inter", StringComparison.OrdinalIgnoreCase)))
        {
            tb.FontFamily = MacSystemFont;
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

    private static void ApplyControlPalette(
        Control control,
        IBrush bgWindow,
        IBrush bgCard,
        IBrush bgInner,
        IBrush bgButton,
        IBrush bgHover,
        IBrush borderMuted,
        IBrush accent,
        IBrush accentHover,
        IBrush accentInk,
        IBrush accentOnPanel,
        IBrush textPrimary,
        IBrush textMuted,
        IBrush warnBg,
        IBrush warnText,
        IBrush errorText)
    {
        if (Equals(control.Tag, "QrFrame"))
        {
            return;
        }

        if (control is Border border)
        {
            if (border.Background is ISolidColorBrush bb)
            {
                if (bb.Color == BgCard)
                {
                    border.Background = bgCard;
                }
                else if (bb.Color == BgInner)
                {
                    border.Background = bgInner;
                }
                else if (bb.Color == BgWindow)
                {
                    border.Background = bgWindow;
                }
                else if (bb.Color == Color.Parse("#2A2018"))
                {
                    border.Background = warnBg;
                }
            }

            if (border.BorderBrush is ISolidColorBrush br && br.Color == BorderMuted)
            {
                border.BorderBrush = borderMuted;
            }
        }
        else if (control is TextBlock tb && tb.Foreground is ISolidColorBrush fg)
        {
            if (fg.Color == TextPrimary)
            {
                tb.Foreground = textPrimary;
            }
            else if (fg.Color == TextMuted)
            {
                tb.Foreground = textMuted;
            }
            else if (fg.Color == Gold)
            {
                tb.Foreground = accentOnPanel;
            }
            else if (fg.Color == Color.Parse("#F6C8C1"))
            {
                tb.Foreground = warnText;
            }
            else if (fg.Color == StatusOffline)
            {
                tb.Foreground = errorText;
            }
        }
        else if (control is TextBox box)
        {
            var isMuted = box.Foreground is ISolidColorBrush boxFg && boxFg.Color == TextMuted;
            box.Background = bgInner;
            box.BorderBrush = borderMuted;
            box.Foreground = isMuted ? textMuted : textPrimary;
        }
        else if (control is ComboBox combo)
        {
            combo.Background = bgInner;
            combo.BorderBrush = borderMuted;
            combo.Foreground = textPrimary;
        }
        else if (control is CheckBox check)
        {
            check.Foreground = textPrimary;
        }
        else if (control is Expander expander)
        {
            expander.Background = bgCard;
            expander.BorderBrush = borderMuted;
            expander.Foreground = textPrimary;
            expander.Resources["ExpanderHeaderBackground"] = bgCard;
            expander.Resources["ExpanderHeaderBackgroundPointerOver"] = bgHover;
            expander.Resources["ExpanderHeaderBackgroundPressed"] = bgHover;
            expander.Resources["ExpanderHeaderBorderBrush"] = borderMuted;
            expander.Resources["ExpanderHeaderBorderBrushPointerOver"] = borderMuted;
            expander.Resources["ExpanderHeaderBorderBrushPressed"] = borderMuted;
            expander.Resources["ExpanderHeaderForeground"] = textPrimary;
            expander.Resources["ExpanderHeaderForegroundPointerOver"] = textPrimary;
            expander.Resources["ExpanderHeaderForegroundPressed"] = textPrimary;
            expander.Resources["ExpanderContentBackground"] = bgCard;
            expander.Resources["ExpanderContentBorderBrush"] = borderMuted;
            expander.Resources["ExpanderChevronForeground"] = textMuted;
            expander.Resources["ExpanderChevronForegroundPointerOver"] = textPrimary;
            expander.Resources["ExpanderChevronForegroundPressed"] = textPrimary;
        }
        else if (control is Button button)
        {
            if (button.Classes.Contains("goldCta"))
            {
                button.Background = accent;
                button.Foreground = accentInk;
                button.BorderBrush = accent;
                button.Resources["ButtonBackgroundPointerOver"] = accentHover;
                button.Resources["ButtonBackgroundPressed"] = accentHover;
                button.Resources["ButtonForegroundPointerOver"] = accentInk;
                button.Resources["ButtonForegroundPressed"] = accentInk;
            }
            else if (button.Classes.Contains("secondary"))
            {
                button.Background = bgButton;
                button.Foreground = textPrimary;
                button.BorderBrush = borderMuted;
                button.Resources["ButtonBackgroundPointerOver"] = bgHover;
                button.Resources["ButtonBackgroundPressed"] = bgHover;
                button.Resources["ButtonForegroundPointerOver"] = textPrimary;
                button.Resources["ButtonForegroundPressed"] = textPrimary;
            }
        }

        if (control is Panel panel)
        {
            foreach (var child in panel.Children)
            {
                ApplyControlPalette(
                    child,
                    bgWindow,
                    bgCard,
                    bgInner,
                    bgButton,
                    bgHover,
                    borderMuted,
                    accent,
                    accentHover,
                    accentInk,
                    accentOnPanel,
                    textPrimary,
                    textMuted,
                    warnBg,
                    warnText,
                    errorText);
            }
        }
        else if (control is Decorator decorator && decorator.Child is Control child)
        {
            ApplyControlPalette(
                child,
                bgWindow,
                bgCard,
                bgInner,
                bgButton,
                bgHover,
                borderMuted,
                accent,
                accentHover,
                accentInk,
                accentOnPanel,
                textPrimary,
                textMuted,
                warnBg,
                warnText,
                errorText);
        }
        else if (control is ContentControl contentControl && contentControl.Content is Control inner)
        {
            ApplyControlPalette(
                inner,
                bgWindow,
                bgCard,
                bgInner,
                bgButton,
                bgHover,
                borderMuted,
                accent,
                accentHover,
                accentInk,
                accentOnPanel,
                textPrimary,
                textMuted,
                warnBg,
                warnText,
                errorText);
        }
    }
}

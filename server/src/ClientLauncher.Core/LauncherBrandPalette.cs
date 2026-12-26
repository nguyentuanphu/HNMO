// <copyright file="LauncherBrandPalette.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Globalization;

/// <summary>
/// Resolves the host's optional brand colors (<c>accent</c>, <c>background</c>, <c>panel</c>, <c>text</c>)
/// into a readable launcher palette for both the Windows and macOS desktop launchers, falling back
/// per-color to the green HNMO defaults when missing or invalid and enforcing WCAG 4.5:1 text contrast.
/// </summary>
public sealed class LauncherBrandPalette
{
    /// <summary>Minimum WCAG 2.1 contrast ratio required for launcher text.</summary>
    public const double MinimumTextContrast = 4.5;

    private static readonly BrandRgb DefaultBgWindow = new(0x11, 0x16, 0x13);
    private static readonly BrandRgb DefaultBgCard = new(0x19, 0x1F, 0x1B);
    private static readonly BrandRgb DefaultBgInner = new(0x1D, 0x25, 0x1F);
    private static readonly BrandRgb DefaultBgButton = new(0x23, 0x2C, 0x25);
    private static readonly BrandRgb DefaultBgChipSelected = new(0x28, 0x30, 0x29);
    private static readonly BrandRgb DefaultBorderMuted = new(0x30, 0x3B, 0x32);
    private static readonly BrandRgb DefaultControlBorder = new(0x63, 0x76, 0x67);
    private static readonly BrandRgb DefaultAccent = new(0xF1, 0xC6, 0x7E);
    private static readonly BrandRgb DefaultAccentHover = new(0xF7, 0xD4, 0x96);
    private static readonly BrandRgb DefaultDarkInk = new(0x1B, 0x17, 0x10);
    private static readonly BrandRgb DefaultTextPrimary = new(0xEC, 0xEF, 0xEA);
    private static readonly BrandRgb DefaultTextMuted = new(0x98, 0xA2, 0x9A);
    private static readonly BrandRgb DefaultPlayDisabledBack = new(0x2C, 0x34, 0x2E);
    private static readonly BrandRgb DefaultPlayDisabledFore = new(0xC4, 0xD0, 0xC7);

    private static readonly BrandRgb SafeDarkText = new(0x11, 0x16, 0x13);
    private static readonly BrandRgb SafeLightText = new(0xF7, 0xFA, 0xF8);
    private static readonly BrandRgb PureBlack = new(0x00, 0x00, 0x00);
    private static readonly BrandRgb PureWhite = new(0xFF, 0xFF, 0xFF);

    private LauncherBrandPalette(
        BrandRgb bgWindow,
        BrandRgb bgCard,
        BrandRgb bgInner,
        BrandRgb bgButton,
        BrandRgb bgChipSelected,
        BrandRgb borderMuted,
        BrandRgb accent,
        BrandRgb accentHover,
        BrandRgb accentInk,
        BrandRgb accentOnPanel,
        BrandRgb textOnWindow,
        BrandRgb textPrimary,
        BrandRgb textMuted,
        BrandRgb playDisabledBack,
        BrandRgb playDisabledFore)
    {
        this.BgWindow = bgWindow;
        this.BgCard = bgCard;
        this.BgInner = bgInner;
        this.BgButton = bgButton;
        this.BgChipSelected = bgChipSelected;
        this.BorderMuted = borderMuted;
        this.Accent = accent;
        this.AccentHover = accentHover;
        this.AccentInk = accentInk;
        this.AccentOnPanel = accentOnPanel;
        this.TextOnWindow = textOnWindow;
        this.TextPrimary = textPrimary;
        this.TextMuted = textMuted;
        this.PlayDisabledBack = playDisabledBack;
        this.PlayDisabledFore = playDisabledFore;
    }

    /// <summary>Gets the canonical green HNMO launcher palette.</summary>
    public static LauncherBrandPalette Default { get; } = new(
        DefaultBgWindow,
        DefaultBgCard,
        DefaultBgInner,
        DefaultBgButton,
        DefaultBgChipSelected,
        DefaultBorderMuted,
        DefaultAccent,
        DefaultAccentHover,
        DefaultDarkInk,
        DefaultAccent,
        DefaultTextPrimary,
        DefaultTextPrimary,
        DefaultTextMuted,
        DefaultPlayDisabledBack,
        DefaultPlayDisabledFore);

    /// <summary>Gets the main window background color.</summary>
    public BrandRgb BgWindow { get; }

    /// <summary>Gets the elevated card/panel surface color.</summary>
    public BrandRgb BgCard { get; }

    /// <summary>Gets the recessed inner surface color.</summary>
    public BrandRgb BgInner { get; }

    /// <summary>Gets the secondary button background color.</summary>
    public BrandRgb BgButton { get; }

    /// <summary>Gets the selected realm/server chip background color.</summary>
    public BrandRgb BgChipSelected { get; }

    /// <summary>Gets the muted border color for card frames and dividers.</summary>
    public BrandRgb BorderMuted { get; }

    /// <summary>Gets the control edge border color (&gt;= 3:1 against <see cref="BgCard"/>).</summary>
    public BrandRgb ControlBorder => EnsureContrast(
        this.BorderMuted.Equals(DefaultBorderMuted) ? DefaultControlBorder : this.BorderMuted,
        this.BgCard,
        3.0);

    /// <summary>Gets the primary brand accent color (CTA button, highlights, badge).</summary>
    public BrandRgb Accent { get; }

    /// <summary>Gets the hover color for the primary accent button.</summary>
    public BrandRgb AccentHover { get; }

    /// <summary>Gets the readable ink color drawn on top of <see cref="Accent"/>.</summary>
    public BrandRgb AccentInk { get; }

    /// <summary>Gets the accent foreground color adjusted for 4.5:1 readability on <see cref="BgCard"/>.</summary>
    public BrandRgb AccentOnPanel { get; }

    /// <summary>Gets the primary text color adjusted for 4.5:1 readability on <see cref="BgWindow"/>.</summary>
    public BrandRgb TextOnWindow { get; }

    /// <summary>Gets the primary text color adjusted for 4.5:1 readability on <see cref="BgCard"/> and <see cref="BgInner"/>.</summary>
    public BrandRgb TextPrimary { get; }

    /// <summary>Gets the muted/secondary text color adjusted for 4.5:1 readability.</summary>
    public BrandRgb TextMuted { get; }

    /// <summary>Gets the disabled primary CTA background color.</summary>
    public BrandRgb PlayDisabledBack { get; }

    /// <summary>Gets the disabled primary CTA foreground color.</summary>
    public BrandRgb PlayDisabledFore { get; }

    /// <summary>Resolves a palette from optional host brand hex strings (<c>#RRGGBB</c>).</summary>
    /// <param name="accentColor">Optional brand accent hex.</param>
    /// <param name="backgroundColor">Optional brand window background hex.</param>
    /// <param name="panelColor">Optional brand panel/card hex.</param>
    /// <param name="textColor">Optional brand primary text hex.</param>
    /// <returns>A resolved palette with guaranteed 4.5:1 text contrast.</returns>
    public static LauncherBrandPalette FromBrand(
        string? accentColor,
        string? backgroundColor,
        string? panelColor,
        string? textColor)
    {
        var hasAccent = TryParseHexColor(accentColor, out var accent);
        var hasBg = TryParseHexColor(backgroundColor, out var bgWindow);
        var hasPanel = TryParseHexColor(panelColor, out var bgCard);
        var hasText = TryParseHexColor(textColor, out var rawText);

        if (!hasAccent && !hasBg && !hasPanel && !hasText)
        {
            return Default;
        }

        if (!hasAccent)
        {
            accent = DefaultAccent;
        }

        if (!hasBg)
        {
            bgWindow = DefaultBgWindow;
        }

        if (!hasPanel)
        {
            bgCard = DefaultBgCard;
        }

        if (!hasText)
        {
            rawText = DefaultTextPrimary;
        }

        var panelIsLight = RelativeLuminance(bgCard) > 0.35;
        var bgInner = hasPanel
            ? (panelIsLight ? Blend(bgCard, SafeDarkText, 0.05) : Blend(bgCard, SafeLightText, 0.04))
            : DefaultBgInner;
        var bgButton = hasPanel
            ? (panelIsLight ? Blend(bgCard, SafeDarkText, 0.10) : Blend(bgCard, SafeLightText, 0.08))
            : DefaultBgButton;
        var bgChipSelected = hasPanel
            ? (panelIsLight ? Blend(bgCard, accent, 0.16) : Blend(bgCard, SafeLightText, 0.11))
            : DefaultBgChipSelected;
        var borderMuted = hasPanel
            ? (panelIsLight ? Blend(bgCard, SafeDarkText, 0.18) : Blend(bgCard, SafeLightText, 0.14))
            : DefaultBorderMuted;

        var accentHover = RelativeLuminance(accent) > 0.55
            ? Blend(accent, SafeDarkText, 0.10)
            : Blend(accent, SafeLightText, 0.14);

        var accentInk = EnsureContrast(DefaultDarkInk, accent);
        var textOnWindow = EnsureContrast(rawText, bgWindow);
        var textPrimary = EnsureContrastOnSurfaces(rawText, bgCard, bgInner, bgButton);
        bgInner = MoveSurfaceForContrast(bgInner, bgCard, textPrimary);
        bgButton = MoveSurfaceForContrast(bgButton, bgCard, textPrimary);
        bgChipSelected = MoveSurfaceForContrast(bgChipSelected, bgCard, textPrimary);
        var accentOnPanel = EnsureContrastOnSurfaces(accent, bgCard, bgInner, bgChipSelected);

        var targetMuted = hasText || hasPanel || hasBg
            ? Blend(textPrimary, bgCard, 0.28)
            : DefaultTextMuted;
        var textMuted = EnsureMutedContrast(targetMuted, textPrimary, bgCard, bgWindow);

        var playDisabledBack = hasPanel ? bgButton : DefaultPlayDisabledBack;
        var playDisabledFore = EnsureContrast(
            hasPanel ? textMuted : DefaultPlayDisabledFore,
            playDisabledBack);

        return new LauncherBrandPalette(
            bgWindow,
            bgCard,
            bgInner,
            bgButton,
            bgChipSelected,
            borderMuted,
            accent,
            accentHover,
            accentInk,
            accentOnPanel,
            textOnWindow,
            textPrimary,
            textMuted,
            playDisabledBack,
            playDisabledFore);
    }

    /// <summary>Parses a <c>#RRGGBB</c> hex color string.</summary>
    /// <param name="raw">The raw string.</param>
    /// <param name="color">The parsed color.</param>
    /// <returns><c>true</c> if valid <c>#RRGGBB</c>; otherwise <c>false</c>.</returns>
    public static bool TryParseHexColor(string? raw, out BrandRgb color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length != 7 || trimmed[0] != '#')
        {
            return false;
        }

        if (byte.TryParse(trimmed.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r)
            && byte.TryParse(trimmed.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g)
            && byte.TryParse(trimmed.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
        {
            color = new BrandRgb(r, g, b);
            return true;
        }

        return false;
    }

    /// <summary>Computes the WCAG 2.1 contrast ratio between two colors (1.0 to 21.0).</summary>
    /// <param name="first">The first color.</param>
    /// <param name="second">The second color.</param>
    /// <returns>The contrast ratio.</returns>
    public static double ContrastRatio(BrandRgb first, BrandRgb second)
    {
        var l1 = RelativeLuminance(first);
        var l2 = RelativeLuminance(second);
        var lighter = Math.Max(l1, l2);
        var darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double RelativeLuminance(BrandRgb color)
    {
        static double Linearize(byte channel)
        {
            var srgb = channel / 255.0;
            return srgb <= 0.03928 ? srgb / 12.92 : Math.Pow((srgb + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Linearize(color.R)) + (0.7152 * Linearize(color.G)) + (0.0722 * Linearize(color.B));
    }

    private static BrandRgb EnsureContrast(BrandRgb candidate, BrandRgb background, double minimum = MinimumTextContrast)
    {
        if (ContrastRatio(candidate, background) >= minimum)
        {
            return candidate;
        }

        var darkContrast = ContrastRatio(SafeDarkText, background);
        var lightContrast = ContrastRatio(SafeLightText, background);
        var bestSafe = darkContrast >= lightContrast ? SafeDarkText : SafeLightText;
        if (Math.Max(darkContrast, lightContrast) >= minimum)
        {
            return bestSafe;
        }

        return ContrastRatio(PureBlack, background) >= ContrastRatio(PureWhite, background) ? PureBlack : PureWhite;
    }

    private static BrandRgb EnsureContrastOnSurfaces(BrandRgb candidate, BrandRgb primary, BrandRgb secondary, BrandRgb tertiary)
    {
        if (ContrastRatio(candidate, primary) >= MinimumTextContrast
            && ContrastRatio(candidate, secondary) >= MinimumTextContrast
            && ContrastRatio(candidate, tertiary) >= MinimumTextContrast)
        {
            return candidate;
        }

        var darkMin = MinContrast(SafeDarkText, primary, secondary, tertiary);
        var lightMin = MinContrast(SafeLightText, primary, secondary, tertiary);
        if (Math.Max(darkMin, lightMin) >= MinimumTextContrast)
        {
            return darkMin >= lightMin ? SafeDarkText : SafeLightText;
        }

        var blackMin = MinContrast(PureBlack, primary, secondary, tertiary);
        var whiteMin = MinContrast(PureWhite, primary, secondary, tertiary);
        if (Math.Max(blackMin, whiteMin) >= MinimumTextContrast)
        {
            return blackMin >= whiteMin ? PureBlack : PureWhite;
        }

        // If the panel color itself makes 4.5 impossible across all three, pick the best on primary; surfaces will move toward primary.
        return ContrastRatio(PureBlack, primary) >= ContrastRatio(PureWhite, primary) ? PureBlack : PureWhite;
    }

    private static double MinContrast(BrandRgb fg, BrandRgb a, BrandRgb b, BrandRgb c)
        => Math.Min(ContrastRatio(fg, a), Math.Min(ContrastRatio(fg, b), ContrastRatio(fg, c)));

    private static BrandRgb MoveSurfaceForContrast(BrandRgb surface, BrandRgb panel, BrandRgb text)
    {
        if (ContrastRatio(text, surface) >= MinimumTextContrast)
        {
            return surface;
        }

        for (var step = 1; step <= 10; step++)
        {
            var moved = Blend(surface, panel, step / 10.0);
            if (ContrastRatio(text, moved) >= MinimumTextContrast)
            {
                return moved;
            }
        }

        return panel;
    }

    private static BrandRgb EnsureMutedContrast(BrandRgb muted, BrandRgb primaryText, BrandRgb bgCard, BrandRgb bgWindow)
    {
        for (var step = 0; step <= 10; step++)
        {
            var candidate = step == 0 ? muted : Blend(muted, primaryText, step / 10.0);
            if (ContrastRatio(candidate, bgCard) >= MinimumTextContrast
                && ContrastRatio(candidate, bgWindow) >= MinimumTextContrast)
            {
                return candidate;
            }
        }

        return EnsureContrast(primaryText, bgCard);
    }

    private static BrandRgb Blend(BrandRgb from, BrandRgb to, double amount)
    {
        var t = Math.Clamp(amount, 0.0, 1.0);
        return new BrandRgb(
            (byte)Math.Round(from.R + ((to.R - from.R) * t)),
            (byte)Math.Round(from.G + ((to.G - from.G) * t)),
            (byte)Math.Round(from.B + ((to.B - from.B) * t)));
    }
}

/// <summary>An 8-bit sRGB color triple.</summary>
/// <param name="R">Red channel.</param>
/// <param name="G">Green channel.</param>
/// <param name="B">Blue channel.</param>
public readonly record struct BrandRgb(byte R, byte G, byte B);

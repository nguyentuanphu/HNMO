// <copyright file="LauncherThemeColors.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs;

using Avalonia.Media;
using HNMO.ClientLauncher.Core;

/// <summary>
/// Canonical Mockup V2 dark olive + gold color palette for the macOS desktop launcher.
/// </summary>
public static class LauncherThemeColors
{
    /// <summary>Converts a <see cref="BrandRgb"/> to an Avalonia <see cref="Color"/>.</summary>
    /// <param name="rgb">The RGB color.</param>
    /// <returns>The Avalonia color.</returns>
    public static Color ToColor(BrandRgb rgb) => Color.FromRgb(rgb.R, rgb.G, rgb.B);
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
}

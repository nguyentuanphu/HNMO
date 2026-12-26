// <copyright file="HostWindowColours.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using HNMO.Interfaces;
using HNMO.Web;

/// <summary>The colours of the server launcher: the host's own, or one of the five themes which the host chose from a paired device.</summary>
internal static class HostWindowColours
{
    /// <summary>HNMO's own look.</summary>
    public const string DefaultTheme = "green";

    private static readonly Dictionary<string, ControlV2Brand> Themes = new(StringComparer.Ordinal)
    {
        [DefaultTheme] = new(null, null, null, null),
        ["blue"] = new("#7dd3fc", "#070b12", "#0e1624", "#f1f5f9"),
        ["gold"] = new("#fef08a", "#15130f", "#1e1b15", "#f4efe6"),
        ["red"] = new("#f49bb4", "#161111", "#201818", "#f4eceb"),
        ["violet"] = new("#c4b5fd", "#121018", "#1a1724", "#f0edf7"),
    };

    /// <summary>Tells whether there is such a theme.</summary>
    /// <param name="theme">The name.</param>
    /// <returns><see langword="true"/>, if there is.</returns>
    public static bool IsTheme(string theme) => Themes.ContainsKey(theme);

    /// <summary>Gets the chosen theme.</summary>
    /// <param name="settings">The settings of the host.</param>
    /// <returns>The name of the theme; HNMO's own for an unknown one.</returns>
    public static string ThemeOf(HostSettings? settings)
        => settings?.WindowTheme is { } theme && IsTheme(theme) ? theme : DefaultTheme;

    /// <summary>Gets the colours which the host set for the brand of the server.</summary>
    /// <param name="settings">The settings of the host.</param>
    /// <param name="saveDir">The save folder.</param>
    /// <returns>The colours; <see langword="null"/>, if none is set or this server may not have an own brand.</returns>
    public static ControlV2Brand? BrandOf(HostSettings? settings, string? saveDir)
    {
        static string? Colour(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
        if (settings?.Brand is not { } brand
            || !HNMO.Integrity.BridgeRuntimeFeaturePolicy.IsFeatureAllowed("whitelabel-classic:whitelabel-client", saveDir))
        {
            return null;
        }

        var colours = new ControlV2Brand(Colour(brand.AccentColor), Colour(brand.BackgroundColor), Colour(brand.PanelColor), Colour(brand.TextColor));
        return colours == Themes[DefaultTheme] ? null : colours;
    }

    /// <summary>Gets the colours for the server launcher: the brand goes before the theme.</summary>
    /// <param name="settings">The settings of the host.</param>
    /// <param name="saveDir">The save folder.</param>
    /// <returns>The colours; empty ones stand for HNMO's own look.</returns>
    public static ControlV2Brand Of(HostSettings? settings, string? saveDir)
        => BrandOf(settings, saveDir) ?? Themes[ThemeOf(settings)];
}

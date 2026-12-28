// <copyright file="WebsiteThemeLabels.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Globalization;

/// <summary>Culture-aware label helpers for <see cref="WebsiteTheme"/> values.</summary>
public static class WebsiteThemeLabels
{
    /// <summary>Gets the localized theme field caption.</summary>
    public static string Caption => GetString(nameof(Properties.WebsiteTheme.Caption));

    /// <summary>Gets the localized theme field description.</summary>
    public static string Description => GetString(nameof(Properties.WebsiteTheme.Description));

    /// <summary>Gets the localized global theme description.</summary>
    public static string GlobalDescription => GetString(nameof(Properties.WebsiteTheme.GlobalDescription));

    /// <summary>Gets the localized Classic theme label.</summary>
    public static string Classic => GetString(nameof(Properties.WebsiteTheme.Classic));

    /// <summary>Gets the localized Azure theme label.</summary>
    public static string Azure => GetString(nameof(Properties.WebsiteTheme.Azure));

    /// <summary>Gets the localized Ember theme label.</summary>
    public static string Ember => GetString(nameof(Properties.WebsiteTheme.Ember));

    /// <summary>Gets the localized Jade theme label.</summary>
    public static string Jade => GetString(nameof(Properties.WebsiteTheme.Jade));

    /// <summary>Gets the localized Violet theme label.</summary>
    public static string Violet => GetString(nameof(Properties.WebsiteTheme.Violet));

    /// <summary>Gets the localized Parchment theme label.</summary>
    public static string Parchment => GetString(nameof(Properties.WebsiteTheme.Parchment));

    /// <summary>Gets the localized display name for <paramref name="theme"/>.</summary>
    /// <param name="theme">The website theme.</param>
    /// <param name="culture">Optional culture override.</param>
    /// <returns>The localized display name.</returns>
    public static string GetDisplayName(WebsiteTheme theme, CultureInfo? culture = null)
        => GetString(theme.ToString(), culture);

    private static string GetString(string key, CultureInfo? culture = null)
        => Properties.WebsiteTheme.ResourceManager.GetString(key, culture ?? Properties.WebsiteTheme.Culture) ?? key;
}

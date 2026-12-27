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

    /// <summary>Gets the localized display name for <paramref name="theme"/>.</summary>
    /// <param name="theme">The website theme.</param>
    /// <param name="culture">Optional culture override.</param>
    /// <returns>The localized display name.</returns>
    public static string GetDisplayName(WebsiteTheme theme, CultureInfo? culture = null)
        => GetString(theme.ToString(), culture);

    private static string GetString(string key, CultureInfo? culture = null)
        => Properties.WebsiteTheme.ResourceManager.GetString(key, culture ?? Properties.WebsiteTheme.Culture) ?? key;
}

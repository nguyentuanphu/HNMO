// <copyright file="WebsiteServerPageLabels.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Globalization;
using HNMO.GameLogic.Properties;

/// <summary>Culture-aware label helpers for public website server page settings.</summary>
public static class WebsiteServerPageLabels
{
    /// <summary>Gets the section description.</summary>
    public static string Description => GetString(nameof(WebsiteServerPage.Description));

    /// <summary>Gets a localized label by resource key.</summary>
    /// <param name="key">The <see cref="WebsiteServerPage"/> resource key.</param>
    /// <param name="culture">Optional culture override.</param>
    /// <returns>The localized label text.</returns>
    public static string GetLabel(string key, CultureInfo? culture = null)
        => GetString(key, culture);

    private static string GetString(string key, CultureInfo? culture = null)
        => WebsiteServerPage.ResourceManager.GetString(key, culture ?? WebsiteServerPage.Culture) ?? key;
}

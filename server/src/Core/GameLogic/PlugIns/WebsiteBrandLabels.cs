// <copyright file="WebsiteBrandLabels.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Globalization;

/// <summary>Culture-aware label helpers for website brand settings.</summary>
public static class WebsiteBrandLabels
{
    /// <summary>Gets the section caption.</summary>
    public static string Caption => GetString(nameof(Properties.WebsiteBrand.Caption));

    /// <summary>Gets the section description.</summary>
    public static string Description => GetString(nameof(Properties.WebsiteBrand.Description));

    /// <summary>Gets the website link field caption.</summary>
    public static string WebsiteLinkCaption => GetString(nameof(Properties.WebsiteBrand.WebsiteLinkCaption));

    /// <summary>Gets the logo URL field caption.</summary>
    public static string LogoCaption => GetString(nameof(Properties.WebsiteBrand.LogoCaption));

    /// <summary>Gets the short description field caption.</summary>
    public static string ShortDescriptionCaption => GetString(nameof(Properties.WebsiteBrand.ShortDescriptionCaption));

    /// <summary>Gets the color validation message.</summary>
    public static string ColorValidation => GetString(nameof(Properties.WebsiteBrand.ColorValidation));

    private static string GetString(string key, CultureInfo? culture = null)
        => Properties.WebsiteBrand.ResourceManager.GetString(key, culture ?? Properties.WebsiteBrand.Culture) ?? key;
}

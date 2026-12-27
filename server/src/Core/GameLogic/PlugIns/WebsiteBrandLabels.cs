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

    /// <summary>Gets the logo URL field caption.</summary>
    public static string LogoCaption => GetString(nameof(Properties.WebsiteBrand.LogoCaption));

    /// <summary>Gets the logo URL field description.</summary>
    public static string LogoDescription => GetString(nameof(Properties.WebsiteBrand.LogoDescription));

    /// <summary>Gets the accent color field caption.</summary>
    public static string AccentCaption => GetString(nameof(Properties.WebsiteBrand.AccentCaption));

    /// <summary>Gets the accent color field description.</summary>
    public static string AccentDescription => GetString(nameof(Properties.WebsiteBrand.AccentDescription));

    /// <summary>Gets the background color field caption.</summary>
    public static string BackgroundCaption => GetString(nameof(Properties.WebsiteBrand.BackgroundCaption));

    /// <summary>Gets the background color field description.</summary>
    public static string BackgroundDescription => GetString(nameof(Properties.WebsiteBrand.BackgroundDescription));

    /// <summary>Gets the panel color field caption.</summary>
    public static string PanelCaption => GetString(nameof(Properties.WebsiteBrand.PanelCaption));

    /// <summary>Gets the panel color field description.</summary>
    public static string PanelDescription => GetString(nameof(Properties.WebsiteBrand.PanelDescription));

    /// <summary>Gets the text color field caption.</summary>
    public static string TextCaption => GetString(nameof(Properties.WebsiteBrand.TextCaption));

    /// <summary>Gets the text color field description.</summary>
    public static string TextDescription => GetString(nameof(Properties.WebsiteBrand.TextDescription));

    /// <summary>Gets the color validation message.</summary>
    public static string ColorValidation => GetString(nameof(Properties.WebsiteBrand.ColorValidation));

    /// <summary>Gets the logo length validation message.</summary>
    public static string LogoLengthValidation => GetString(nameof(Properties.WebsiteBrand.LogoLengthValidation));

    /// <summary>Gets the logo format validation message.</summary>
    public static string LogoFormatValidation => GetString(nameof(Properties.WebsiteBrand.LogoFormatValidation));

    /// <summary>Gets the short description field caption.</summary>
    public static string ShortDescriptionCaption => GetString(nameof(Properties.WebsiteBrand.ShortDescriptionCaption));

    /// <summary>Gets the short description field description.</summary>
    public static string ShortDescriptionDescription => GetString(nameof(Properties.WebsiteBrand.ShortDescriptionDescription));

    /// <summary>Gets the website link field caption.</summary>
    public static string WebsiteLinkCaption => GetString(nameof(Properties.WebsiteBrand.WebsiteLinkCaption));

    /// <summary>Gets the website link field description.</summary>
    public static string WebsiteLinkDescription => GetString(nameof(Properties.WebsiteBrand.WebsiteLinkDescription));

    /// <summary>Gets the short description length validation message.</summary>
    public static string ShortDescriptionLengthValidation => GetString(nameof(Properties.WebsiteBrand.ShortDescriptionLengthValidation));

    /// <summary>Gets the website link format validation message.</summary>
    public static string WebsiteLinkFormatValidation => GetString(nameof(Properties.WebsiteBrand.WebsiteLinkFormatValidation));

    private static string GetString(string key, CultureInfo? culture = null)
        => Properties.WebsiteBrand.ResourceManager.GetString(key, culture ?? Properties.WebsiteBrand.Culture) ?? key;
}

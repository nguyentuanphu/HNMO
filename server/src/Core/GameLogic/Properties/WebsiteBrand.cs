// <copyright file="WebsiteBrand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Properties;

using System.ComponentModel;
using System.Globalization;
using System.Resources;

/// <summary>Localized labels and validation messages for website branding.</summary>
public class WebsiteBrand
{
    internal WebsiteBrand()
    {
    }

    /// <summary>Gets the resource manager.</summary>
    [EditorBrowsable(EditorBrowsableState.Advanced)]
    public static ResourceManager ResourceManager { get; } = new("HNMO.GameLogic.Properties.WebsiteBrand", typeof(WebsiteBrand).Assembly);

    /// <summary>Gets or sets the culture used for lookups.</summary>
    [EditorBrowsable(EditorBrowsableState.Advanced)]
    public static CultureInfo? Culture { get; set; }

    /// <summary>Gets <c>AccentCaption</c>.</summary>
    public static string AccentCaption => GetText(nameof(AccentCaption));

    /// <summary>Gets <c>AccentDescription</c>.</summary>
    public static string AccentDescription => GetText(nameof(AccentDescription));

    /// <summary>Gets <c>BackgroundCaption</c>.</summary>
    public static string BackgroundCaption => GetText(nameof(BackgroundCaption));

    /// <summary>Gets <c>BackgroundDescription</c>.</summary>
    public static string BackgroundDescription => GetText(nameof(BackgroundDescription));

    /// <summary>Gets <c>Caption</c>.</summary>
    public static string Caption => GetText(nameof(Caption));

    /// <summary>Gets <c>ColorValidation</c>.</summary>
    public static string ColorValidation => GetText(nameof(ColorValidation));

    /// <summary>Gets <c>Description</c>.</summary>
    public static string Description => GetText(nameof(Description));

    /// <summary>Gets <c>LogoCaption</c>.</summary>
    public static string LogoCaption => GetText(nameof(LogoCaption));

    /// <summary>Gets <c>LogoDescription</c>.</summary>
    public static string LogoDescription => GetText(nameof(LogoDescription));

    /// <summary>Gets <c>LogoFormatValidation</c>.</summary>
    public static string LogoFormatValidation => GetText(nameof(LogoFormatValidation));

    /// <summary>Gets <c>LogoLengthValidation</c>.</summary>
    public static string LogoLengthValidation => GetText(nameof(LogoLengthValidation));

    /// <summary>Gets <c>PanelCaption</c>.</summary>
    public static string PanelCaption => GetText(nameof(PanelCaption));

    /// <summary>Gets <c>PanelDescription</c>.</summary>
    public static string PanelDescription => GetText(nameof(PanelDescription));

    /// <summary>Gets <c>ShortDescriptionCaption</c>.</summary>
    public static string ShortDescriptionCaption => GetText(nameof(ShortDescriptionCaption));

    /// <summary>Gets <c>ShortDescriptionDescription</c>.</summary>
    public static string ShortDescriptionDescription => GetText(nameof(ShortDescriptionDescription));

    /// <summary>Gets <c>ShortDescriptionLengthValidation</c>.</summary>
    public static string ShortDescriptionLengthValidation => GetText(nameof(ShortDescriptionLengthValidation));

    /// <summary>Gets <c>TextCaption</c>.</summary>
    public static string TextCaption => GetText(nameof(TextCaption));

    /// <summary>Gets <c>TextDescription</c>.</summary>
    public static string TextDescription => GetText(nameof(TextDescription));

    /// <summary>Gets <c>WebsiteLinkCaption</c>.</summary>
    public static string WebsiteLinkCaption => GetText(nameof(WebsiteLinkCaption));

    /// <summary>Gets <c>WebsiteLinkDescription</c>.</summary>
    public static string WebsiteLinkDescription => GetText(nameof(WebsiteLinkDescription));

    /// <summary>Gets <c>WebsiteLinkFormatValidation</c>.</summary>
    public static string WebsiteLinkFormatValidation => GetText(nameof(WebsiteLinkFormatValidation));

    private static string GetText(string key) => ResourceManager.GetString(key, Culture)!;
}

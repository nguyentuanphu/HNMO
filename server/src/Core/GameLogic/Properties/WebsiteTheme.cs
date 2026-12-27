// <copyright file="WebsiteTheme.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Properties;

using System.ComponentModel;
using System.Globalization;
using System.Resources;

/// <summary>Localized display names and descriptions for website themes.</summary>
public class WebsiteTheme
{
    internal WebsiteTheme()
    {
    }

    /// <summary>Gets the resource manager.</summary>
    [EditorBrowsable(EditorBrowsableState.Advanced)]
    public static ResourceManager ResourceManager { get; } = new("HNMO.GameLogic.Properties.WebsiteTheme", typeof(WebsiteTheme).Assembly);

    /// <summary>Gets or sets the culture used for lookups.</summary>
    [EditorBrowsable(EditorBrowsableState.Advanced)]
    public static CultureInfo? Culture { get; set; }

    /// <summary>Gets <c>Azure</c>.</summary>
    public static string Azure => GetText(nameof(Azure));

    /// <summary>Gets <c>Caption</c>.</summary>
    public static string Caption => GetText(nameof(Caption));

    /// <summary>Gets <c>Classic</c>.</summary>
    public static string Classic => GetText(nameof(Classic));

    /// <summary>Gets <c>Description</c>.</summary>
    public static string Description => GetText(nameof(Description));

    /// <summary>Gets <c>Ember</c>.</summary>
    public static string Ember => GetText(nameof(Ember));

    /// <summary>Gets <c>GlobalDescription</c>.</summary>
    public static string GlobalDescription => GetText(nameof(GlobalDescription));

    /// <summary>Gets <c>Jade</c>.</summary>
    public static string Jade => GetText(nameof(Jade));

    /// <summary>Gets <c>Parchment</c>.</summary>
    public static string Parchment => GetText(nameof(Parchment));

    /// <summary>Gets <c>Violet</c>.</summary>
    public static string Violet => GetText(nameof(Violet));

    private static string GetText(string key) => ResourceManager.GetString(key, Culture)!;
}

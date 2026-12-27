// <copyright file="WebsiteServerPage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Properties;

using System.ComponentModel;
using System.Globalization;
using System.Resources;

/// <summary>Localized labels for public website server guide, tracker, and legal page settings.</summary>
public class WebsiteServerPage
{
    internal WebsiteServerPage()
    {
    }

    /// <summary>Gets the resource manager.</summary>
    [EditorBrowsable(EditorBrowsableState.Advanced)]
    public static ResourceManager ResourceManager { get; } = new("HNMO.GameLogic.Properties.WebsiteServerPage", typeof(WebsiteServerPage).Assembly);

    /// <summary>Gets or sets the culture used for lookups.</summary>
    [EditorBrowsable(EditorBrowsableState.Advanced)]
    public static CultureInfo? Culture { get; set; }

    /// <summary>Gets <c>BannedCharacters</c>.</summary>
    public static string BannedCharacters => GetText(nameof(BannedCharacters));

    /// <summary>Gets <c>BannedCharactersDescription</c>.</summary>
    public static string BannedCharactersDescription => GetText(nameof(BannedCharactersDescription));

    /// <summary>Gets <c>ClassGuide</c>.</summary>
    public static string ClassGuide => GetText(nameof(ClassGuide));

    /// <summary>Gets <c>ClassGuideDescription</c>.</summary>
    public static string ClassGuideDescription => GetText(nameof(ClassGuideDescription));

    /// <summary>Gets <c>ClientRulesEn</c>.</summary>
    public static string ClientRulesEn => GetText(nameof(ClientRulesEn));

    /// <summary>Gets <c>ClientRulesVi</c>.</summary>
    public static string ClientRulesVi => GetText(nameof(ClientRulesVi));

    /// <summary>Gets <c>CombatGuide</c>.</summary>
    public static string CombatGuide => GetText(nameof(CombatGuide));

    /// <summary>Gets <c>CombatGuideDescription</c>.</summary>
    public static string CombatGuideDescription => GetText(nameof(CombatGuideDescription));

    /// <summary>Gets <c>ContentAboutEn</c>.</summary>
    public static string ContentAboutEn => GetText(nameof(ContentAboutEn));

    /// <summary>Gets <c>ContentAboutVi</c>.</summary>
    public static string ContentAboutVi => GetText(nameof(ContentAboutVi));

    /// <summary>Gets <c>ContentDescription</c>.</summary>
    public static string ContentDescription => GetText(nameof(ContentDescription));

    /// <summary>Gets <c>ContentPrivacyEn</c>.</summary>
    public static string ContentPrivacyEn => GetText(nameof(ContentPrivacyEn));

    /// <summary>Gets <c>ContentPrivacyVi</c>.</summary>
    public static string ContentPrivacyVi => GetText(nameof(ContentPrivacyVi));

    /// <summary>Gets <c>ContentRoadmapEn</c>.</summary>
    public static string ContentRoadmapEn => GetText(nameof(ContentRoadmapEn));

    /// <summary>Gets <c>ContentRoadmapVi</c>.</summary>
    public static string ContentRoadmapVi => GetText(nameof(ContentRoadmapVi));

    /// <summary>Gets <c>ContentTermsEn</c>.</summary>
    public static string ContentTermsEn => GetText(nameof(ContentTermsEn));

    /// <summary>Gets <c>ContentTermsVi</c>.</summary>
    public static string ContentTermsVi => GetText(nameof(ContentTermsVi));

    /// <summary>Gets <c>Description</c>.</summary>
    public static string Description => GetText(nameof(Description));

    /// <summary>Gets <c>EventGuide</c>.</summary>
    public static string EventGuide => GetText(nameof(EventGuide));

    /// <summary>Gets <c>EventGuideDescription</c>.</summary>
    public static string EventGuideDescription => GetText(nameof(EventGuideDescription));

    /// <summary>Gets <c>ItemGuide</c>.</summary>
    public static string ItemGuide => GetText(nameof(ItemGuide));

    /// <summary>Gets <c>ItemGuideDescription</c>.</summary>
    public static string ItemGuideDescription => GetText(nameof(ItemGuideDescription));

    /// <summary>Gets <c>MaximumLength</c>.</summary>
    public static string MaximumLength => GetText(nameof(MaximumLength));

    /// <summary>Gets <c>NotForSaleEn</c>.</summary>
    public static string NotForSaleEn => GetText(nameof(NotForSaleEn));

    /// <summary>Gets <c>NotForSaleVi</c>.</summary>
    public static string NotForSaleVi => GetText(nameof(NotForSaleVi));

    /// <summary>Gets <c>TrackerEnabled</c>.</summary>
    public static string TrackerEnabled => GetText(nameof(TrackerEnabled));

    /// <summary>Gets <c>TrackerEnabledDescription</c>.</summary>
    public static string TrackerEnabledDescription => GetText(nameof(TrackerEnabledDescription));

    /// <summary>Gets <c>TrackerNames</c>.</summary>
    public static string TrackerNames => GetText(nameof(TrackerNames));

    /// <summary>Gets <c>TrackerNamesDescription</c>.</summary>
    public static string TrackerNamesDescription => GetText(nameof(TrackerNamesDescription));

    private static string GetText(string key) => ResourceManager.GetString(key, Culture)!;
}

// <copyright file="WebsiteServerPageLabels.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Globalization;
using HNMO.GameLogic.Properties;

/// <summary>Culture-aware label helpers for public website server page settings.</summary>
public static class WebsiteServerPageLabels
{
    /// <summary>Gets the class guide caption.</summary>
    public static string ClassGuide => GetString(nameof(WebsiteServerPage.ClassGuide));

    /// <summary>Gets the class guide description.</summary>
    public static string ClassGuideDescription => GetString(nameof(WebsiteServerPage.ClassGuideDescription));

    /// <summary>Gets the combat guide caption.</summary>
    public static string CombatGuide => GetString(nameof(WebsiteServerPage.CombatGuide));

    /// <summary>Gets the combat guide description.</summary>
    public static string CombatGuideDescription => GetString(nameof(WebsiteServerPage.CombatGuideDescription));

    /// <summary>Gets the English client rules label.</summary>
    public static string ClientRulesEn => GetString(nameof(WebsiteServerPage.ClientRulesEn));

    /// <summary>Gets the Vietnamese client rules label.</summary>
    public static string ClientRulesVi => GetString(nameof(WebsiteServerPage.ClientRulesVi));

    /// <summary>Gets the English not-for-sale label.</summary>
    public static string NotForSaleEn => GetString(nameof(WebsiteServerPage.NotForSaleEn));

    /// <summary>Gets the Vietnamese not-for-sale label.</summary>
    public static string NotForSaleVi => GetString(nameof(WebsiteServerPage.NotForSaleVi));

    /// <summary>Gets the item guide caption.</summary>
    public static string ItemGuide => GetString(nameof(WebsiteServerPage.ItemGuide));

    /// <summary>Gets the item guide description.</summary>
    public static string ItemGuideDescription => GetString(nameof(WebsiteServerPage.ItemGuideDescription));

    /// <summary>Gets the section description.</summary>
    public static string Description => GetString(nameof(WebsiteServerPage.Description));

    /// <summary>Gets the maximum length label.</summary>
    public static string MaximumLength => GetString(nameof(WebsiteServerPage.MaximumLength));

    /// <summary>Gets the tracker enabled caption.</summary>
    public static string TrackerEnabled => GetString(nameof(WebsiteServerPage.TrackerEnabled));

    /// <summary>Gets the tracker enabled description.</summary>
    public static string TrackerEnabledDescription => GetString(nameof(WebsiteServerPage.TrackerEnabledDescription));

    /// <summary>Gets the tracker names caption.</summary>
    public static string TrackerNames => GetString(nameof(WebsiteServerPage.TrackerNames));

    /// <summary>Gets the tracker names description.</summary>
    public static string TrackerNamesDescription => GetString(nameof(WebsiteServerPage.TrackerNamesDescription));

    /// <summary>Gets the event guide caption.</summary>
    public static string EventGuide => GetString(nameof(WebsiteServerPage.EventGuide));

    /// <summary>Gets the event guide description.</summary>
    public static string EventGuideDescription => GetString(nameof(WebsiteServerPage.EventGuideDescription));

    /// <summary>Gets the banned characters caption.</summary>
    public static string BannedCharacters => GetString(nameof(WebsiteServerPage.BannedCharacters));

    /// <summary>Gets the banned characters description.</summary>
    public static string BannedCharactersDescription => GetString(nameof(WebsiteServerPage.BannedCharactersDescription));

    /// <summary>Gets the English roadmap content label.</summary>
    public static string ContentRoadmapEn => GetString(nameof(WebsiteServerPage.ContentRoadmapEn));

    /// <summary>Gets the Vietnamese roadmap content label.</summary>
    public static string ContentRoadmapVi => GetString(nameof(WebsiteServerPage.ContentRoadmapVi));

    /// <summary>Gets the English about content label.</summary>
    public static string ContentAboutEn => GetString(nameof(WebsiteServerPage.ContentAboutEn));

    /// <summary>Gets the Vietnamese about content label.</summary>
    public static string ContentAboutVi => GetString(nameof(WebsiteServerPage.ContentAboutVi));

    /// <summary>Gets the English terms content label.</summary>
    public static string ContentTermsEn => GetString(nameof(WebsiteServerPage.ContentTermsEn));

    /// <summary>Gets the Vietnamese terms content label.</summary>
    public static string ContentTermsVi => GetString(nameof(WebsiteServerPage.ContentTermsVi));

    /// <summary>Gets the English privacy content label.</summary>
    public static string ContentPrivacyEn => GetString(nameof(WebsiteServerPage.ContentPrivacyEn));

    /// <summary>Gets the Vietnamese privacy content label.</summary>
    public static string ContentPrivacyVi => GetString(nameof(WebsiteServerPage.ContentPrivacyVi));

    /// <summary>Gets the content description label.</summary>
    public static string ContentDescription => GetString(nameof(WebsiteServerPage.ContentDescription));

    /// <summary>Gets a localized label by resource key.</summary>
    /// <param name="key">The <see cref="WebsiteServerPage"/> resource key.</param>
    /// <param name="culture">Optional culture override.</param>
    /// <returns>The localized label text.</returns>
    public static string GetLabel(string key, CultureInfo? culture = null)
        => GetString(key, culture);

    private static string GetString(string key, CultureInfo? culture = null)
        => WebsiteServerPage.ResourceManager.GetString(key, culture ?? WebsiteServerPage.Culture) ?? key;
}

// <copyright file="WebsiteConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using HNMO.GameLogic.Properties;

/// <summary>Configuration for <see cref="WebsitePlugIn"/>.</summary>
public class WebsiteConfiguration
{
    private const string AdminPathAlphabet = "abcdefghijkmnpqrstuvwxyz23456789";

    /// <summary>Gets or sets the secret admin panel URL prefix (defaults to <c>adminpanel</c>; new configs use a random token).</summary>
    [Display(Name = nameof(PlugInResources.WebsiteConfiguration_AdminPath_Caption), Description = nameof(PlugInResources.WebsiteConfiguration_AdminPath_Description), ResourceType = typeof(PlugInResources))]
    public string AdminPath { get; set; } = "adminpanel";

    /// <summary>Gets or sets the website visual theme.</summary>
    [Display(Name = nameof(Properties.WebsiteTheme.Caption), Description = nameof(Properties.WebsiteTheme.Description), ResourceType = typeof(Properties.WebsiteTheme))]
    public WebsiteTheme Theme { get; set; } = WebsiteTheme.Classic;

    /// <summary>Gets or sets the optional Google OAuth Client ID for admin/player website sign-in.</summary>
    [Display(Name = nameof(PlugInResources.WebsiteConfiguration_GoogleClientId_Caption), Description = nameof(PlugInResources.WebsiteConfiguration_GoogleClientId_Description), ResourceType = typeof(PlugInResources))]
    public string GoogleClientId { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether players must sign in to view the public website.</summary>
    [Display(Name = nameof(PlugInResources.WebsiteConfiguration_RequireWebsiteLogin_Caption), Description = nameof(PlugInResources.WebsiteConfiguration_RequireWebsiteLogin_Description), ResourceType = typeof(PlugInResources))]
    public bool RequireWebsiteLogin { get; set; }

    /// <summary>Gets or sets a value indicating whether the public item guide page is enabled.</summary>
    [Display(Name = nameof(WebsiteServerPage.ItemGuide), Description = nameof(WebsiteServerPage.ItemGuideDescription), ResourceType = typeof(WebsiteServerPage))]
    public bool ItemGuideEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the live player tracker is enabled.</summary>
    [Display(Name = nameof(WebsiteServerPage.TrackerEnabled), Description = nameof(WebsiteServerPage.TrackerEnabledDescription), ResourceType = typeof(WebsiteServerPage))]
    public bool TrackerEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the live player tracker shows character names.</summary>
    [Display(Name = nameof(WebsiteServerPage.TrackerNames), Description = nameof(WebsiteServerPage.TrackerNamesDescription), ResourceType = typeof(WebsiteServerPage))]
    public bool TrackerShowCharacterNames { get; set; }

    /// <summary>Gets or sets a value indicating whether the public character class guide page is enabled.</summary>
    [Display(Name = nameof(WebsiteServerPage.ClassGuide), Description = nameof(WebsiteServerPage.ClassGuideDescription), ResourceType = typeof(WebsiteServerPage))]
    public bool ClassGuideEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the public combat formulas guide page is enabled.</summary>
    [Display(Name = nameof(WebsiteServerPage.CombatGuide), Description = nameof(WebsiteServerPage.CombatGuideDescription), ResourceType = typeof(WebsiteServerPage))]
    public bool CombatGuideEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the public events schedule guide page is enabled.</summary>
    [Display(Name = nameof(WebsiteServerPage.EventGuide), Description = nameof(WebsiteServerPage.EventGuideDescription), ResourceType = typeof(WebsiteServerPage))]
    public bool EventGuideEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether banned characters appear on the public hall of shame.</summary>
    [Display(Name = nameof(WebsiteServerPage.BannedCharacters), Description = nameof(WebsiteServerPage.BannedCharactersDescription), ResourceType = typeof(WebsiteServerPage))]
    public bool PublishBannedCharacters { get; set; }

    /// <summary>Gets or sets the custom server and client rules text in English.</summary>
    [StringLength(4000, ErrorMessageResourceName = nameof(WebsiteServerPage.MaximumLength), ErrorMessageResourceType = typeof(WebsiteServerPage))]
    [Display(Name = nameof(WebsiteServerPage.ClientRulesEn), ResourceType = typeof(WebsiteServerPage))]
    public string ServerClientRulesEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the custom server and client rules text in Vietnamese.</summary>
    [StringLength(4000, ErrorMessageResourceName = nameof(WebsiteServerPage.MaximumLength), ErrorMessageResourceType = typeof(WebsiteServerPage))]
    [Display(Name = nameof(WebsiteServerPage.ClientRulesVi), ResourceType = typeof(WebsiteServerPage))]
    public string ServerClientRulesVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the non-commercial "Not For Sale" disclosure in English.</summary>
    [StringLength(4000, ErrorMessageResourceName = nameof(WebsiteServerPage.MaximumLength), ErrorMessageResourceType = typeof(WebsiteServerPage))]
    [Display(Name = nameof(WebsiteServerPage.NotForSaleEn), ResourceType = typeof(WebsiteServerPage))]
    public string ServerNotForSaleEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the non-commercial "Not For Sale" disclosure in Vietnamese.</summary>
    [StringLength(4000, ErrorMessageResourceName = nameof(WebsiteServerPage.MaximumLength), ErrorMessageResourceType = typeof(WebsiteServerPage))]
    [Display(Name = nameof(WebsiteServerPage.NotForSaleVi), ResourceType = typeof(WebsiteServerPage))]
    public string ServerNotForSaleVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the roadmap page body in English.</summary>
    [StringLength(6000, ErrorMessageResourceName = nameof(WebsiteServerPage.MaximumLength), ErrorMessageResourceType = typeof(WebsiteServerPage))]
    [Display(Name = nameof(WebsiteServerPage.ContentRoadmapEn), Description = nameof(WebsiteServerPage.ContentDescription), ResourceType = typeof(WebsiteServerPage))]
    public string ContentRoadmapEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the roadmap page body in Vietnamese.</summary>
    [StringLength(6000, ErrorMessageResourceName = nameof(WebsiteServerPage.MaximumLength), ErrorMessageResourceType = typeof(WebsiteServerPage))]
    [Display(Name = nameof(WebsiteServerPage.ContentRoadmapVi), Description = nameof(WebsiteServerPage.ContentDescription), ResourceType = typeof(WebsiteServerPage))]
    public string ContentRoadmapVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the About page body in English.</summary>
    [StringLength(6000, ErrorMessageResourceName = nameof(WebsiteServerPage.MaximumLength), ErrorMessageResourceType = typeof(WebsiteServerPage))]
    [Display(Name = nameof(WebsiteServerPage.ContentAboutEn), Description = nameof(WebsiteServerPage.ContentDescription), ResourceType = typeof(WebsiteServerPage))]
    public string ContentAboutEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the About page body in Vietnamese.</summary>
    [StringLength(6000, ErrorMessageResourceName = nameof(WebsiteServerPage.MaximumLength), ErrorMessageResourceType = typeof(WebsiteServerPage))]
    [Display(Name = nameof(WebsiteServerPage.ContentAboutVi), Description = nameof(WebsiteServerPage.ContentDescription), ResourceType = typeof(WebsiteServerPage))]
    public string ContentAboutVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the Terms of Service page body in English.</summary>
    [StringLength(6000, ErrorMessageResourceName = nameof(WebsiteServerPage.MaximumLength), ErrorMessageResourceType = typeof(WebsiteServerPage))]
    [Display(Name = nameof(WebsiteServerPage.ContentTermsEn), Description = nameof(WebsiteServerPage.ContentDescription), ResourceType = typeof(WebsiteServerPage))]
    public string ContentTermsEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Terms of Service page body in Vietnamese.</summary>
    [StringLength(6000, ErrorMessageResourceName = nameof(WebsiteServerPage.MaximumLength), ErrorMessageResourceType = typeof(WebsiteServerPage))]
    [Display(Name = nameof(WebsiteServerPage.ContentTermsVi), Description = nameof(WebsiteServerPage.ContentDescription), ResourceType = typeof(WebsiteServerPage))]
    public string ContentTermsVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the Privacy Policy page body in English.</summary>
    [StringLength(6000, ErrorMessageResourceName = nameof(WebsiteServerPage.MaximumLength), ErrorMessageResourceType = typeof(WebsiteServerPage))]
    [Display(Name = nameof(WebsiteServerPage.ContentPrivacyEn), Description = nameof(WebsiteServerPage.ContentDescription), ResourceType = typeof(WebsiteServerPage))]
    public string ContentPrivacyEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Privacy Policy page body in Vietnamese.</summary>
    [StringLength(6000, ErrorMessageResourceName = nameof(WebsiteServerPage.MaximumLength), ErrorMessageResourceType = typeof(WebsiteServerPage))]
    [Display(Name = nameof(WebsiteServerPage.ContentPrivacyVi), Description = nameof(WebsiteServerPage.ContentDescription), ResourceType = typeof(WebsiteServerPage))]
    public string ContentPrivacyVi { get; set; } = string.Empty;

    /// <summary>Generates a random 22-character admin panel URL prefix of the form <c>admin-&lt;16 chars&gt;</c>.</summary>
    /// <returns>The generated admin path prefix.</returns>
    public static string NewRandomAdminPath()
        => "admin-" + RandomNumberGenerator.GetString(AdminPathAlphabet, 16);
}

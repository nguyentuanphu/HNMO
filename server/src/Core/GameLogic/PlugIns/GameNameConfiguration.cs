// <copyright file="GameNameConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>Configuration for <see cref="GameNamePlugIn"/>.</summary>
public class GameNameConfiguration
{
    /// <summary>Gets or sets the display name of the game server.</summary>
    [Required]
    [StringLength(60, MinimumLength = 1)]
    [Display(Name = nameof(PlugInResources.GameNameConfiguration_Name_Caption), Description = nameof(PlugInResources.GameNameConfiguration_Name_Description), ResourceType = typeof(PlugInResources))]
    public string Name { get; set; } = "HenryN Mu Online";

    /// <summary>Gets or sets the Zalo community invite URL.</summary>
    [Display(Name = nameof(PlugInResources.GameNameConfiguration_ZaloLink_Caption), Description = nameof(PlugInResources.GameNameConfiguration_ZaloLink_Description), ResourceType = typeof(PlugInResources))]
    public string ZaloLink { get; set; } = string.Empty;

    /// <summary>Gets or sets the Discord invite URL.</summary>
    [Display(Name = nameof(PlugInResources.GameNameConfiguration_DiscordLink_Caption), Description = nameof(PlugInResources.GameNameConfiguration_DiscordLink_Description), ResourceType = typeof(PlugInResources))]
    public string DiscordLink { get; set; } = string.Empty;

    /// <summary>Gets or sets the Facebook page or group URL.</summary>
    [Display(Name = nameof(PlugInResources.GameNameConfiguration_FacebookLink_Caption), Description = nameof(PlugInResources.GameNameConfiguration_FacebookLink_Description), ResourceType = typeof(PlugInResources))]
    public string FacebookLink { get; set; } = string.Empty;

    /// <summary>Gets or sets the short server tagline shown in the website brand header.</summary>
    [StringLength(200, ErrorMessageResourceName = nameof(Properties.WebsiteBrand.ShortDescriptionLengthValidation), ErrorMessageResourceType = typeof(Properties.WebsiteBrand))]
    [Display(Name = nameof(Properties.WebsiteBrand.ShortDescriptionCaption), Description = nameof(Properties.WebsiteBrand.ShortDescriptionDescription), ResourceType = typeof(Properties.WebsiteBrand))]
    public string ShortDescription { get; set; } = string.Empty;

    /// <summary>Gets or sets the public website URL.</summary>
    [Display(Name = nameof(Properties.WebsiteBrand.WebsiteLinkCaption), Description = nameof(Properties.WebsiteBrand.WebsiteLinkDescription), ResourceType = typeof(Properties.WebsiteBrand))]
    public string WebsiteLink { get; set; } = string.Empty;

    /// <summary>Gets or sets the custom brand logo URL or site-relative path.</summary>
    [StringLength(500, ErrorMessageResourceName = nameof(Properties.WebsiteBrand.LogoLengthValidation), ErrorMessageResourceType = typeof(Properties.WebsiteBrand))]
    [Display(Name = nameof(Properties.WebsiteBrand.LogoCaption), Description = nameof(Properties.WebsiteBrand.LogoDescription), ResourceType = typeof(Properties.WebsiteBrand))]
    public string LogoUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the brand accent color in <c>#RRGGBB</c> hex format.</summary>
    [Display(Name = nameof(Properties.WebsiteBrand.AccentCaption), Description = nameof(Properties.WebsiteBrand.AccentDescription), ResourceType = typeof(Properties.WebsiteBrand))]
    public string AccentColor { get; set; } = string.Empty;

    /// <summary>Gets or sets the brand background color in <c>#RRGGBB</c> hex format.</summary>
    [Display(Name = nameof(Properties.WebsiteBrand.BackgroundCaption), Description = nameof(Properties.WebsiteBrand.BackgroundDescription), ResourceType = typeof(Properties.WebsiteBrand))]
    public string BackgroundColor { get; set; } = string.Empty;

    /// <summary>Gets or sets the brand panel surface color in <c>#RRGGBB</c> hex format.</summary>
    [Display(Name = nameof(Properties.WebsiteBrand.PanelCaption), Description = nameof(Properties.WebsiteBrand.PanelDescription), ResourceType = typeof(Properties.WebsiteBrand))]
    public string PanelColor { get; set; } = string.Empty;

    /// <summary>Gets or sets the brand foreground text color in <c>#RRGGBB</c> hex format.</summary>
    [Display(Name = nameof(Properties.WebsiteBrand.TextCaption), Description = nameof(Properties.WebsiteBrand.TextDescription), ResourceType = typeof(Properties.WebsiteBrand))]
    public string TextColor { get; set; } = string.Empty;
}

// <copyright file="DiscordIntegrationConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>The settings of <see cref="DiscordIntegrationFeaturePlugIn"/>.</summary>
public class DiscordIntegrationConfiguration
{
    /// <summary>Gets or sets the address of the invitation.</summary>
    [Display(Name = nameof(PlugInResources.DiscordIntegrationConfiguration_InviteUrl_Caption), Description = nameof(PlugInResources.DiscordIntegrationConfiguration_InviteUrl_Description), ResourceType = typeof(PlugInResources))]
    public string InviteUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the id with which the client shows in Discord what the user plays.</summary>
    [Display(Name = nameof(PlugInResources.DiscordIntegrationConfiguration_RichPresenceApplicationId_Caption), Description = nameof(PlugInResources.DiscordIntegrationConfiguration_RichPresenceApplicationId_Description), ResourceType = typeof(PlugInResources))]
    public string RichPresenceApplicationId { get; set; } = string.Empty;

    /// <summary>Gets or sets the name of the large picture for that.</summary>
    [Display(Name = nameof(PlugInResources.DiscordIntegrationConfiguration_RichPresenceLargeImageKey_Caption), Description = nameof(PlugInResources.DiscordIntegrationConfiguration_RichPresenceLargeImageKey_Description), ResourceType = typeof(PlugInResources))]
    public string RichPresenceLargeImageKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the name of the small picture for that.</summary>
    [Display(Name = nameof(PlugInResources.DiscordIntegrationConfiguration_RichPresenceSmallImageKey_Caption), Description = nameof(PlugInResources.DiscordIntegrationConfiguration_RichPresenceSmallImageKey_Description), ResourceType = typeof(PlugInResources))]
    public string RichPresenceSmallImageKey { get; set; } = string.Empty;
}

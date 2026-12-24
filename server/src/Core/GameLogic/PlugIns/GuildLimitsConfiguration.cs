// <copyright file="GuildLimitsConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>The settings of <see cref="GuildLimitsPlugIn"/>. With 0 a limit is off.</summary>
public class GuildLimitsConfiguration
{
    /// <summary>Gets or sets the level which a character needs to found a guild.</summary>
    [Display(Name = nameof(PlugInResources.GuildLimitsConfiguration_MinimumCreateLevel_Caption), Description = nameof(PlugInResources.GuildLimitsConfiguration_MinimumCreateLevel_Description), ResourceType = typeof(PlugInResources))]
    public int MinimumCreateLevel { get; set; } = 150;

    /// <summary>Gets or sets the highest number of members of a guild.</summary>
    [Display(Name = nameof(PlugInResources.GuildLimitsConfiguration_MaximumMembers_Caption), Description = nameof(PlugInResources.GuildLimitsConfiguration_MaximumMembers_Description), ResourceType = typeof(PlugInResources))]
    public int MaximumMembers { get; set; } = 80;

    /// <summary>Gets or sets the number of members which both guilds need for an alliance.</summary>
    [Display(Name = nameof(PlugInResources.GuildLimitsConfiguration_MinimumAllianceGuildMembers_Caption), Description = nameof(PlugInResources.GuildLimitsConfiguration_MinimumAllianceGuildMembers_Description), ResourceType = typeof(PlugInResources))]
    public int MinimumAllianceGuildMembers { get; set; } = 10;
}

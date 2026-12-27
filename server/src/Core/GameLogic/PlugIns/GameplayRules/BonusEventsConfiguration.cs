// <copyright file="BonusEventsConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameplayRules;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>Configuration for <see cref="BonusEventsPlugIn"/>.</summary>
public sealed class BonusEventsConfiguration
{
    /// <summary>Gets or sets a value indicating whether scheduled bonus events are active.</summary>
    [Display(Name = nameof(PlugInResources.BonusEventsConfiguration_Enabled_Name), Description = nameof(PlugInResources.BonusEventsConfiguration_Enabled_Description), ResourceType = typeof(PlugInResources))]
    public bool Enabled { get; set; }

    /// <summary>Gets or sets a value indicating whether start/end announcements are sent in chat.</summary>
    [Display(Name = nameof(PlugInResources.BonusEventsConfiguration_AnnounceInChat_Name), Description = nameof(PlugInResources.BonusEventsConfiguration_AnnounceInChat_Description), ResourceType = typeof(PlugInResources))]
    public bool AnnounceInChat { get; set; } = true;

    /// <summary>Gets or sets the IANA or Windows time zone ID used to evaluate schedules.</summary>
    [Display(Name = nameof(PlugInResources.BonusEventsConfiguration_TimeZone_Name), Description = nameof(PlugInResources.BonusEventsConfiguration_TimeZone_Description), ResourceType = typeof(PlugInResources))]
    public string TimeZone { get; set; } = "Australia/Sydney";

    /// <summary>Gets or sets the configured bonus event rules.</summary>
    [Display(Name = nameof(PlugInResources.BonusEventsConfiguration_Events_Name), Description = nameof(PlugInResources.BonusEventsConfiguration_Events_Description), ResourceType = typeof(PlugInResources))]
    public List<BonusEventEntry> Events { get; set; } = [];
}

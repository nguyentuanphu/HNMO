// <copyright file="ServerAnnouncementsConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;

/// <summary>The settings for messages which are shown now and then.</summary>
public class ServerAnnouncementsConfiguration
{
    /// <summary>Gets or sets the time between two messages. It's at least 10 seconds.</summary>
    [Display(Name = nameof(PlugInResources.ServerAnnouncementsConfiguration_Interval_Name), Description = nameof(PlugInResources.ServerAnnouncementsConfiguration_Interval_Description), ResourceType = typeof(PlugInResources))]
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Gets or sets the messages, which come one after the other.</summary>
    [Display(Name = nameof(PlugInResources.ServerAnnouncementsConfiguration_Messages_Name), Description = nameof(PlugInResources.ServerAnnouncementsConfiguration_Messages_Description), ResourceType = typeof(PlugInResources))]
    public ICollection<Announcement> Messages { get; set; } = [];

    /// <summary>Creates the default settings.</summary>
    /// <returns>The settings.</returns>
    public static ServerAnnouncementsConfiguration CreateDefault() => new() { Messages = [new() { Text = LocalizedString.FromResource(() => PlayerMessage.ServerAnnouncementsDefaultMessage) }] };
}

// <copyright file="TimetableConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Timetable;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>Configuration for <see cref="TimetablePlugIn"/>.</summary>
public sealed class TimetableConfiguration
{
    /// <summary>Gets or sets the state file name used for Find-the-GM winner history.</summary>
    [MaxLength(260)]
    [Display(Name = nameof(PlugInResources.TimetableConfiguration_FileName_Name), Description = nameof(PlugInResources.TimetableConfiguration_FileName_Description), ResourceType = typeof(PlugInResources))]
    public string FileName { get; set; } = "hnmo-state.json";

    /// <summary>Gets or sets the time zone ID used to evaluate daily schedules.</summary>
    [MaxLength(80)]
    [Display(Name = nameof(PlugInResources.TimetableConfiguration_TimeZoneId_Name), Description = nameof(PlugInResources.TimetableConfiguration_TimeZoneId_Description), ResourceType = typeof(PlugInResources))]
    public string TimeZoneId { get; set; } = "Australia/Sydney";

    /// <summary>Gets or sets a value indicating whether active mini-games are included.</summary>
    [Display(Name = nameof(PlugInResources.TimetableConfiguration_ShowMiniGames_Name), Description = nameof(PlugInResources.TimetableConfiguration_ShowMiniGames_Description), ResourceType = typeof(PlugInResources))]
    public bool ShowMiniGames { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether active invasions are included.</summary>
    [Display(Name = nameof(PlugInResources.TimetableConfiguration_ShowInvasions_Name), Description = nameof(PlugInResources.TimetableConfiguration_ShowInvasions_Description), ResourceType = typeof(PlugInResources))]
    public bool ShowInvasions { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether active world bosses are included.</summary>
    [Display(Name = nameof(PlugInResources.TimetableConfiguration_ShowWorldBosses_Name), Description = nameof(PlugInResources.TimetableConfiguration_ShowWorldBosses_Description), ResourceType = typeof(PlugInResources))]
    public bool ShowWorldBosses { get; set; } = true;

    /// <summary>Gets or sets custom or override timetable entries.</summary>
    [Display(Name = nameof(PlugInResources.TimetableConfiguration_CustomEntries_Name), Description = nameof(PlugInResources.TimetableConfiguration_CustomEntries_Description), ResourceType = typeof(PlugInResources))]
    public List<TimetableCustomEntry> CustomEntries { get; set; } = [];
}

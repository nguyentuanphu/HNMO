// <copyright file="TimetableCustomEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Timetable;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>A custom or override entry in the HNMO event and boss timetable.</summary>
public sealed class TimetableCustomEntry
{
    /// <summary>Gets or sets the unique entry identifier.</summary>
    [MaxLength(48)]
    [Display(Name = nameof(PlugInResources.TimetableCustomEntry_Id_Name), Description = nameof(PlugInResources.TimetableCustomEntry_Id_Description), ResourceType = typeof(PlugInResources))]
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether this entry is shown.</summary>
    [Display(Name = nameof(PlugInResources.TimetableCustomEntry_Enabled_Name), Description = nameof(PlugInResources.TimetableCustomEntry_Enabled_Description), ResourceType = typeof(PlugInResources))]
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the category (<c>event</c>, <c>invasion</c>, <c>boss</c>, or <c>custom</c>).</summary>
    [MaxLength(16)]
    [Display(Name = nameof(PlugInResources.TimetableCustomEntry_Category_Name), Description = nameof(PlugInResources.TimetableCustomEntry_Category_Description), ResourceType = typeof(PlugInResources))]
    public string Category { get; set; } = "custom";

    /// <summary>Gets or sets the English display name.</summary>
    [MaxLength(80)]
    [Display(Name = nameof(PlugInResources.TimetableCustomEntry_NameEn_Name), Description = nameof(PlugInResources.TimetableCustomEntry_NameEn_Description), ResourceType = typeof(PlugInResources))]
    public string NameEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese display name.</summary>
    [MaxLength(80)]
    [Display(Name = nameof(PlugInResources.TimetableCustomEntry_NameVi_Name), Description = nameof(PlugInResources.TimetableCustomEntry_NameVi_Description), ResourceType = typeof(PlugInResources))]
    public string NameVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the English map list summary.</summary>
    [MaxLength(120)]
    [Display(Name = nameof(PlugInResources.TimetableCustomEntry_MapsEn_Name), Description = nameof(PlugInResources.TimetableCustomEntry_MapsEn_Description), ResourceType = typeof(PlugInResources))]
    public string MapsEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese map list summary.</summary>
    [MaxLength(120)]
    [Display(Name = nameof(PlugInResources.TimetableCustomEntry_MapsVi_Name), Description = nameof(PlugInResources.TimetableCustomEntry_MapsVi_Description), ResourceType = typeof(PlugInResources))]
    public string MapsVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the English drop summary.</summary>
    [MaxLength(240)]
    [Display(Name = nameof(PlugInResources.TimetableCustomEntry_DropsEn_Name), Description = nameof(PlugInResources.TimetableCustomEntry_DropsEn_Description), ResourceType = typeof(PlugInResources))]
    public string DropsEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese drop summary.</summary>
    [MaxLength(240)]
    [Display(Name = nameof(PlugInResources.TimetableCustomEntry_DropsVi_Name), Description = nameof(PlugInResources.TimetableCustomEntry_DropsVi_Description), ResourceType = typeof(PlugInResources))]
    public string DropsVi { get; set; } = string.Empty;

    /// <summary>Gets or sets comma- or semicolon-separated daily <c>HH:mm</c> start times.</summary>
    [Display(Name = nameof(PlugInResources.TimetableCustomEntry_ScheduleTimes_Name), Description = nameof(PlugInResources.TimetableCustomEntry_ScheduleTimes_Description), ResourceType = typeof(PlugInResources))]
    public string ScheduleTimes { get; set; } = "20:00";

    /// <summary>Gets or sets the duration in minutes (1..720).</summary>
    [Range(1, 720)]
    [Display(Name = nameof(PlugInResources.TimetableCustomEntry_DurationMinutes_Name), Description = nameof(PlugInResources.TimetableCustomEntry_DurationMinutes_Description), ResourceType = typeof(PlugInResources))]
    public int DurationMinutes { get; set; } = 30;
}

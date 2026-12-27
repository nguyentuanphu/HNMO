// <copyright file="BonusEventEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameplayRules;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>A single scheduled bonus event rule evaluated by <see cref="BonusEventsPlugIn"/>.</summary>
public sealed class BonusEventEntry
{
    /// <summary>Gets or sets the unique rule identifier.</summary>
    [MaxLength(64)]
    [Display(Name = nameof(PlugInResources.BonusEventEntry_Id_Name), Description = nameof(PlugInResources.BonusEventEntry_Id_Description), ResourceType = typeof(PlugInResources))]
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];

    /// <summary>Gets or sets the English display name.</summary>
    [MaxLength(80)]
    [Display(Name = nameof(PlugInResources.BonusEventEntry_NameEn_Name), Description = nameof(PlugInResources.BonusEventEntry_NameEn_Description), ResourceType = typeof(PlugInResources))]
    public string NameEn { get; set; } = "Happy Hour";

    /// <summary>Gets or sets the Vietnamese display name.</summary>
    [MaxLength(80)]
    [Display(Name = nameof(PlugInResources.BonusEventEntry_NameVi_Name), Description = nameof(PlugInResources.BonusEventEntry_NameVi_Description), ResourceType = typeof(PlugInResources))]
    public string NameVi { get; set; } = "Giờ Vàng";

    /// <summary>Gets or sets the optional map number filter (<c>null</c> applies to all maps).</summary>
    [Display(Name = nameof(PlugInResources.BonusEventEntry_MapNumber_Name), Description = nameof(PlugInResources.BonusEventEntry_MapNumber_Description), ResourceType = typeof(PlugInResources))]
    public short? MapNumber { get; set; }

    /// <summary>Gets or sets the wall-clock start time (<c>HH:mm</c> or <c>H:mm</c>) in the configured time zone.</summary>
    [Display(Name = nameof(PlugInResources.BonusEventEntry_StartTimeSydney_Name), Description = nameof(PlugInResources.BonusEventEntry_StartTimeSydney_Description), ResourceType = typeof(PlugInResources))]
    public string StartTimeSydney { get; set; } = "20:00";

    /// <summary>Gets or sets the duration in minutes (clamped to 1..1440).</summary>
    [Range(1, 1440)]
    [Display(Name = nameof(PlugInResources.BonusEventEntry_DurationMinutes_Name), Description = nameof(PlugInResources.BonusEventEntry_DurationMinutes_Description), ResourceType = typeof(PlugInResources))]
    public int DurationMinutes { get; set; } = 60;

    /// <summary>Gets or sets the additive experience bonus percentage (-90..2000).</summary>
    [Range(-90, 2000)]
    [Display(Name = nameof(PlugInResources.BonusEventEntry_ExpBonusPercent_Name), Description = nameof(PlugInResources.BonusEventEntry_ExpBonusPercent_Description), ResourceType = typeof(PlugInResources))]
    public int ExpBonusPercent { get; set; } = 50;

    /// <summary>Gets or sets the additive item drop bonus percentage (-90..2000).</summary>
    [Range(-90, 2000)]
    [Display(Name = nameof(PlugInResources.BonusEventEntry_ItemDropBonusPercent_Name), Description = nameof(PlugInResources.BonusEventEntry_ItemDropBonusPercent_Description), ResourceType = typeof(PlugInResources))]
    public int ItemDropBonusPercent { get; set; } = 25;

    /// <summary>Gets or sets the additive Zen drop bonus percentage (-90..2000).</summary>
    [Range(-90, 2000)]
    [Display(Name = nameof(PlugInResources.BonusEventEntry_ZenDropBonusPercent_Name), Description = nameof(PlugInResources.BonusEventEntry_ZenDropBonusPercent_Description), ResourceType = typeof(PlugInResources))]
    public int ZenDropBonusPercent { get; set; } = 25;

    /// <summary>Gets or sets a value indicating whether this entry is enabled.</summary>
    [Display(Name = nameof(PlugInResources.BonusEventEntry_Enabled_Name), Description = nameof(PlugInResources.BonusEventEntry_Enabled_Description), ResourceType = typeof(PlugInResources))]
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the days of week when this entry runs (empty = every day).</summary>
    [Display(Name = nameof(PlugInResources.BonusEventEntry_DaysOfWeek_Name), Description = nameof(PlugInResources.BonusEventEntry_DaysOfWeek_Description), ResourceType = typeof(PlugInResources))]
    public List<DayOfWeek> DaysOfWeek { get; set; } = [];
}

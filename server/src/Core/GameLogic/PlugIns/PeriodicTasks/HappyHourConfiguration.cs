// <copyright file="HappyHourConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>The settings of the happy hour.</summary>
public class HappyHourConfiguration : PeriodicTaskConfiguration
{
    /// <summary>Gets the usual settings.</summary>
    public static HappyHourConfiguration Default => new() { TaskDuration = TimeSpan.FromHours(2), Timetable = Every(TimeSpan.FromHours(6), new(2, 0)) };

    /// <summary>Gets or sets the factor for all experience.</summary>
    [Display(Name = nameof(PlugInResources.HappyHourConfiguration_ExperienceMultiplier_Name), ResourceType = typeof(PlugInResources))]
    public float ExperienceMultiplier { get; set; } = 1.5f;

    /// <summary>Gets or sets by how many percent more items drop.</summary>
    [Display(Name = nameof(PlugInResources.HappyHourConfiguration_ItemDropBonusPercent_Name), ResourceType = typeof(PlugInResources))]
    public int ItemDropBonusPercent { get; set; } = 15;

    /// <summary>Gets or sets what the chance of the general excellent items gets in addition, in ten-thousandths.</summary>
    [Display(Name = nameof(PlugInResources.HappyHourConfiguration_ExcellentDropBonusPerTenThousand_Name), ResourceType = typeof(PlugInResources))]
    public int ExcellentDropBonusPerTenThousand { get; set; } = 5;
}

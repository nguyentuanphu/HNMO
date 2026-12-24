// <copyright file="KundunHealthRefillConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>How Kundun recovers.</summary>
public class KundunHealthRefillConfiguration
{
    /// <summary>Gets or sets the number of the monster.</summary>
    [Display(Name = nameof(PlugInResources.KundunHealthRefillConfiguration_MonsterNumber_Caption), Description = nameof(PlugInResources.KundunHealthRefillConfiguration_MonsterNumber_Description), ResourceType = typeof(PlugInResources))]
    public short MonsterNumber { get; set; } = 275;

    /// <summary>Gets or sets the health which it gets each second.</summary>
    [Display(Name = nameof(PlugInResources.KundunHealthRefillConfiguration_HealthPerSecond_Caption), Description = nameof(PlugInResources.KundunHealthRefillConfiguration_HealthPerSecond_Description), ResourceType = typeof(PlugInResources))]
    public int HealthPerSecond { get; set; } = 400;

    /// <summary>Gets or sets the health which it gets in addition after each interval.</summary>
    [Display(Name = nameof(PlugInResources.KundunHealthRefillConfiguration_HealthPerInterval_Caption), Description = nameof(PlugInResources.KundunHealthRefillConfiguration_HealthPerInterval_Description), ResourceType = typeof(PlugInResources))]
    public int HealthPerInterval { get; set; } = 15_000;

    /// <summary>Gets or sets the interval.</summary>
    [Display(Name = nameof(PlugInResources.KundunHealthRefillConfiguration_Interval_Caption), Description = nameof(PlugInResources.KundunHealthRefillConfiguration_Interval_Description), ResourceType = typeof(PlugInResources))]
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(10);
}

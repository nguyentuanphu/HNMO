// <copyright file="WanderingMerchantsConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.WanderingMerchants;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;

/// <summary>The settings of the merchants who move from place to place.</summary>
public class WanderingMerchantsConfiguration : PeriodicTaskConfiguration
{
    /// <summary>Gets the usual settings. It's checked every minute whether somebody moves.</summary>
    public static WanderingMerchantsConfiguration Default => new() { TaskDuration = TimeSpan.FromMinutes(1) };

    /// <summary>Gets or sets the shortest time at one place.</summary>
    [Display(Name = nameof(PlugInResources.WanderingMerchantsConfiguration_MinimumSpawnDuration_Name), ResourceType = typeof(PlugInResources))]
    public TimeSpan MinimumSpawnDuration { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Gets or sets the longest time at one place, which itself is never reached.</summary>
    [Display(Name = nameof(PlugInResources.WanderingMerchantsConfiguration_MaximumSpawnDuration_Name), ResourceType = typeof(PlugInResources))]
    public TimeSpan MaximumSpawnDuration { get; set; } = TimeSpan.FromHours(3);
}

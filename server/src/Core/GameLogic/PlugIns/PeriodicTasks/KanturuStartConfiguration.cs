// <copyright file="KanturuStartConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Properties;

/// <summary>When the Kanturu event begins, and how it runs.</summary>
public class KanturuStartConfiguration : MiniGameStartConfiguration
{
    /// <summary>Gets the usual settings. Nobody is told when it opens.</summary>
    public static KanturuStartConfiguration Default => new()
    {
        PreStartMessageDelay = TimeSpan.Zero,
        TaskDuration = TimeSpan.FromHours(6),
        Timetable = [new(3, 0), new(11, 0), new(19, 0)],
    };

    /// <summary>Gets or sets how long the tower is open after a victory. It goes before the value of the event.</summary>
    [Display(Name = nameof(PlugInResources.KanturuStartConfiguration_TowerOpenDuration_Name), Description = nameof(PlugInResources.KanturuStartConfiguration_TowerOpenDuration_Description), ResourceType = typeof(PlugInResources))]
    public TimeSpan TowerOpenDuration { get; set; } = TimeSpan.FromHours(23);

    /// <summary>Gets or sets the end of the time in which the tower is open; <c>null</c> if it's closed. The game stores it here itself.</summary>
    [Display(Name = nameof(PlugInResources.KanturuStartConfiguration_TowerOpenUntilUtc_Name), Description = nameof(PlugInResources.KanturuStartConfiguration_TowerOpenUntilUtc_Description), ResourceType = typeof(PlugInResources))]
    public DateTime? TowerOpenUntilUtc { get; set; }

    /// <summary>Gets or sets how the event runs; <c>null</c> for the usual event.</summary>
    [Display(Name = nameof(PlugInResources.KanturuStartConfiguration_EventDefinition_Caption), ResourceType = typeof(PlugInResources))]
    public KanturuEventDefinition? EventDefinition { get; set; }
}

// <copyright file="PeriodicInvasionConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.InvasionEvents;

using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.PlugIns.EventRewards;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.Interfaces;

/// <summary>
/// Configuration data for a periodic invasion event.
/// Responsible only for describing the shape of the configuration (SRP).
/// Default values live in <see cref="InvasionConfigurationDefaults"/>.
/// </summary>
public class PeriodicInvasionConfiguration : PeriodicTaskConfiguration
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PeriodicInvasionConfiguration"/> class.
    /// </summary>
    public PeriodicInvasionConfiguration()
    {
        this.StartMessage = LocalizedString.WithVietnamese("Invasion has started!", "Quái vật xâm lăng đã bắt đầu!");
        this.EndMessage = LocalizedString.WithVietnamese("Invasion has ended!", "Đợt quái vật xâm lăng đã kết thúc.");
    }

    /// <summary>
    /// Gets or sets a value indicating whether all mobs should spawn on a single map,
    /// determined from the first mob's <see cref="InvasionSpawnConfiguration.MapIds"/>.
    /// When <c>true</c>, every mob in the invasion is placed on the same randomly-selected map
    /// rather than distributing across maps per their individual configurations.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.PeriodicInvasionConfiguration_ForceSingleMap_Name), Order = 100, ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool ForceSingleMap { get; set; }

    /// <summary>
    /// Gets or sets the monster spawns for this invasion.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.PeriodicInvasionConfiguration_Mobs_Name), Order = 101, ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public IList<InvasionSpawnConfiguration> Mobs { get; set; } = [];

    /// <summary>
    /// Gets or sets an optional extra prize awarded when winning or defeating the featured boss of this invasion.
    /// </summary>
    [Browsable(false)]
    public ExtraEventPrize ExtraPrize { get; set; } = new();
}
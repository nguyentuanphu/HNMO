// <copyright file="LossPerStage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;

/// <summary>The loss of a hero, a normal character or an outlaw.</summary>
public class LossPerStage
{
    /// <summary>Gets or sets who loses it.</summary>
    [Display(Name = nameof(PlugInResources.PlayerLosesExperienceAfterDeathPlugInConfiguration_State_Name), ResourceType = typeof(PlugInResources))]
    public HeroState State { get; set; }

    /// <summary>Gets or sets the percentage of the experience between the present and the next level.</summary>
    [Display(Name = nameof(PlugInResources.PlayerLosesExperienceAfterDeathPlugInConfiguration_ExperienceLossPercentage_Name), ResourceType = typeof(PlugInResources))]
    public double ExperienceLossPercentage { get; set; }
}

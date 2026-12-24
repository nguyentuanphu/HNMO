// <copyright file="PlayerLosesExperienceAfterDeathPlugInConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;

/// <summary>How much experience a death by a monster costs.</summary>
public class PlayerLosesExperienceAfterDeathPlugInConfiguration
{
    /// <summary>Gets or sets the losses. The entry with the highest level which isn't above the one of the character counts.</summary>
    [Display(Name = nameof(PlugInResources.PlayerLosesExperienceAfterDeathPlugInConfiguration_LossesPerLevel_Name), ResourceType = typeof(PlugInResources))]
    public ICollection<LossOfLevel> LossesPerLevel { get; set; } = [];

    /// <summary>Creates the default settings.</summary>
    /// <returns>The settings.</returns>
    public static PlayerLosesExperienceAfterDeathPlugInConfiguration CreateDefault() => new()
    {
        LossesPerLevel =
        [
            LossOfLevel.Create(11, false, 3),
            LossOfLevel.Create(151, false, 2),
            LossOfLevel.Create(221, false, 1),
            LossOfLevel.Create(0, true, 1),
        ],
    };

    /// <summary>Gets the percentage which a character loses.</summary>
    /// <param name="isMaster">Whether it gains master experience.</param>
    /// <param name="level">Its level; the master level if it gains master experience.</param>
    /// <param name="state">Whether it's a hero or an outlaw.</param>
    /// <returns>The percentage; 0 if there is no entry.</returns>
    /// <remarks>Heroes lose what a normal character loses, unless they have their own entry.</remarks>
    public double GetPercentage(bool isMaster, int level, HeroState state)
    {
        var losses = this.LossesPerLevel.Where(x => x.IsMaster == isMaster && x.MinimumLevel <= level).MaxBy(x => x.MinimumLevel)?.Losses;
        var loss = losses?.FirstOrDefault(x => x.State == state)
            ?? (state < HeroState.Normal ? losses?.FirstOrDefault(x => x.State == HeroState.Normal) : null);
        return loss?.ExperienceLossPercentage ?? 0;
    }
}

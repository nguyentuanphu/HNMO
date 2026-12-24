// <copyright file="PlayerLosesExperienceAfterDeathPlugInConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Entities;

/// <summary>How much experience a death by a monster costs.</summary>
public class PlayerLosesExperienceAfterDeathPlugInConfiguration
{
    /// <summary>Gets or sets the losses. The entry with the highest level which isn't above the one of the character counts.</summary>
    public ICollection<LevelLoss> LossesPerLevel { get; set; } = [];

    /// <summary>Creates the default settings.</summary>
    /// <returns>The settings.</returns>
    public static PlayerLosesExperienceAfterDeathPlugInConfiguration CreateDefault() => new()
    {
        LossesPerLevel =
        [
            LevelLoss.Create(11, false, 3),
            LevelLoss.Create(151, false, 2),
            LevelLoss.Create(221, false, 1),
            LevelLoss.Create(0, true, 1),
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

    /// <summary>The losses from a level on.</summary>
    public class LevelLoss
    {
        /// <summary>Gets or sets the lowest level.</summary>
        public int MinimumLevel { get; set; }

        /// <summary>Gets or sets a value indicating whether it's for master levels.</summary>
        public bool IsMaster { get; set; }

        /// <summary>Gets or sets the losses of heroes, normal characters and outlaws.</summary>
        public ICollection<StateLoss> Losses { get; set; } = [];

        /// <summary>Creates an entry with the usual losses of outlaws.</summary>
        /// <param name="minimumLevel">The lowest level.</param>
        /// <param name="isMaster">Whether it's for master levels.</param>
        /// <param name="percentage">What somebody loses who isn't an outlaw.</param>
        /// <returns>The entry.</returns>
        internal static LevelLoss Create(int minimumLevel, bool isMaster, double percentage) => new()
        {
            MinimumLevel = minimumLevel,
            IsMaster = isMaster,
            Losses =
            [
                new() { State = HeroState.Normal, ExperienceLossPercentage = percentage },
                new() { State = HeroState.PlayerKillWarning, ExperienceLossPercentage = 5 },
                new() { State = HeroState.PlayerKiller1stStage, ExperienceLossPercentage = 10 },
                new() { State = HeroState.PlayerKiller2ndStage, ExperienceLossPercentage = 20 },
            ],
        };
    }

    /// <summary>The loss of a hero, a normal character or an outlaw.</summary>
    public class StateLoss
    {
        /// <summary>Gets or sets who loses it.</summary>
        public HeroState State { get; set; }

        /// <summary>Gets or sets the percentage of the experience between the present and the next level.</summary>
        public double ExperienceLossPercentage { get; set; }
    }
}

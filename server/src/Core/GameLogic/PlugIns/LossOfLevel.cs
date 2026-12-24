// <copyright file="LossOfLevel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Entities;

/// <summary>The losses from a level on.</summary>
public class LossOfLevel
{
    /// <summary>Gets or sets the lowest level.</summary>
    public int MinimumLevel { get; set; }

    /// <summary>Gets or sets a value indicating whether it's for master levels.</summary>
    public bool IsMaster { get; set; }

    /// <summary>Gets or sets the losses of heroes, normal characters and outlaws.</summary>
    public ICollection<LossPerStage> Losses { get; set; } = [];

    /// <summary>Creates an entry with the usual losses of outlaws.</summary>
    /// <param name="minimumLevel">The lowest level.</param>
    /// <param name="isMaster">Whether it's for master levels.</param>
    /// <param name="percentage">What somebody loses who isn't an outlaw.</param>
    /// <returns>The entry.</returns>
    internal static LossOfLevel Create(int minimumLevel, bool isMaster, double percentage) => new()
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

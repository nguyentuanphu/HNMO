// <copyright file="PlayerLosesMoneyAfterDeathPlugInConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>How much money a death by a monster costs.</summary>
public class PlayerLosesMoneyAfterDeathPlugInConfiguration
{
    /// <summary>Gets or sets the losses. The entry with the highest level which isn't above the one of the character counts.</summary>
    public ICollection<LevelLoss> LossesPerLevel { get; set; } = [];

    /// <summary>Creates the default settings.</summary>
    /// <returns>The settings.</returns>
    public static PlayerLosesMoneyAfterDeathPlugInConfiguration CreateDefault() => new()
    {
        LossesPerLevel =
        [
            new() { MinimumLevel = 10, InventoryMoneyLossPercentage = 1 },
            new() { MinimumLevel = 150, InventoryMoneyLossPercentage = 2 },
            new() { MinimumLevel = 220, InventoryMoneyLossPercentage = 3 },
            new() { IsMaster = true, InventoryMoneyLossPercentage = 4 },
        ],
    };

    /// <summary>Gets what a character loses.</summary>
    /// <param name="isMaster">Whether it has a master class.</param>
    /// <param name="level">Its level; the master level for a master class.</param>
    /// <returns>The entry, or <c>null</c>.</returns>
    public LevelLoss? GetLoss(bool isMaster, int level) => this.LossesPerLevel.Where(x => x.IsMaster == isMaster && x.MinimumLevel <= level).MaxBy(x => x.MinimumLevel);

    /// <summary>The losses from a level on.</summary>
    public class LevelLoss
    {
        /// <summary>Gets or sets the lowest level.</summary>
        public int MinimumLevel { get; set; }

        /// <summary>Gets or sets a value indicating whether it's for master classes.</summary>
        public bool IsMaster { get; set; }

        /// <summary>Gets or sets the percentage of the money which the character carries.</summary>
        public double InventoryMoneyLossPercentage { get; set; }

        /// <summary>Gets or sets the percentage of the money in the vault.</summary>
        public double VaultMoneyLossPercentage { get; set; }
    }
}

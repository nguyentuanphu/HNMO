// <copyright file="PlayerLosesMoneyAfterDeathPlugInConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>How much money a death by a monster costs.</summary>
public class PlayerLosesMoneyAfterDeathPlugInConfiguration
{
    /// <summary>Gets or sets the losses. The entry with the highest level which isn't above the one of the character counts.</summary>
    [Display(Name = nameof(PlugInResources.PlayerLosesMoneyAfterDeathPlugInConfiguration_LossesPerLevel_Name), ResourceType = typeof(PlugInResources))]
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
        [Display(Name = nameof(PlugInResources.PlayerLosesMoneyAfterDeathPlugInConfiguration_MinimumLevel_Name), ResourceType = typeof(PlugInResources))]
        public int MinimumLevel { get; set; }

        /// <summary>Gets or sets a value indicating whether it's for master classes.</summary>
        [Display(Name = nameof(PlugInResources.PlayerLosesMoneyAfterDeathPlugInConfiguration_IsMaster_Name), ResourceType = typeof(PlugInResources))]
        public bool IsMaster { get; set; }

        /// <summary>Gets or sets the percentage of the money which the character carries.</summary>
        [Display(Name = nameof(PlugInResources.PlayerLosesMoneyAfterDeathPlugInConfiguration_InventoryMoneyLossPercentage_Name), ResourceType = typeof(PlugInResources))]
        public double InventoryMoneyLossPercentage { get; set; }

        /// <summary>Gets or sets the percentage of the money in the vault.</summary>
        [Display(Name = nameof(PlugInResources.PlayerLosesMoneyAfterDeathPlugInConfiguration_VaultMoneyLossPercentage_Name), ResourceType = typeof(PlugInResources))]
        public double VaultMoneyLossPercentage { get; set; }
    }
}

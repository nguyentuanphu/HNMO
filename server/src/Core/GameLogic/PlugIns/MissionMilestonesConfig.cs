// <copyright file="MissionMilestonesConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;

/// <summary>Configuration for level and reset milestone coin rewards.</summary>
public class MissionMilestonesConfig
{
    /// <summary>Gets or sets a value indicating whether milestone rewards are enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the reward currency type.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.GoblinPoints;

    /// <summary>Gets or sets the configured level milestone brackets.</summary>
    public IList<MissionMilestoneLevelConfig> Levels { get; set; } =
    [
        new() { Level = 100, Coins = 20 },
        new() { Level = 200, Coins = 30 },
        new() { Level = 300, Coins = 50 },
        new() { Level = 400, Coins = 80 },
    ];

    /// <summary>Gets or sets coins awarded per reset.</summary>
    public int CoinsPerReset { get; set; } = 50;
}

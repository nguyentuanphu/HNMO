// <copyright file="MissionLoginCalendarConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;

/// <summary>Configuration for daily login calendar rewards.</summary>
public class MissionLoginCalendarConfig
{
    /// <summary>Gets or sets a value indicating whether the login calendar is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the reward currency type.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.GoblinPoints;

    /// <summary>Gets or sets default coins awarded on standard days.</summary>
    public int DefaultCoins { get; set; } = 5;

    /// <summary>Gets or sets milestone day overrides.</summary>
    public IList<MissionLoginCalendarDayConfig> Days { get; set; } =
    [
        new() { Day = 7, Coins = 20 },
        new() { Day = 14, Coins = 30 },
        new() { Day = 28, Coins = 60 },
    ];
}

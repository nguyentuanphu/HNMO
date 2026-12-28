// <copyright file="MissionOnlineTimeConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;

/// <summary>Configuration for hourly play-time coin rewards inside <see cref="MissionsPlugIn"/>.</summary>
public class MissionOnlineTimeConfig
{
    /// <summary>Gets or sets a value indicating whether hourly play-time coins are enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the reward currency type.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.GoblinPoints;

    /// <summary>Gets or sets coins earned per online hour.</summary>
    public int CoinsPerHour { get; set; } = 5;

    /// <summary>Gets or sets the maximum coins earned per day from online time.</summary>
    public int DailyCap { get; set; } = 40;

    /// <summary>Gets or sets a value indicating whether offline auto-leveling counts at half rate.</summary>
    public bool AutoPlayCountsHalf { get; set; } = true;
}

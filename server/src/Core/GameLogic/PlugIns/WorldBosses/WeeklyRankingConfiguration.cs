// <copyright file="WeeklyRankingConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.WorldBosses;

using HNMO.DataModel.Configuration;

/// <summary>Weekly ranking configuration for Boss Hunt and mini-games.</summary>
public sealed class WeeklyRankingConfiguration
{
    /// <summary>Gets or sets a value indicating whether weekly payouts are enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the coin currency.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.GoblinPoints;

    /// <summary>Gets or sets coin payouts for ranks 1..10.</summary>
    public List<int> RankCoins { get; set; } = [200, 120, 80, 30, 30, 30, 30, 30, 30, 30];

    /// <summary>Gets or sets points awarded for finishing a mini-game.</summary>
    public int PointsFinish { get; set; } = 1;

    /// <summary>Gets or sets points awarded for winning a mini-game.</summary>
    public int PointsWin { get; set; } = 3;
}

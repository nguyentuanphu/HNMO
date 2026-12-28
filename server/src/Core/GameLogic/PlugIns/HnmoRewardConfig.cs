// <copyright file="HnmoRewardConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;

/// <summary>Configurable reward bundle of Zen, coins, and items.</summary>
public class HnmoRewardConfig
{
    /// <summary>Gets or sets the Zen amount awarded.</summary>
    public int Zen { get; set; }

    /// <summary>Gets or sets the item rewards awarded.</summary>
    public IList<HnmoRewardItemConfig> Items { get; set; } = [];

    /// <summary>Gets or sets the coin amount awarded.</summary>
    public int Coins { get; set; }

    /// <summary>Gets or sets the coin currency type.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.GoblinPoints;
}

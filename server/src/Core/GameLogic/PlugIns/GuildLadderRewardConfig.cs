// <copyright file="GuildLadderRewardConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;

/// <summary>Defines seasonal/period guild ladder rewards for a rank range.</summary>
public class GuildLadderRewardConfig
{
    /// <summary>Gets or sets the inclusive starting rank.</summary>
    public int RankFrom { get; set; } = 1;

    /// <summary>Gets or sets the inclusive ending rank.</summary>
    public int RankTo { get; set; } = 1;

    /// <summary>Gets or sets coins awarded per guild member.</summary>
    public int CoinsPerMember { get; set; }

    /// <summary>Gets or sets additional bonus coins for the Guild Master.</summary>
    public int MasterBonusCoins { get; set; }

    /// <summary>Gets or sets the coin currency type.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.GoblinPoints;

    /// <summary>Gets or sets Zen awarded per guild member.</summary>
    public int ZenPerMember { get; set; }

    /// <summary>Gets or sets bonus items awarded per guild member.</summary>
    public IList<HnmoRewardItemConfig> Items { get; set; } = [];
}

// <copyright file="WorldBossRewardTier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.WorldBosses;

using HNMO.DataModel.Configuration;

/// <summary>Reward configuration for a world boss tier.</summary>
public sealed class WorldBossRewardTier
{
    /// <summary>Gets or sets the coin currency.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.GoblinPoints;

    /// <summary>Gets or sets the coin amount.</summary>
    public int Coins { get; set; }

    /// <summary>Gets or sets the Zen amount.</summary>
    public long Zen { get; set; }

    /// <summary>Gets or sets optional item reward (<c>group:number:level:count</c>).</summary>
    public string ItemSpec { get; set; } = string.Empty;
}

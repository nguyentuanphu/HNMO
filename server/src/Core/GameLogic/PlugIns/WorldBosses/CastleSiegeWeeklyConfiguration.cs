// <copyright file="CastleSiegeWeeklyConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.WorldBosses;

using HNMO.DataModel.Configuration;

/// <summary>Weekly Castle Siege payout configuration.</summary>
public sealed class CastleSiegeWeeklyConfiguration
{
    /// <summary>Gets or sets a value indicating whether weekly Castle Siege payouts are enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the coin currency.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.WCoinC;

    /// <summary>Gets or sets the coins awarded per winning guild member.</summary>
    public int CoinsPerMember { get; set; } = 50;
}

// <copyright file="TopRacePrize.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.TopRaces;

using HNMO.DataModel.Configuration;

/// <summary>Prize tier for a rank range inside a <see cref="TopRaceDefinition"/>.</summary>
public sealed class TopRacePrize
{
    /// <summary>Gets or sets the starting rank (1-based).</summary>
    public int RankFrom { get; set; } = 1;

    /// <summary>Gets or sets the ending rank (inclusive).</summary>
    public int RankTo { get; set; } = 1;

    /// <summary>Gets or sets the coin currency.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.WCoinC;

    /// <summary>Gets or sets the coin amount.</summary>
    public int Coins { get; set; }

    /// <summary>Gets or sets the Zen amount.</summary>
    public long Zen { get; set; }

    /// <summary>Gets or sets optional item reward spec.</summary>
    public string ItemSpec { get; set; } = string.Empty;
}

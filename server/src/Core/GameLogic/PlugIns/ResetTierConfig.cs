// <copyright file="ResetTierConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;

/// <summary>One reset-count tier in <see cref="ResetOptionsConfiguration"/>.</summary>
public class ResetTierConfig
{
    /// <summary>Gets or sets the inclusive lower current reset bound.</summary>
    public int FromResets { get; set; }

    /// <summary>Gets or sets the inclusive upper current reset bound (-1 for unlimited).</summary>
    public int ToResets { get; set; } = -1;

    /// <summary>Gets or sets the required character level before VIP discount.</summary>
    public int RequiredLevel { get; set; } = 400;

    /// <summary>Gets or sets the character level after resetting.</summary>
    public int LevelAfterReset { get; set; } = 1;

    /// <summary>Gets or sets the base Zen cost.</summary>
    public long Zen { get; set; }

    /// <summary>Gets or sets a value indicating whether <see cref="Zen"/> scales by the new reset number.</summary>
    public bool ZenTimesResetNumber { get; set; }

    /// <summary>Gets or sets the coin fee.</summary>
    public int Coins { get; set; }

    /// <summary>Gets or sets the coin type for <see cref="Coins"/>.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.GoblinPoints;

    /// <summary>Gets or sets the base level-up points awarded by this tier.</summary>
    public int Points { get; set; } = 500;

    /// <summary>Gets or sets the points mode (0 = cumulative per reset count or fixed bonus according to <see cref="ClearStats"/>).</summary>
    public int PointsMode { get; set; }

    /// <summary>Gets or sets a value indicating whether base stats are reset when resetting.</summary>
    public bool ClearStats { get; set; } = true;

    /// <summary>Gets or sets the daily reset limit in this tier (0 or negative for unlimited).</summary>
    public int DailyLimit { get; set; }

    /// <summary>Gets or sets the required items for this tier.</summary>
    public IList<ResetItemRequirementConfig> Items { get; set; } = [];
}

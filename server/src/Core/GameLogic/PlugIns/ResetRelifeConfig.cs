// <copyright file="ResetRelifeConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.DataModel.Configuration;

/// <summary>Relife (grand reset) settings for <see cref="ResetOptionsConfiguration"/>.</summary>
public class ResetRelifeConfig
{
    /// <summary>Gets or sets a value indicating whether relife is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the minimum reset count needed to relife.</summary>
    public int ResetsNeeded { get; set; } = 50;

    /// <summary>Gets or sets the required character level to relife.</summary>
    public int RequiredLevel { get; set; } = 400;

    /// <summary>Gets or sets the level after relifing.</summary>
    public int LevelAfterRelife { get; set; } = 1;

    /// <summary>Gets or sets the Zen cost.</summary>
    public long Zen { get; set; } = 50_000_000;

    /// <summary>Gets or sets the coin cost.</summary>
    public int Coins { get; set; }

    /// <summary>Gets or sets the coin type for <see cref="Coins"/>.</summary>
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.GoblinPoints;

    /// <summary>Gets or sets the percentage of current resets kept after relife.</summary>
    public int KeepResetsPercent { get; set; }

    /// <summary>Gets or sets bonus points awarded per relife count.</summary>
    public int PointsPerRelife { get; set; } = 2000;

    /// <summary>Gets or sets the maximum number of relifes per character (0 or negative for unlimited).</summary>
    public int MaximumRelifes { get; set; } = 10;

    /// <summary>Gets or sets the daily relife limit (0 or negative for unlimited).</summary>
    public int DailyLimit { get; set; } = 1;

    /// <summary>Gets or sets the required items to relife.</summary>
    public IList<ResetItemRequirementConfig> Items { get; set; } = [];
}

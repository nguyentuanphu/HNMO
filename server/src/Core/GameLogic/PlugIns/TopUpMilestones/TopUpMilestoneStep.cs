// <copyright file="TopUpMilestoneStep.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.TopUpMilestones;

using HNMO.DataModel.Configuration;

/// <summary>A single cumulative VND top-up milestone step.</summary>
public sealed class TopUpMilestoneStep
{
    public string Id { get; set; } = string.Empty;
    public long ThresholdVnd { get; set; }
    public string TitleEn { get; set; } = string.Empty;
    public string TitleVi { get; set; } = string.Empty;
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.WCoinC;
    public int Coins { get; set; }
    public long Zen { get; set; }
    public byte ItemGroup { get; set; }
    public short ItemNumber { get; set; }
    public int ItemQuantity { get; set; }
}

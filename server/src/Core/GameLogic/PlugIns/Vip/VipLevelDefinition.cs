// <copyright file="VipLevelDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Vip;

using HNMO.DataModel.Configuration;

/// <summary>A VIP tier definition.</summary>
public sealed class VipLevelDefinition
{
    public int LevelId { get; set; }
    public string NameEn { get; set; } = string.Empty;
    public string NameVi { get; set; } = string.Empty;
    public int ExperiencePercent { get; set; }
    public int ZenPercent { get; set; }
    public int DailyCoins { get; set; }
    public CashShopCoinType DailyCoinType { get; set; } = CashShopCoinType.WCoinC;
    public List<VipOffer> Offers { get; set; } = [];
}

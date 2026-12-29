// <copyright file="VipOffer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Vip;

using HNMO.DataModel.Configuration;

/// <summary>A purchasable VIP duration offer.</summary>
public sealed class VipOffer
{
    public int Days { get; set; }
    public int Price { get; set; }
    public CashShopCoinType CoinType { get; set; } = CashShopCoinType.WCoinC;
}

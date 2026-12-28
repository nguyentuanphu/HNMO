// <copyright file="CashShopCoinCaption.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using HNMO.DataModel.Configuration;

/// <summary>Human-readable captions for <see cref="CashShopCoinType"/> values (§1.2).</summary>
public static class CashShopCoinCaption
{
    /// <summary>Gets the display caption for <paramref name="coinType"/>.</summary>
    /// <param name="coinType">The coin type.</param>
    /// <returns>The formatted caption.</returns>
    public static string GetCaption(CashShopCoinType coinType) => coinType switch
    {
        CashShopCoinType.WCoinC => "WCoin (C)",
        CashShopCoinType.WCoinP => "WCoin (P)",
        CashShopCoinType.GoblinPoints => "Goblin Points",
        _ => coinType.ToString(),
    };
}

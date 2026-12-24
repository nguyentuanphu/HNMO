// <copyright file="CashShopCoinTypeExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CashShop;

using HNMO.DataModel.Configuration;

/// <summary>Knows the numbers of the coins in the client.</summary>
internal static class CashShopCoinTypeExtensions
{
    /// <summary>Gets the type of the coins which the client means.</summary>
    /// <param name="coinIndex">The number of the client.</param>
    /// <returns>The type; <c>null</c> if there is none with this number.</returns>
    public static CashShopCoinType? ToCoinType(this uint coinIndex) => coinIndex switch
    {
        508 => CashShopCoinType.WCoinC,
        509 => CashShopCoinType.WCoinP,
        0 => CashShopCoinType.GoblinPoints,
        _ => null,
    };
}

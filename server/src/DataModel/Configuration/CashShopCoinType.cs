// <copyright file="CashShopCoinType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The type of coin with which a <see cref="CashShopPackage"/> is paid.
/// </summary>
public enum CashShopCoinType
{
    /// <summary>
    /// The package is paid with <see cref="Entities.Account.WCoinC"/>.
    /// </summary>
    WCoinC,

    /// <summary>
    /// The package is paid with <see cref="Entities.Account.WCoinP"/>.
    /// </summary>
    WCoinP,

    /// <summary>
    /// The package is paid with <see cref="Entities.Account.GoblinPoints"/>.
    /// </summary>
    GoblinPoints,
}

/// <summary>
/// Shared display names for <see cref="CashShopCoinType"/>.
/// </summary>
public static class CashShopCoinTypeExtensions
{
    /// <summary>Returns the player-facing currency name for <paramref name="coin"/>.</summary>
    /// <param name="coin">The coin type.</param>
    /// <returns>The display name.</returns>
    public static string ToDisplayName(this CashShopCoinType coin) => coin switch
    {
        CashShopCoinType.WCoinC => "W Coin (C)",
        CashShopCoinType.WCoinP => "W Coin (P)",
        CashShopCoinType.GoblinPoints => "Goblin Points",
        _ => coin.ToString(),
    };
}

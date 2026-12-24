// <copyright file="PlayerShopCurrenciesConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerShopCurrencies;

using HNMO.DataModel.Configuration.Items;

/// <summary>With what players can pay in personal stores, besides the usual money.</summary>
/// <remarks>Unconfirmed: all values at first. Nothing is allowed then, until the administrator chooses it.</remarks>
public class PlayerShopCurrenciesConfiguration
{
    /// <summary>Gets or sets the kinds of items.</summary>
    public IList<ItemDefinition> PriceItems { get; set; } = [];

    /// <summary>Gets or sets the highest price in items.</summary>
    public int MaximumItemAmount { get; set; } = 1000;

    /// <summary>Gets or sets a value indicating whether the coins C are allowed.</summary>
    public bool IsWCoinCAllowed { get; set; }

    /// <summary>Gets or sets a value indicating whether the coins P are allowed.</summary>
    public bool IsWCoinPAllowed { get; set; }

    /// <summary>Gets or sets a value indicating whether the goblin points are allowed.</summary>
    public bool IsGoblinPointsAllowed { get; set; }

    /// <summary>Gets or sets the highest price in coins.</summary>
    public int MaximumCoinAmount { get; set; } = 1_000_000;
}

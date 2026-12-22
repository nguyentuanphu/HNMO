// <copyright file="WarpCosts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>The price of a warp.</summary>
public static class WarpCosts
{
    /// <summary>Gets the price of a warp. Outlaws pay more, but less so in a battle zone of the Gens.</summary>
    /// <param name="costs">The normal price.</param>
    /// <param name="isOutlaw">If set to <c>true</c>, the player is a player killer of the first stage or higher.</param>
    /// <param name="isBattleZone">If set to <c>true</c>, the target is a battle zone.</param>
    /// <returns>The price in Zen. It has 64 bits, so a high price can't become negative.</returns>
    public static long GetPrice(int costs, bool isOutlaw, bool isBattleZone) => (long)costs * (!isOutlaw ? 1 : isBattleZone ? 2 : 50);
}

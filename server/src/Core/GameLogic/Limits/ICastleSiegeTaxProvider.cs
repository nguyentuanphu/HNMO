// <copyright file="ICastleSiegeTaxProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Adds the taxes of the guild which owns the castle to what players pay.</summary>
public interface ICastleSiegeTaxProvider
{
    /// <summary>Lets a player pay for something from a merchant.</summary>
    /// <param name="player">The player.</param>
    /// <param name="cost">The price without the tax.</param>
    /// <returns><c>false</c> if the player has too little money. Then nothing was paid.</returns>
    ValueTask<bool> TryPayStoreCostAsync(Player player, long cost);

    /// <summary>Lets a player pay for the work on items.</summary>
    /// <param name="player">The player.</param>
    /// <param name="cost">The price without the tax.</param>
    /// <returns><c>false</c> if the player has too little money. Then nothing was paid.</returns>
    ValueTask<bool> TryPayChaosCostAsync(Player player, long cost);

    /// <summary>Pays the fee of the castle owner for the hunting ground.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>false</c> if the player can't or doesn't want to pay it.</returns>
    ValueTask<bool> TryPayHuntEntryFeeAsync(Player player);
}

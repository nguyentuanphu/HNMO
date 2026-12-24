// <copyright file="ISharedCoins.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>Keeps the coins of a player the same in all realms which share them.</summary>
public interface ISharedCoins
{
    /// <summary>Saves a player. The change of its coins counts together with the save, or not at all.</summary>
    /// <param name="player">The player, whose turn of the persistence the caller has.</param>
    /// <param name="save">The save in the own realm.</param>
    /// <returns><c>false</c> if nothing was saved; <c>null</c> if nobody knows it.</returns>
    ValueTask<bool?> SaveAsync(Player player, Func<ValueTask<bool>> save);

    /// <summary>Gives a player the coins which were granted to its shared account.</summary>
    /// <param name="player">The player, whose turn of the persistence the caller has.</param>
    /// <returns>The task.</returns>
    ValueTask ApplyGrantsAsync(Player player);
}

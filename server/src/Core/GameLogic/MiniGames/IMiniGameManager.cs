// <copyright file="IMiniGameManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.DataModel.Configuration;

/// <summary>Knows the running mini games.</summary>
/// <remarks>Missing until the events are there: the list of the games of a type, coming back after a lost connection, and the removal.</remarks>
public interface IMiniGameManager
{
    /// <summary>Gets the running game for a player, or makes it.</summary>
    /// <param name="miniGameDefinition">What it is.</param>
    /// <param name="requester">The player.</param>
    /// <returns>The game; <c>null</c> if this server can't run it.</returns>
    ValueTask<MiniGameContext?> GetOrCreateAsync(MiniGameDefinition miniGameDefinition, Player requester);

    /// <summary>Gets the running game for a player.</summary>
    /// <param name="miniGameDefinition">What it is.</param>
    /// <param name="requester">The player; it isn't necessary for a game which everybody shares.</param>
    /// <returns>The game; <c>null</c> if there is none.</returns>
    MiniGameContext? TryGetRunningMiniGame(MiniGameDefinition miniGameDefinition, Player? requester);
}

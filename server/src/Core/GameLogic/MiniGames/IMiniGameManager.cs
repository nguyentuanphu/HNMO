// <copyright file="IMiniGameManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.DataModel.Configuration;

/// <summary>Keeps the running mini games.</summary>
public interface IMiniGameManager
{
    /// <summary>Occurs after the map of a new mini game was made.</summary>
    event EventHandler<GameMap>? GameMapCreated;

    /// <summary>Occurs after a mini game with its map is gone.</summary>
    event EventHandler<GameMap>? GameMapRemoved;

    /// <summary>Gets the maps of the running mini games.</summary>
    IReadOnlyList<GameMap> Maps { get; }

    /// <summary>Gets the running game of a mini game, or makes it.</summary>
    /// <param name="miniGameDefinition">The mini game.</param>
    /// <param name="requester">Who wants to enter; <c>null</c> if the game opens for everybody.</param>
    /// <returns>The running game; <c>null</c> if there can't be one.</returns>
    ValueTask<MiniGameContext?> GetOrCreateAsync(MiniGameDefinition miniGameDefinition, Player? requester);

    /// <summary>Gets the running game of a mini game.</summary>
    /// <param name="miniGameDefinition">The mini game.</param>
    /// <param name="requester">Who wants to enter, if it's known.</param>
    /// <returns>The running game; <c>null</c> if there is none, or if each player or party has its own one and the requester isn't known.</returns>
    MiniGameContext? TryGetRunningMiniGame(MiniGameDefinition miniGameDefinition, Player? requester);

    /// <summary>Gets all running games of a type.</summary>
    /// <param name="miniGameType">The type.</param>
    /// <returns>The games.</returns>
    IReadOnlyList<MiniGameContext> GetRunningMiniGames(MiniGameType miniGameType);

    /// <summary>Brings a player back who has lost the connection during a game. It's called before the player comes to a map.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if there was such a game.</returns>
    ValueTask<bool> TryRejoinAsync(Player player);

    /// <summary>Ends a running game with its map.</summary>
    /// <param name="miniGame">The game.</param>
    /// <returns>The task.</returns>
    ValueTask RemoveAsync(MiniGameContext miniGame);
}

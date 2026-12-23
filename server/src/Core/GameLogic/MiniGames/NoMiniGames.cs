// <copyright file="NoMiniGames.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.DataModel.Configuration;

/// <summary>There are no mini games.</summary>
public sealed class NoMiniGames : IMiniGameManager
{
    /// <inheritdoc />
    public event EventHandler<GameMap>? GameMapCreated
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public event EventHandler<GameMap>? GameMapRemoved
    {
        add { }
        remove { }
    }

    /// <summary>Gets the instance.</summary>
    public static NoMiniGames Instance { get; } = new();

    /// <inheritdoc />
    public IReadOnlyList<GameMap> Maps => [];

    /// <inheritdoc />
    public ValueTask<MiniGameContext?> GetOrCreateAsync(MiniGameDefinition miniGameDefinition, Player? requester) => default;

    /// <inheritdoc />
    public MiniGameContext? TryGetRunningMiniGame(MiniGameDefinition miniGameDefinition, Player? requester) => null;

    /// <inheritdoc />
    public IReadOnlyList<MiniGameContext> GetRunningMiniGames(MiniGameType miniGameType) => [];

    /// <inheritdoc />
    public ValueTask<bool> TryRejoinAsync(Player player) => default;

    /// <inheritdoc />
    public ValueTask RemoveAsync(MiniGameContext miniGame) => default;
}

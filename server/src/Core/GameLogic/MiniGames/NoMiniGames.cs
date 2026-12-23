// <copyright file="NoMiniGames.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.DataModel.Configuration;

/// <summary>Stands in for the manager of the mini games, until the events are there. No game ever runs.</summary>
public sealed class NoMiniGames : IMiniGameManager
{
    /// <summary>Gets the instance.</summary>
    public static NoMiniGames Instance { get; } = new();

    /// <inheritdoc />
    public ValueTask<MiniGameContext?> GetOrCreateAsync(MiniGameDefinition miniGameDefinition, Player requester) => default;

    /// <inheritdoc />
    public MiniGameContext? TryGetRunningMiniGame(MiniGameDefinition miniGameDefinition, Player? requester) => null;
}

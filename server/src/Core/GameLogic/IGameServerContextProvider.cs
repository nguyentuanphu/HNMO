// <copyright file="IGameServerContextProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Something which has a running game, for example a game server.</summary>
public interface IGameServerContextProvider
{
    /// <summary>Gets the game.</summary>
    IGameServerContext Context { get; }
}

// <copyright file="MiniGameState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>How far a running mini game is.</summary>
public enum MiniGameState
{
    /// <summary>Nothing is known.</summary>
    Undefined,

    /// <summary>Players can enter.</summary>
    Open,

    /// <summary>The entrance is closed, and the game begins soon.</summary>
    Closed,

    /// <summary>The game runs.</summary>
    Playing,

    /// <summary>The game is over, and the players leave.</summary>
    Ended,

    /// <summary>The game doesn't exist any more.</summary>
    Disposed,
}

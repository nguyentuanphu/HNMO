// <copyright file="DoppelgangerState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>How far a game with Doppelgangers is. Only <see cref="Playing"/> and <see cref="Ended"/> are shown.</summary>
public enum DoppelgangerState
{
    /// <summary>The players wait.</summary>
    Waiting,

    /// <summary>The game begins soon.</summary>
    Ready,

    /// <summary>The game runs.</summary>
    Playing,

    /// <summary>The game is over.</summary>
    Ended,
}

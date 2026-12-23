// <copyright file="IllusionTempleEventStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>How far a game in the Illusion Temple is. Unconfirmed: the name of the first value.</summary>
public enum IllusionTempleEventStatus
{
    /// <summary>The players wait for the game.</summary>
    WaitingRoom,

    /// <summary>The players stand at their places and prepare.</summary>
    Preparation,

    /// <summary>The teams fight.</summary>
    BattleStarted,

    /// <summary>The game is over.</summary>
    Ended,
}

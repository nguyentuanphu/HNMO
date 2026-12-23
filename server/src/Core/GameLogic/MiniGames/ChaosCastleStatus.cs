// <copyright file="ChaosCastleStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>How far a game in the Chaos Castle is.</summary>
public enum ChaosCastleStatus
{
    /// <summary>The game has begun.</summary>
    Started,

    /// <summary>The whole floor is still there.</summary>
    Running,

    /// <summary>The outer ring of the floor is gone.</summary>
    RunningShrinkingStageOne,

    /// <summary>The middle ring of the floor is gone too.</summary>
    RunningShrinkingStageTwo,

    /// <summary>Only the innermost part of the floor is left.</summary>
    RunningShrinkingStageThree,

    /// <summary>The game is over, or the player has left it.</summary>
    Ended,
}

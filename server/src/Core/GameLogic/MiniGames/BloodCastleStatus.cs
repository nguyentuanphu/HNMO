// <copyright file="BloodCastleStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>How far a game in the Blood Castle is.</summary>
public enum BloodCastleStatus
{
    /// <summary>The game has begun.</summary>
    Started,

    /// <summary>The gate still stands.</summary>
    GateNotDestroyed,

    /// <summary>The gate is destroyed.</summary>
    GateDestroyed,

    /// <summary>The game is over, or the player has left it.</summary>
    Ended,
}

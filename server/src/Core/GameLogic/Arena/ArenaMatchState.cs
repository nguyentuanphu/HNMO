// <copyright file="ArenaMatchState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Arena;

/// <summary>Lifecycle state of an Arena match.</summary>
public enum ArenaMatchState : byte
{
    /// <summary>Waiting for participants or countdown.</summary>
    Waiting = 0,

    /// <summary>Match is active and combat scoring is live.</summary>
    Active = 1,

    /// <summary>Match completed with results recorded.</summary>
    Finished = 2,

    /// <summary>Match was cancelled before finishing.</summary>
    Cancelled = 3,
}

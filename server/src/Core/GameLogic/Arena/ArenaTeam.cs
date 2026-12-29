// <copyright file="ArenaTeam.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Arena;

/// <summary>Side assignment within an Arena match.</summary>
public enum ArenaTeam : byte
{
    /// <summary>No team (used for free-for-all Battle Royale).</summary>
    None = 0,

    /// <summary>First team / challenger side.</summary>
    TeamA = 1,

    /// <summary>Second team / defender side.</summary>
    TeamB = 2,
}

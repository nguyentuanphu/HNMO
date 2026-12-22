// <copyright file="MiniGameSuccessFlags.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The kinds of success in mini games.
/// </summary>
[Flags]
public enum MiniGameSuccessFlags
{
    /// <summary>No success.</summary>
    None = 0,

    /// <summary>The winner.</summary>
    Winner = 1,

    /// <summary>The winning party.</summary>
    WinningParty = 2,

    /// <summary>The winner, or a member of the winning party.</summary>
    WinnerOrInWinningParty = 4,

    /// <summary>The loser.</summary>
    Loser = 8,

    /// <summary>Alive.</summary>
    Alive = 16,

    /// <summary>Dead.</summary>
    Dead = 32,

    /// <summary>A winner exists.</summary>
    WinnerExists = 64,

    /// <summary>No winner exists.</summary>
    WinnerNotExists = 128,
}

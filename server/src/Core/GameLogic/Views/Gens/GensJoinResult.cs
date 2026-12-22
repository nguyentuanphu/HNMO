// <copyright file="GensJoinResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Gens;

/// <summary>
/// The results of joining a gens.
/// </summary>
public enum GensJoinResult
{
    /// <summary>The player has joined.</summary>
    Success,

    /// <summary>The player already belongs to one.</summary>
    AlreadyJoined,

    /// <summary>The player has left one too recently.</summary>
    LeftRecently,

    /// <summary>The level is too low.</summary>
    LevelTooLow,

    /// <summary>The guild of the player prevents it.</summary>
    GuildMember,

    /// <summary>The guild master prevents it.</summary>
    GuildMaster,

    /// <summary>The player is in a party.</summary>
    InParty,
}

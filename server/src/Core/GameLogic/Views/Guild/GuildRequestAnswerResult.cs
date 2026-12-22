// <copyright file="GuildRequestAnswerResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// The answers to asking for a place in a guild.
/// </summary>
public enum GuildRequestAnswerResult
{
    /// <summary>The guild master has refused.</summary>
    Refused,

    /// <summary>The guild master has accepted.</summary>
    Accepted,

    /// <summary>The guild is full.</summary>
    GuildFull,

    /// <summary>The other player has left the game.</summary>
    Disconnected,

    /// <summary>The other player isn't a guild master.</summary>
    NotTheGuildMaster,

    /// <summary>The player already has a guild.</summary>
    AlreadyHaveGuild,

    /// <summary>One of them is busy.</summary>
    GuildMasterOrRequesterIsBusy,

    /// <summary>The player needs at least level 6.</summary>
    MinimumLevel6,

    /// <summary>The guild master belongs to no gens.</summary>
    GuildMasterNotInGens,

    /// <summary>The guild master belongs to the other gens.</summary>
    GuildMasterInDifferentGens,

    /// <summary>The player doesn't belong to the gens of the guild master.</summary>
    NotInGensOfGuildMaster,
}

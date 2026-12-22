// <copyright file="GuildWarRequestResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// The results of declaring a guild war.
/// </summary>
public enum GuildWarRequestResult
{
    /// <summary>There is no such guild.</summary>
    GuildNotFound,

    /// <summary>The other guild master was asked.</summary>
    RequestSentToGuildMaster,

    /// <summary>The other guild master isn't in the game.</summary>
    GuildMasterOffline,

    /// <summary>The player has no guild.</summary>
    NotInGuild,

    /// <summary>It failed.</summary>
    Failed,

    /// <summary>The player isn't the guild master.</summary>
    NotTheGuildMaster,

    /// <summary>There is already a war.</summary>
    AlreadyInWar,
}

// <copyright file="GuildKickSuccess.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// The results of removing a guild member.
/// </summary>
public enum GuildKickSuccess : byte
{
    /// <summary>It failed.</summary>
    Failed,

    /// <summary>The player isn't the guild master.</summary>
    FailedBecausePlayerIsNotGuildMaster,

    /// <summary>The member was removed.</summary>
    KickSucceeded,

    /// <summary>The guild is gone.</summary>
    GuildDisband,
}

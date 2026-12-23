// <copyright file="GuildJoinRequestingArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;

/// <summary>A player who is about to ask for joining a guild.</summary>
/// <param name="requester">The player who wants to join.</param>
/// <param name="guildMaster">The master of the guild.</param>
public class GuildJoinRequestingArgs(Player requester, Player guildMaster) : CancelEventArgs
{
    /// <summary>Gets the player who wants to join.</summary>
    public Player Requester { get; } = requester;

    /// <summary>Gets the master of the guild.</summary>
    public Player GuildMaster { get; } = guildMaster;
}

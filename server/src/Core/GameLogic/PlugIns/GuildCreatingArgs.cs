// <copyright file="GuildCreatingArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;

/// <summary>A guild which is about to be founded.</summary>
/// <param name="creator">The player who founds it.</param>
/// <param name="guildName">The name of the guild.</param>
public class GuildCreatingArgs(Player creator, string guildName) : CancelEventArgs
{
    /// <summary>Gets the player who founds it.</summary>
    public Player Creator { get; } = creator;

    /// <summary>Gets the name of the guild.</summary>
    public string GuildName { get; } = guildName;
}

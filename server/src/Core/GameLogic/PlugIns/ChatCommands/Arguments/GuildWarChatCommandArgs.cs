// <copyright file="GuildWarChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>The guild which is challenged.</summary>
public class GuildWarChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the name of the guild.</summary>
    [Argument("guildname")]
    [ValueReference(ChatCommandValueReference.GuildName)]
    public string GuildName { get; set; } = string.Empty;
}

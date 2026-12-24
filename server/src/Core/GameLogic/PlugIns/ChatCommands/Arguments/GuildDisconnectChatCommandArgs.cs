// <copyright file="GuildDisconnectChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>The guild whose members have to leave.</summary>
public class GuildDisconnectChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the name of the guild.</summary>
    [Argument("guild")]
    [ValueReference(ChatCommandValueReference.GuildName)]
    public string GuildName { get; set; } = string.Empty;
}

// <copyright file="DiscordChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>What a player does about Discord.</summary>
/// <remarks>Unconfirmed: the names of both values.</remarks>
public class DiscordChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets what is done. Without it, the player is told how it stands.</summary>
    [Argument("action", false)]
    [ValidValues("link", "unlink", "notify")]
    public string? Action { get; set; }

    /// <summary>Gets or sets which notifications are switched on or off.</summary>
    [Argument("type", false)]
    [ValidValues("letter", "login", "friend")]
    public string? NotificationType { get; set; }
}

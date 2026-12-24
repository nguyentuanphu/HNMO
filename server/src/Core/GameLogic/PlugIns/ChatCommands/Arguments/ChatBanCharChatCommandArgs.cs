// <copyright file="ChatBanCharChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>A character who can't chat for a while.</summary>
public class ChatBanCharChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the name of the character.</summary>
    [Argument("characterName")]
    [ValueReference(ChatCommandValueReference.CharacterName)]
    public string CharacterName { get; set; } = string.Empty;

    /// <summary>Gets or sets the time in minutes.</summary>
    [Argument("durationMinutes")]
    public int DurationMinutes { get; set; }
}

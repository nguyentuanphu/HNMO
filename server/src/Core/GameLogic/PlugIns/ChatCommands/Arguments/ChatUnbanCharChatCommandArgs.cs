// <copyright file="ChatUnbanCharChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>A character who can chat again.</summary>
public class ChatUnbanCharChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the name of the character.</summary>
    [Argument("characterName")]
    [ValueReference(ChatCommandValueReference.CharacterName)]
    public string CharacterName { get; set; } = string.Empty;
}

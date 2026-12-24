// <copyright file="DisconnectChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>The character who has to leave.</summary>
public class DisconnectChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the name of the character.</summary>
    [Argument("char")]
    [ValueReference(ChatCommandValueReference.CharacterName)]
    public string CharacterName { get; set; } = string.Empty;
}

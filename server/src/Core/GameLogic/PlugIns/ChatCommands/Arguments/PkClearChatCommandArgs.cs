// <copyright file="PkClearChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Whose murders are cleared.</summary>
public class PkClearChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the name of the character. Without one it's the player who writes the command.</summary>
    [Argument("char", false)]
    [ValueReference(ChatCommandValueReference.CharacterName)]
    public string? CharacterName { get; set; }
}

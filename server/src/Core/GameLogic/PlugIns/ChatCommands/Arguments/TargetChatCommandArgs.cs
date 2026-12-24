// <copyright file="TargetChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Who is meant by a command.</summary>
public class TargetChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the name of the character. Without one it's the player who writes the command.</summary>
    [Argument(isRequired: false)]
    [ValueReference(ChatCommandValueReference.CharacterName)]
    public string? CharacterName { get; set; }
}

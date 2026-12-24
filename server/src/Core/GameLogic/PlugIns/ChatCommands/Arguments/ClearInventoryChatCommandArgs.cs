// <copyright file="ClearInventoryChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Whose bag is cleared.</summary>
public class ClearInventoryChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the name of the character; only for game masters.</summary>
    [Argument(isRequired: false)]
    [ValueReference(ChatCommandValueReference.CharacterName)]
    public string? CharacterName { get; set; }
}

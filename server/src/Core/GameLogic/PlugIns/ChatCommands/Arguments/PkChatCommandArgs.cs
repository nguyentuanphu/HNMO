// <copyright file="PkChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>A new state as hero or outlaw.</summary>
public class PkChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the name of the character.</summary>
    [Argument("char")]
    [ValueReference(ChatCommandValueReference.CharacterName)]
    public string CharacterName { get; set; } = string.Empty;

    /// <summary>Gets or sets the steps from the normal state; a hero has less than 0.</summary>
    [Argument("pk_lvl")]
    public int Level { get; set; }

    /// <summary>Gets or sets the number of murders.</summary>
    [Argument("pk_count")]
    public int Count { get; set; }
}

// <copyright file="SkinChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>The look of a game master.</summary>
public class SkinChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the number of the monster; 0 for the own look.</summary>
    [Argument("skin")]
    [ValueReference(ChatCommandValueReference.MonsterNumber)]
    public short SkinNumber { get; set; }
}

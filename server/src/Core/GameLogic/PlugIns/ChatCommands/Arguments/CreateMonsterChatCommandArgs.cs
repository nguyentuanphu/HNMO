// <copyright file="CreateMonsterChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>A new monster.</summary>
public class CreateMonsterChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the number of the kind of monster.</summary>
    [Argument("number")]
    [ValueReference(ChatCommandValueReference.MonsterNumber)]
    public short MonsterNumber { get; set; }

    /// <summary>Gets or sets a value indicating whether it acts by itself.</summary>
    [Argument("intelligence", false)]
    public bool IsIntelligent { get; set; } = true;
}

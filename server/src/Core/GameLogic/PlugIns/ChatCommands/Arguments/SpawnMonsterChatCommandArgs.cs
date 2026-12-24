// <copyright file="SpawnMonsterChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

using System.ComponentModel.DataAnnotations;

/// <summary>New monsters.</summary>
public class SpawnMonsterChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the number of the kind of monster.</summary>
    [Argument("number")]
    [ValueReference(ChatCommandValueReference.MonsterNumber)]
    public short MonsterNumber { get; set; }

    /// <summary>Gets or sets how many appear.</summary>
    [Argument("count", false)]
    [Range(1, 50)]
    public int Count { get; set; } = 1;
}

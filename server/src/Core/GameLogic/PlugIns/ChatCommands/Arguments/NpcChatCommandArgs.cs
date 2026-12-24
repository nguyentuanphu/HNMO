// <copyright file="NpcChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>The merchant whose store opens.</summary>
public class NpcChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the number of the merchant; only for game masters.</summary>
    [Argument("number", false)]
    [ValueReference(ChatCommandValueReference.MonsterNumber)]
    public short? NpcNumber { get; set; }
}

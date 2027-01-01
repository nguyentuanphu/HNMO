// <copyright file="EscrowChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Arguments for <see cref="EscrowChatCommandPlugIn"/>.</summary>
public class EscrowChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the optional sub-command (<c>status</c>, <c>cancel</c>, or <c>claim</c>).</summary>
    [Argument("action", false)]
    public string? Action { get; set; }

    /// <summary>Gets or sets the optional contract ID (used with <c>cancel</c>).</summary>
    [Argument("contractId", false)]
    public string? ContractId { get; set; }
}

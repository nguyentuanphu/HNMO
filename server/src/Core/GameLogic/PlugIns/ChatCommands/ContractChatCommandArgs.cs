// <copyright file="ContractChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Arguments for <see cref="ContractChatCommandPlugIn"/>.</summary>
public class ContractChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the optional target character name.</summary>
    [Argument("target", false)]
    public string? Target { get; set; }
}

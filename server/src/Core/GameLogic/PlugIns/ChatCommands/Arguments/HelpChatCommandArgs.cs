// <copyright file="HelpChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>The command which is explained.</summary>
public class HelpChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the command, with or without its slash.</summary>
    [Argument("command", false)]
    public string? CommandName { get; set; }
}

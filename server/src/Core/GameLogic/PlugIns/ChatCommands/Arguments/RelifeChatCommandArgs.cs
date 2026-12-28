// <copyright file="RelifeChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Arguments for <c>/relife</c>.</summary>
public class RelifeChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the optional action (<c>info</c>).</summary>
    [Argument("action", false)]
    public string? Action { get; set; }
}

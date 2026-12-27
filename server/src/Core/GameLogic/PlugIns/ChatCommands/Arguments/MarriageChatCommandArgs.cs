// <copyright file="MarriageChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Arguments for the <c>/marry</c> chat command.</summary>
public class MarriageChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the action (<c>propose</c>, <c>accept</c>, <c>decline</c>, <c>divorce</c>, <c>tp</c>, <c>title</c>) or player name.</summary>
    [Argument("action", false)]
    public string? Action { get; set; }

    /// <summary>Gets or sets the target player name or custom title.</summary>
    [Argument("target", false)]
    public string? Target { get; set; }
}

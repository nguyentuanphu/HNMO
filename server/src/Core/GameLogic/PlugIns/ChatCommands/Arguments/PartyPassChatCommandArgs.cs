// <copyright file="PartyPassChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Arguments for the <c>/partypass</c> chat command.</summary>
public class PartyPassChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the subcommand (<c>set</c>, <c>off</c>, <c>join</c>, or <c>spot</c>).</summary>
    [Argument("action", false)]
    public string? Action { get; set; }

    /// <summary>Gets or sets the password (for <c>set</c>), leader name (for <c>join</c>), or spot name (for <c>spot</c>).</summary>
    [Argument("first", false)]
    public string? First { get; set; }

    /// <summary>Gets or sets the password when joining a leader's party.</summary>
    [Argument("second", false)]
    public string? Second { get; set; }
}

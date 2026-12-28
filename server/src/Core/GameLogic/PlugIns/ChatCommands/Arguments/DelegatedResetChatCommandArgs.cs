// <copyright file="DelegatedResetChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Arguments for <c>/autoreset</c> and <c>/uythac</c>.</summary>
public class DelegatedResetChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the optional toggle action (<c>on</c>, <c>off</c>, <c>bat</c>, <c>tat</c>).</summary>
    [Argument("mode", false)]
    public string? Mode { get; set; }
}

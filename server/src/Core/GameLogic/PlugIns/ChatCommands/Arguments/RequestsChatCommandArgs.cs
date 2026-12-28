// <copyright file="RequestsChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Arguments for the <c>/requests</c> chat command.</summary>
public class RequestsChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the optional mode (<c>on</c> or <c>off</c>).</summary>
    [Argument("mode", false)]
    public string? Mode { get; set; }
}

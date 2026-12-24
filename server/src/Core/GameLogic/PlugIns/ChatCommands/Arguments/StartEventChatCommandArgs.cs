// <copyright file="StartEventChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>The event which starts.</summary>
public class StartEventChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the short name of the event.</summary>
    [Argument("event")]
    [ValidValues("bc", "cc", "ds", "it", "kanturu")]
    public string Event { get; set; } = string.Empty;
}

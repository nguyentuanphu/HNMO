// <copyright file="StartDurationChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Optional duration argument in seconds for Arena GM start commands.</summary>
public class StartDurationChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the sign-up window duration in seconds (<c>10..3600</c>).</summary>
    [Argument("seconds", false)]
    public int? Seconds { get; set; }
}

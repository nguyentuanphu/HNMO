// <copyright file="CustomRankChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Arguments for the <c>/title</c> chat command.</summary>
public class CustomRankChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the optional rank identifier or <c>auto</c>.</summary>
    [Argument("rankId", false)]
    public string? RankId { get; set; }
}

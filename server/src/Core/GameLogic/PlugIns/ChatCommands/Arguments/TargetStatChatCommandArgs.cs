// <copyright file="TargetStatChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>A stat, and whose it is.</summary>
public class TargetStatChatCommandArgs : TargetChatCommandArgs
{
    /// <summary>Gets or sets the short name of the stat.</summary>
    [Argument("stat")]
    public string Stat { get; set; } = string.Empty;
}

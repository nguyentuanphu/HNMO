// <copyright file="TargetStatValueChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>A stat, its new value, and who gets it.</summary>
public class TargetStatValueChatCommandArgs : TargetChatCommandArgs
{
    /// <summary>Gets or sets the short name of the stat.</summary>
    [Argument("stat")]
    public string Stat { get; set; } = string.Empty;

    /// <summary>Gets or sets the new value.</summary>
    [Argument("amount")]
    public int Amount { get; set; }
}

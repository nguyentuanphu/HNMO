// <copyright file="TargetValueChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>A new value, and who gets it.</summary>
public class TargetValueChatCommandArgs : TargetChatCommandArgs
{
    /// <summary>Gets or sets the new value.</summary>
    [Argument("amount")]
    public int Amount { get; set; }
}

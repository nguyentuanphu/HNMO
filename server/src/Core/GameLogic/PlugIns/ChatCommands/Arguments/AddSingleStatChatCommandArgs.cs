// <copyright file="AddSingleStatChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>The number of points for a stat.</summary>
public class AddSingleStatChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the points.</summary>
    [Argument("amount")]
    public ushort Amount { get; set; }
}

// <copyright file="AddStatChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>A stat and the number of points for it.</summary>
public class AddStatChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the short name of the stat.</summary>
    [Argument("stat")]
    public string Stat { get; set; } = string.Empty;

    /// <summary>Gets or sets the points.</summary>
    [Argument("amount")]
    public ushort Amount { get; set; }
}

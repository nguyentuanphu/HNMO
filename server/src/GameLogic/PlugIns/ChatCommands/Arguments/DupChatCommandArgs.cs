// <copyright file="DupChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>
/// Arguments used by <see cref="DupChatCommandPlugIn"/>.
/// </summary>
public class DupChatCommandArgs : ArgumentsBase
{
    /// <summary>
    /// Gets or sets the optional bag cell (1-64) or equipped slot (e1-e12). Defaults to the first item in the bag.
    /// </summary>
    [Argument("slot", false)]
    public string? Slot { get; set; }

    /// <summary>
    /// Gets or sets the number of clones to create (defaults to 1).
    /// </summary>
    [Argument("count", false)]
    public int Count { get; set; } = 1;
}

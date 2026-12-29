// <copyright file="LockItemChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Arguments for <see cref="LockItemChatCommandPlugIn"/> and <see cref="UnlockItemChatCommandPlugIn"/>.</summary>
public class LockItemChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the inventory slot.</summary>
    [Argument("slot")]
    public byte Slot { get; set; }

    /// <summary>Gets or sets the optional 4-digit PIN.</summary>
    [Argument("pin", false)]
    public string? Pin { get; set; }
}

// <copyright file="LockPinChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Arguments for <see cref="LockChatCommandPlugIn"/> and <see cref="UnlockChatCommandPlugIn"/>.</summary>
public class LockPinChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the 4-digit PIN.</summary>
    [Argument("pin", false)]
    public string? Pin { get; set; }
}

// <copyright file="VaultChatCommandArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Arguments for <see cref="VaultChatCommandPlugIn"/>.</summary>
public class VaultChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the optional page number or <c>buy</c>.</summary>
    [Argument("target", false)]
    public string? Target { get; set; }
}

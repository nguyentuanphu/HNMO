// <copyright file="PostChatCommandConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

/// <summary>The settings of <see cref="PostChatCommandPlugIn"/>.</summary>
public class PostChatCommandConfiguration
{
    /// <summary>Gets or sets the price of a message; 0 for none.</summary>
    public int RequiredZen { get; set; } = 1_000;

    /// <summary>Gets or sets the seconds between two messages of a player; 0 for none.</summary>
    public int CooldownSeconds { get; set; } = 5;

    /// <summary>Gets or sets what stands before the name.</summary>
    public string Prefix { get; set; } = "[POST]";
}

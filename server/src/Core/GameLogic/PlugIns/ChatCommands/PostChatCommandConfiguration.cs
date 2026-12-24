// <copyright file="PostChatCommandConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

/// <summary>The settings of <see cref="PostChatCommandPlugIn"/>.</summary>
public class PostChatCommandConfiguration
{
    /// <summary>Gets or sets the level which is needed.</summary>
    public int MinimumLevel { get; set; } = 50;

    /// <summary>Gets or sets the price of a message.</summary>
    public int RequiredZen { get; set; } = 100_000;

    /// <summary>Gets or sets the seconds between two messages of a player.</summary>
    public int CooldownSeconds { get; set; } = 5;

    /// <summary>Gets or sets what stands before the name.</summary>
    public string Prefix { get; set; } = "[POST]";
}

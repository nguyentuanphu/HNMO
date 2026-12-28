// <copyright file="DiscordChannelDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord.Provisioning;

/// <summary>Channel definition in <see cref="DiscordServerLayout"/>.</summary>
public sealed class DiscordChannelDefinition
{
    /// <summary>Gets or sets the logical key.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets the Discord channel name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional channel topic.</summary>
    public string? Topic { get; set; }

    /// <summary>Gets or sets a value indicating whether the channel is an announcement channel.</summary>
    public bool IsAnnouncement { get; set; }

    /// <summary>Gets or sets a value indicating whether members cannot send messages.</summary>
    public bool IsReadOnly { get; set; }

    /// <summary>Gets or sets the notification categories routed to this channel.</summary>
    public List<DiscordChannelCategory> Notifications { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether this channel hosts the status embed.</summary>
    public bool ShowsStatus { get; set; }

    /// <summary>Gets or sets a value indicating whether this channel bridges world chat.</summary>
    public bool IsWorldChat { get; set; }
}

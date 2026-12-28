// <copyright file="DiscordCategoryDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord.Provisioning;

/// <summary>Category definition in <see cref="DiscordServerLayout"/>.</summary>
public sealed class DiscordCategoryDefinition
{
    /// <summary>Gets or sets the logical key.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets the Discord category name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the role keys allowed to view this private category.</summary>
    public List<string> VisibleTo { get; set; } = [];

    /// <summary>Gets or sets the channels inside this category.</summary>
    public List<DiscordChannelDefinition> Channels { get; set; } = [];
}

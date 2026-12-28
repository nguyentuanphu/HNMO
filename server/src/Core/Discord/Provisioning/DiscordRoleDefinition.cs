// <copyright file="DiscordRoleDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord.Provisioning;

/// <summary>Role definition in <see cref="DiscordServerLayout"/>.</summary>
public sealed class DiscordRoleDefinition
{
    /// <summary>Gets or sets the logical key.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets the Discord role name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the hex color string.</summary>
    public string? Color { get; set; }

    /// <summary>Gets or sets a value indicating whether the role is hoisted.</summary>
    public bool IsHoisted { get; set; }
}

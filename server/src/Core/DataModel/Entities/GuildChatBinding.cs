// <copyright file="GuildChatBinding.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// The binding between the chat of a guild and an external channel.
/// </summary>
[AggregateRoot]
public class GuildChatBinding
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the id of the guild.</summary>
    public Guid GuildId { get; set; }

    /// <summary>Gets or sets the scope.</summary>
    public GuildChatScope Scope { get; set; }

    /// <summary>Gets or sets the provider.</summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>Gets or sets the id of the external server.</summary>
    public string ExternalServerId { get; set; } = string.Empty;

    /// <summary>Gets or sets the id of the external channel.</summary>
    public string ExternalChannelId { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the binding is hosted.</summary>
    public bool IsHosted { get; set; }

    /// <summary>Gets or sets who has bound it.</summary>
    public string? BoundBy { get; set; }

    /// <summary>Gets or sets the time of the binding.</summary>
    public DateTime BoundAt { get; set; }
}

// <copyright file="AccountExternalLink.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// A link between an account and an external user.
/// </summary>
[AggregateRoot]
public class AccountExternalLink
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the id of the account.</summary>
    public Guid AccountId { get; set; }

    /// <summary>Gets or sets the provider.</summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>Gets or sets the id of the external user.</summary>
    public string? ExternalUserId { get; set; }

    /// <summary>Gets or sets the name of the external user.</summary>
    public string? ExternalUserName { get; set; }

    /// <summary>Gets or sets the name of the character.</summary>
    public string? CharacterName { get; set; }

    /// <summary>Gets or sets the time of the link.</summary>
    public DateTime? LinkedAt { get; set; }

    /// <summary>Gets or sets the types of notifications.</summary>
    public AccountNotificationTypes Notifications { get; set; }

    /// <summary>Gets or sets the hash of the code.</summary>
    public string? CodeHash { get; set; }

    /// <summary>Gets or sets the time at which the code expires.</summary>
    public DateTime? CodeExpiresAt { get; set; }
}

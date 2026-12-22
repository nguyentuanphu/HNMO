// <copyright file="AssetOperation.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// An operation with assets of an account.
/// </summary>
[AggregateRoot]
public class AssetOperation
{
    /// <summary>Gets or sets the id.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the id of the account.</summary>
    public Guid AccountId { get; set; }

    /// <summary>Gets or sets the kind.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>Gets or sets the hash of the payload.</summary>
    public string PayloadHash { get; set; } = string.Empty;

    /// <summary>Gets or sets the detail.</summary>
    public string? Detail { get; set; }

    /// <summary>Gets or sets the pending key.</summary>
    public string? PendingKey { get; set; }

    /// <summary>Gets or sets the pending count.</summary>
    public int PendingCount { get; set; }

    /// <summary>Gets or sets the source.</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>Gets or sets the time of the creation.</summary>
    public DateTime CreatedAt { get; set; }
}

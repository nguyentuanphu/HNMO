// <copyright file="AdminAuditEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>Persisted audit record for an admin operation.</summary>
public sealed class AdminAuditEntry
{
    /// <summary>Gets or sets the audit entry ID.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Gets or sets the creation timestamp in UTC.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Gets or sets the actor ID.</summary>
    public string ActorId { get; set; } = string.Empty;

    /// <summary>Gets or sets the actor name.</summary>
    public string ActorName { get; set; } = string.Empty;

    /// <summary>Gets or sets the frontend name.</summary>
    public string Frontend { get; set; } = string.Empty;

    /// <summary>Gets or sets the operation name.</summary>
    public string Operation { get; set; } = string.Empty;

    /// <summary>Gets or sets the sanitized arguments JSON.</summary>
    public string ArgumentsJson { get; set; } = string.Empty;

    /// <summary>Gets or sets the outcome status (<c>"Pending"</c>, <c>"Succeeded"</c>, or <c>"Failed"</c>).</summary>
    public string Status { get; set; } = "Pending";

    /// <summary>Gets or sets the sanitized result JSON.</summary>
    public string? ResultJson { get; set; }

    /// <summary>Gets or sets the error message, if failed.</summary>
    public string? ErrorMessage { get; set; }
}

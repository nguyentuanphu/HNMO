// <copyright file="IAdminAuditRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;

/// <summary>Persists and queries admin operation audit entries.</summary>
public interface IAdminAuditRepository
{
    /// <summary>Gets an audit entry by ID.</summary>
    /// <param name="id">The audit entry ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The audit entry, or <c>null</c>.</returns>
    ValueTask<AdminAuditEntry?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Records a new pending audit entry.</summary>
    /// <param name="entry">The audit entry.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    ValueTask AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken);

    /// <summary>Completes an existing audit entry.</summary>
    /// <param name="id">The audit entry ID.</param>
    /// <param name="status">The final status.</param>
    /// <param name="resultJson">The sanitized result JSON.</param>
    /// <param name="errorMessage">The optional error message.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    ValueTask CompleteAsync(Guid id, string status, string? resultJson, string? errorMessage, CancellationToken cancellationToken);

    /// <summary>Reads paged audit entries.</summary>
    /// <param name="offset">The offset.</param>
    /// <param name="limit">The page size.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The entries and total count.</returns>
    ValueTask<(IReadOnlyList<AdminAuditEntry> Items, int Total)> ReadAsync(int offset, int limit, CancellationToken cancellationToken);
}

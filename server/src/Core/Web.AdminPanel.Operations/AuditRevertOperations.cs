// <copyright file="AuditRevertOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>Reverts previously succeeded admin operations recorded in the audit log (§2.4.2).</summary>
public sealed class AuditRevertOperations(
    AdminOperationExecutor executor,
    AuditRevertOperations.IAuditRevertHandler? handler = null)
{
    /// <summary>Abstraction for reverting an audited change.</summary>
    public interface IAuditRevertHandler
    {
        /// <summary>Applies the inverse of <paramref name="entry"/>.</summary>
        /// <param name="entry">The audit entry to revert.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if reverted.</returns>
        Task<bool> RevertAsync(AdminAuditEntry entry, CancellationToken cancellationToken);
    }

    /// <summary>Reverts the audit entry identified by <paramref name="auditEntryId"/> (<c>Administrator</c>).</summary>
    /// <param name="auditEntryId">The audit entry ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> RevertAsync(Guid auditEntryId, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Administrator),
            "audit_revert",
            new { auditEntryId },
            async _ =>
            {
                if (auditEntryId == Guid.Empty)
                {
                    throw new AdminOperationException("Audit entry ID is required.", AdminOperationErrorKind.InvalidInput);
                }

                var entry = await executor.Audit.GetAsync(auditEntryId, cancellationToken).ConfigureAwait(false)
                    ?? throw new AdminResourceNotFoundException($"Audit entry '{auditEntryId}' was not found.", nameof(auditEntryId));

                if (!string.Equals(entry.Status, "Succeeded", StringComparison.Ordinal))
                {
                    throw new AdminOperationException("Only succeeded audit entries can be reverted.", AdminOperationErrorKind.Conflict);
                }

                if (handler is null)
                {
                    throw new AdminOperationException("Audit revert handler is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                var reverted = await handler.RevertAsync(entry, cancellationToken).ConfigureAwait(false);
                return new { auditEntryId, reverted };
            },
            cancellationToken);
}

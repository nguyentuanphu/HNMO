// <copyright file="IItemExpiryAuditSink.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;

/// <summary>Records audit entries when time-limited items expire.</summary>
public interface IItemExpiryAuditSink
{
    /// <summary>Records an expired item audit entry.</summary>
    /// <param name="record">The audit record.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the entry is recorded.</returns>
    ValueTask RecordExpiredAsync(ItemExpiryAuditRecord record, CancellationToken cancellationToken = default);
}

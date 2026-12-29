// <copyright file="NullItemExpiryAuditSink.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;

/// <summary>No-op fallback <see cref="IItemExpiryAuditSink"/>.</summary>
public sealed class NullItemExpiryAuditSink : IItemExpiryAuditSink
{
    /// <summary>Gets the shared instance.</summary>
    public static NullItemExpiryAuditSink Instance { get; } = new();

    /// <inheritdoc />
    public ValueTask RecordExpiredAsync(ItemExpiryAuditRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        return ValueTask.CompletedTask;
    }
}

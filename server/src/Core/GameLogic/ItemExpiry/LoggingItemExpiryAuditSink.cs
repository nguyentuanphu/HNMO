// <copyright file="LoggingItemExpiryAuditSink.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>Default <see cref="IItemExpiryAuditSink"/> that emits structured log entries for expired items.</summary>
/// <param name="logger">The logger.</param>
public sealed class LoggingItemExpiryAuditSink(ILogger<LoggingItemExpiryAuditSink> logger) : IItemExpiryAuditSink
{
    /// <inheritdoc />
    public ValueTask RecordExpiredAsync(ItemExpiryAuditRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        var expiresAtUtc = record.ExpiresAtUtc.ToUniversalTime();
        logger.LogInformation(
            "Item movement {MoveKind}: item {ItemId} ({ItemName}) owned by {OwnerId} at slot {Slot} expired at {ExpiresAtUtc:O}.",
            record.MoveKind,
            record.ItemId,
            record.ItemName ?? string.Empty,
            record.OwnerId,
            record.Slot,
            expiresAtUtc);

        return ValueTask.CompletedTask;
    }
}

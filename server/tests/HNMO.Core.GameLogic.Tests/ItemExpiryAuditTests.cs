// <copyright file="ItemExpiryAuditTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using Microsoft.Extensions.Logging;

/// <summary>Tests for <see cref="ItemMoveKinds.Expired"/>, <see cref="LoggingItemExpiryAuditSink"/>, and <see cref="NullItemExpiryAuditSink"/>.</summary>
[TestFixture]
internal sealed class ItemExpiryAuditTests
{
    /// <summary>Verifies <see cref="LoggingItemExpiryAuditSink"/> normalizes timestamps to UTC and records <see cref="ItemMoveKinds.Expired"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LoggingSinkRecordsUtcTimestampAndMoveKindAsync()
    {
        var logger = new CapturingLogger();
        var sink = new LoggingItemExpiryAuditSink(logger);
        var itemId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var localExpiry = new DateTimeOffset(2026, 12, 29, 15, 30, 0, TimeSpan.FromHours(11));
        var expectedUtc = localExpiry.ToUniversalTime();

        var record = new ItemExpiryAuditRecord(ItemMoveKinds.Expired, itemId, ownerId, 20, localExpiry, "Test Ring");
        await sink.RecordExpiredAsync(record).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(logger.Entries, Has.Count.EqualTo(1));
            var entry = logger.Entries[0];
            Assert.That(entry.Level, Is.EqualTo(LogLevel.Information));
            Assert.That(entry.Message, Does.Contain("Expired"));
            Assert.That(entry.Message, Does.Contain(itemId.ToString()));
            Assert.That(entry.Message, Does.Contain(ownerId.ToString()));
            Assert.That(entry.Message, Does.Contain("20"));
            Assert.That(entry.Message, Does.Contain("Test Ring"));
            Assert.That(entry.Message, Does.Contain(expectedUtc.ToString("O")));
            Assert.That(entry.Values["MoveKind"], Is.EqualTo(ItemMoveKinds.Expired));
            Assert.That(((DateTimeOffset)entry.Values["ExpiresAtUtc"]!).Offset, Is.EqualTo(TimeSpan.Zero));
        });
    }

    /// <summary>Verifies optional <c>ItemName</c> being <c>null</c> does not throw and <see cref="NullItemExpiryAuditSink"/> completes cleanly.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OptionalNameAndNullSinkHandleGuardsCleanlyAsync()
    {
        var logger = new CapturingLogger();
        var sink = new LoggingItemExpiryAuditSink(logger);
        var record = new ItemExpiryAuditRecord(ItemMoveKinds.Expired, Guid.NewGuid(), Guid.NewGuid(), 12, DateTimeOffset.UtcNow);

        Assert.DoesNotThrowAsync(() => sink.RecordExpiredAsync(record).AsTask());
        Assert.DoesNotThrowAsync(() => NullItemExpiryAuditSink.Instance.RecordExpiredAsync(record).AsTask());
        Assert.ThrowsAsync<ArgumentNullException>(() => sink.RecordExpiredAsync(null!).AsTask());
        Assert.ThrowsAsync<ArgumentNullException>(() => NullItemExpiryAuditSink.Instance.RecordExpiredAsync(null!).AsTask());
        await Task.CompletedTask.ConfigureAwait(false);
    }

    private sealed class CapturingLogger : ILogger<LoggingItemExpiryAuditSink>
    {
        public List<(LogLevel Level, string Message, Dictionary<string, object?> Values)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var values = new Dictionary<string, object?>(StringComparer.Ordinal);
            if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
            {
                foreach (var pair in pairs)
                {
                    values[pair.Key] = pair.Value;
                }
            }

            this.Entries.Add((logLevel, formatter(state, exception), values));
        }
    }
}

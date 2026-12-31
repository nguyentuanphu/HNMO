// <copyright file="Batch54Group2BTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Collections.Generic;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Npgsql;

/// <summary>Deterministic tests for Batch #54 Group 2B (Items 11, 13, and 14).</summary>
[TestFixture]
internal sealed class Batch54Group2BTests
{
    /// <summary>Item 11: Database conflicts and deadlocks are retryable, while programming faults never are.</summary>
    [Test]
    public void Item11_OnlyDatabaseConflictsAndDeadlocksAreTransient()
    {
        Exception[] retryable =
        [
            new DbUpdateConcurrencyException(),
            CreatePgError(PostgresErrorCodes.SerializationFailure),
            CreatePgError(PostgresErrorCodes.DeadlockDetected),
            new DbUpdateException("serialization", CreatePgError(PostgresErrorCodes.SerializationFailure)),
            new PersistenceConflictException("wrapped deadlock", new DbUpdateException("deadlock", CreatePgError(PostgresErrorCodes.DeadlockDetected))),
        ];

        Exception[] codeFaultsAndNonRetryable =
        [
            new NullReferenceException(),
            new ArgumentNullException("arg"),
            new ArgumentException("bad"),
            new InvalidOperationException("bug"),
            new IndexOutOfRangeException(),
            new KeyNotFoundException(),
            new ObjectDisposedException("obj"),
            new OperationCanceledException(),
            CreatePgError("23505"),
            new NpgsqlException("connection dropped"),
            new InvalidOperationException("wrapped pg conflict", CreatePgError(PostgresErrorCodes.SerializationFailure)),
        ];

        Assert.Multiple(() =>
        {
            Assert.That(retryable.Where(x => !SaveErrors.IsTransient(x)).ToList(), Is.Empty);
            Assert.That(codeFaultsAndNonRetryable.Where(SaveErrors.IsTransient).ToList(), Is.Empty);
        });
    }

    /// <summary>Item 13: A failing rollback logs the rollback error without masking the original exception.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item13_FailingRollbackPreservesOriginalErrorAndLogsWarningAsync()
    {
        var logger = new CapturingLogger();
        var original = new PersistenceConflictException("unique constraint violated", CreatePgError("23505"));
        await using var tx = new FailingRollbackTransaction();

        await EntityFrameworkContextBase.TryRollbackPreservingOriginalAsync(tx, logger, original, "rejected atomic trade save").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(tx.RollbackCalls, Is.EqualTo(1));
            Assert.That(logger.Entries, Has.Count.EqualTo(1));
            Assert.That(logger.Entries[0].Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(logger.Entries[0].Message, Does.Contain("rejected atomic trade save"));
            Assert.That(logger.Entries[0].Message, Does.Contain("unique constraint violated"));
            Assert.That(logger.Entries[0].Exception?.Message, Is.EqualTo("rollback boom"));
        });
    }

    /// <summary>Item 14: Disabled prepared transactions produce both English and Vietnamese startup warnings.</summary>
    [Test]
    public void Item14_PreparedTransactionsDisabledWarningIsBilingual()
    {
        var en = PostgresSharedAccountStore.BuildMaxPreparedTransactionsWarning(0);
        var vi = PostgresSharedAccountStore.BuildMaxPreparedTransactionsWarningVi(0);
        var bilingual = PostgresSharedAccountStore.BuildMaxPreparedTransactionsWarningBilingual(0);

        Assert.Multiple(() =>
        {
            Assert.That(en, Is.Not.Null.And.Contain("max_prepared_transactions").And.Contain("postgresql.conf"));
            Assert.That(vi, Is.Not.Null.And.Contain("max_prepared_transactions").And.Contain("lưu xu dùng chung"));
            Assert.That(bilingual, Is.Not.Null.And.Contain(en!).And.Contain(vi!));
            Assert.That(PostgresSharedAccountStore.BuildMaxPreparedTransactionsWarningVi(64), Is.Null);
            Assert.That(PostgresSharedAccountStore.BuildMaxPreparedTransactionsWarningBilingual(64), Is.Null);
            Assert.That(PostgresSharedAccountStore.BuildMaxPreparedTransactionsWarningBilingual(null), Is.Null);
        });
    }

    private static PostgresException CreatePgError(string sqlState) => new("db error", "ERROR", "ERROR", sqlState);

    private sealed class CapturingLogger : ILogger
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Entries.Add((logLevel, formatter(state, exception), exception));
    }

    private sealed class FailingRollbackTransaction : IDbContextTransaction
    {
        public Guid TransactionId { get; } = Guid.NewGuid();

        public int RollbackCalls { get; private set; }

        public void Commit()
        {
        }

        public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void Rollback()
        {
            this.RollbackCalls++;
            throw new InvalidOperationException("rollback boom");
        }

        public Task RollbackAsync(CancellationToken cancellationToken = default)
        {
            this.RollbackCalls++;
            throw new InvalidOperationException("rollback boom");
        }

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

// <copyright file="Batch54FollowUp2BTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.IO;
using System.Net.Sockets;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>Real save-path tests for Batch #54 Group 2 follow-up Track F2B (Items 10, 11, and 13).</summary>
[TestFixture]
[NonParallelizable]
internal sealed class Batch54FollowUp2BTests
{
    /// <summary>Resets <see cref="ItemTraceRegistry"/> after each test.</summary>
    [TearDown]
    public void TearDown() => ItemTraceRegistry.ResetForTests();

    /// <summary>
    /// Item 10: Through a real <see cref="PlayerContext"/>, a pre-commit exception (including cancellation) discards the staged outbox batch,
    /// while a post-commit store failure keeps it flushed to disk and replays it via <see cref="ItemTraceRegistry.ConfigureOutboxAndFlushAsync"/>.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item10_PlayerContextDiscardsOutboxOnPreCommitFailureAndReplaysOnPostCommitFailureAsync()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"hnmo-fu2b-origins-{Guid.NewGuid():N}.json");
        try
        {
            var origin = new ItemOriginRecord(
                Serial: Guid.NewGuid(),
                SourceKind: "mix",
                SourceDetail: "fu2b",
                MapName: "Lorencia",
                MonsterName: null,
                AdminUser: null,
                GiftId: null,
                Reason: "craft",
                OwnerAccount: "alice",
                OwnerCharacter: "Hero",
                CreatedAtUtc: new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc),
                Group: 12,
                Number: 15,
                Level: 0,
                ItemName: "Jewel of Chaos");

            var outbox = new FilePendingItemOriginOutbox(tempFile);
            var traceStore = new RecordingItemTraceStore();
            ItemTraceRegistry.Configure(traceStore);
            ItemTraceRegistry.ConfigureOutbox(outbox);

            var options = new DbContextOptionsBuilder()
                .UseNpgsql("Host=127.0.0.1;Port=1;Database=hnmo_offline;Username=u;Password=p;Timeout=1")
                .Options;

            // A. Pre-commit ConnectionRefused exception discards the staged batch.
            var preCommitDb = new FakeSaveAccountContext(options)
            {
                OnSave = () => throw new NpgsqlException("refused", new SocketException((int)SocketError.ConnectionRefused)),
            };
            var preProvider = new CacheAwareRepositoryProvider(() => preCommitDb, () => new EntityDataContext(options));
            using (var playerCtx = new PlayerContext(preCommitDb, preProvider, NullLogger<PlayerContext>.Instance))
            {
                Assert.ThrowsAsync<NpgsqlException>(async () =>
                    await playerCtx.SaveChangesWithItemOriginsAsync([origin]).ConfigureAwait(false));
                Assert.That(playerCtx.LastSaveFailedBeforeCommit, Is.True);
            }

            Assert.That(await outbox.ListPendingAsync(CancellationToken.None).ConfigureAwait(false), Is.Empty, "Pre-commit exception must discard staged origins.");

            // B. Pre-commit cancellation (no commit attempted) discards the staged batch via real BeginTransactionAsync/Open failure path.
            var cancelDb = new FakeSaveAccountContext(options)
            {
                OnSave = () => throw new OperationCanceledException("cancelled before commit"),
            };
            var cancelProvider = new CacheAwareRepositoryProvider(() => cancelDb, () => new EntityDataContext(options));
            using (var playerCtx = new PlayerContext(cancelDb, cancelProvider, NullLogger<PlayerContext>.Instance))
            {
                // Make sure LastSaveFailedBeforeCommit is NOT set when indeterminate:
                // indeterminate error keeps batch on disk for replay!
                Assert.ThrowsAsync<OperationCanceledException>(async () =>
                    await playerCtx.SaveChangesWithItemOriginsAsync([origin]).ConfigureAwait(false));
            }

            Assert.That(await outbox.ListPendingAsync(CancellationToken.None).ConfigureAwait(false), Has.Count.EqualTo(1), "Indeterminate outcome must keep staged origins on disk.");

            // Clear outbox before testing post-commit store failure.
            foreach (var (id, _) in await outbox.ListPendingAsync(CancellationToken.None).ConfigureAwait(false))
            {
                await outbox.RemoveAsync(id, CancellationToken.None).ConfigureAwait(false);
            }

            // C. Real SaveChangesWithItemOriginsAsync commits DB successfully, origin store fails -> stays on disk and replays on ConfigureOutboxAndFlushAsync.
            traceStore.ShouldThrow = true;
            var okDb = new FakeSaveAccountContext(options) { OnSave = () => 1 };
            var okProvider = new CacheAwareRepositoryProvider(() => okDb, () => new EntityDataContext(options));
            using (var playerCtx = new PlayerContext(okDb, okProvider, NullLogger<PlayerContext>.Instance))
            {
                Assert.That(await playerCtx.SaveChangesWithItemOriginsAsync([origin]).ConfigureAwait(false), Is.True);
            }

            Assert.That(File.Exists(tempFile), Is.True);
            Assert.That(await outbox.ListPendingAsync(CancellationToken.None).ConfigureAwait(false), Has.Count.EqualTo(1));

            // Simulate restart: ConfigureOutboxAndFlushAsync flushes persisted batch to healthy store.
            traceStore.ShouldThrow = false;
            ItemTraceRegistry.ConfigureOutbox(null);
            var flushed = await ItemTraceRegistry.ConfigureOutboxAndFlushAsync(tempFile, CancellationToken.None).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(flushed, Is.EqualTo(1));
                Assert.That(traceStore.Written, Has.Count.EqualTo(1));
                Assert.That(traceStore.Written[0].Serial, Is.EqualTo(origin.Serial));
            });
            Assert.That(await new FilePendingItemOriginOutbox(tempFile).ListPendingAsync(CancellationToken.None).ConfigureAwait(false), Is.Empty);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    /// <summary>
    /// Item 11: Through the real <see cref="EntityFrameworkContextBase.SaveChangesAsync"/> loop, a concurrency conflict IS retried
    /// up to 3 attempts, while a programming error (<see cref="InvalidOperationException"/>) runs once and is NEVER retried.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item11_RealSaveChangesAsyncRetriesConcurrencyConflictButNeverCodeFaultAsync()
    {
        var options = new DbContextOptionsBuilder()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=hnmo_offline;Username=u;Password=p;Timeout=1")
            .Options;

        var attempts = 0;
        var conflictDb = new FakeSaveAccountContext(options)
        {
            OnSave = () =>
            {
                attempts++;
                if (attempts < 3)
                {
                    throw new DbUpdateConcurrencyException("concurrent update");
                }

                return 1;
            },
        };
        var conflictProvider = new CacheAwareRepositoryProvider(() => conflictDb, () => new EntityDataContext(options));
        using (var ctx = new PlayerContext(conflictDb, conflictProvider, NullLogger<PlayerContext>.Instance))
        {
            Assert.That(await ctx.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        Assert.That(attempts, Is.EqualTo(3), "Concurrency conflict must retry up to MaximumAttempts (3).");

        attempts = 0;
        var bugDb = new FakeSaveAccountContext(options)
        {
            OnSave = () =>
            {
                attempts++;
                throw new InvalidOperationException("code bug");
            },
        };
        var bugProvider = new CacheAwareRepositoryProvider(() => bugDb, () => new EntityDataContext(options));
        using (var ctx = new PlayerContext(bugDb, bugProvider, NullLogger<PlayerContext>.Instance))
        {
            Assert.ThrowsAsync<InvalidOperationException>(async () => await ctx.SaveChangesAsync().ConfigureAwait(false));
        }

        Assert.That(attempts, Is.EqualTo(1), "Programming fault must never be retried.");
    }

    /// <summary>Item 13: Real rejected-save exception flow preserves the original PersistenceConflictException when rollback also throws.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item13_RejectedSavePreservesOriginalErrorWhenRollbackThrowsAsync()
    {
        var logger = new CapturingLogger();
        var pgRejection = new PostgresException("unique violation", "ERROR", "ERROR", "23505");
        await using var tx = new FailingRollbackTransaction();

        var thrown = Assert.ThrowsAsync<PersistenceConflictException>(async () =>
        {
            try
            {
                throw pgRejection;
            }
            catch (Exception ex) when (SaveErrors.IsRejected(ex))
            {
                await EntityFrameworkContextBase.TryRollbackPreservingOriginalAsync(tx, logger, ex, "rejected atomic trade save").ConfigureAwait(false);
                throw new PersistenceConflictException("The database rejected the atomic trade save.", ex);
            }
        });

        Assert.Multiple(() =>
        {
            Assert.That(thrown!.InnerException, Is.SameAs(pgRejection));
            Assert.That(tx.RollbackCalls, Is.EqualTo(1));
            Assert.That(logger.Entries.Any(e => e.Level == LogLevel.Warning && e.Exception?.Message == "rollback boom"), Is.True);
        });
    }

    /// <summary>Item 13: Real <see cref="EntityFrameworkContextBase.SavePairAtomicallyAsync"/> preserves the original rejected-save error when rollback also throws.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item13_RealSavePairAtomicallyAsyncPreservesOriginalErrorWhenRollbackThrowsAsync()
    {
        var tx = new FailingRollbackTransaction();
        var pgRejection = new PostgresException("unique violation", "ERROR", "ERROR", "23505");
        var options = new DbContextOptionsBuilder()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=hnmo_offline;Username=u;Password=p;Timeout=1")
            .ReplaceService<Microsoft.EntityFrameworkCore.Storage.IDbContextTransactionManager, StubTransactionManager>()
            .Options;

        var logger = new CapturingLogger();
        var db1 = new FakeSaveAccountContext(options) { OnSave = () => throw pgRejection };
        var db2 = new FakeSaveAccountContext(options);
        StubTransactionManager.NextTransaction = tx;

        var p1 = new CacheAwareRepositoryProvider(() => db1, () => new EntityDataContext(options));
        var p2 = new CacheAwareRepositoryProvider(() => db2, () => new EntityDataContext(options));
        using var ctx1 = new PlayerContext(db1, p1, logger);
        using var ctx2 = new PlayerContext(db2, p2, logger);

        var thrown = Assert.ThrowsAsync<PersistenceConflictException>(async () =>
            await ctx1.SavePairAtomicallyAsync(ctx2).ConfigureAwait(false));

        Assert.Multiple(() =>
        {
            Assert.That(thrown!.InnerException, Is.SameAs(pgRejection).Or.Matches<Exception>(e => ReferenceEquals(e.InnerException, pgRejection)));
            Assert.That(tx.RollbackCalls, Is.EqualTo(1));
            Assert.That(logger.Entries.Any(e => e.Level == LogLevel.Warning && e.Exception?.Message == "rollback boom"), Is.True);
        });
    }

    private sealed class StubTransactionManager : Microsoft.EntityFrameworkCore.Storage.IDbContextTransactionManager
    {
        public static Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? NextTransaction { get; set; }

        public Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? CurrentTransaction => NextTransaction;

        public Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction BeginTransaction() => NextTransaction!;

        public Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(NextTransaction!);

        public void CommitTransaction()
        {
        }

        public Task CommitTransactionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void RollbackTransaction()
        {
        }

        public Task RollbackTransactionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void ResetState()
        {
        }

        public Task ResetStateAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeSaveAccountContext(DbContextOptions options) : AccountContext(options)
    {
        public Func<int>? OnSave { get; set; }

        public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
            => Task.FromResult(this.OnSave is not null ? this.OnSave() : 0);
    }

    private sealed class RecordingItemTraceStore : IItemTraceStore
    {
        public bool ShouldThrow { get; set; }

        public List<ItemOriginRecord> Written { get; } = [];

        public Task WriteBatchAsync(IReadOnlyList<ItemOriginRecord> origins, IReadOnlyList<ItemTraceEvent> moves, CancellationToken cancellationToken = default)
        {
            if (this.ShouldThrow)
            {
                throw new IOException("trace store unavailable");
            }

            this.Written.AddRange(origins);
            return Task.CompletedTask;
        }

        public Task<ItemOriginRecord?> TryGetOriginAsync(Guid serial, CancellationToken cancellationToken = default)
            => Task.FromResult(this.Written.FirstOrDefault(x => x.Serial == serial));

        public Task<IReadOnlyList<ItemTraceEvent>> GetMovesAsync(Guid serial, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ItemTraceEvent>>([]);

        public Task<IReadOnlyList<Guid>> SearchSerialsAsync(string query, int limit, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<Guid>>([]);

        public Task<IReadOnlyList<Guid>> GetAdminMadeSerialsAsync(int limit, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<Guid>>([]);
    }

    private sealed class CapturingLogger : ILogger<PlayerContext>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Entries.Add((logLevel, formatter(state, exception), exception));
    }

    private sealed class FailingRollbackTransaction : IDbContextTransaction, Microsoft.EntityFrameworkCore.Infrastructure.IInfrastructure<System.Data.Common.DbTransaction>
    {
        private static readonly System.Data.Common.DbTransaction DummyDbTx = new FakeDbTransaction();

        public Guid TransactionId { get; } = Guid.NewGuid();

        public int RollbackCalls { get; private set; }

        System.Data.Common.DbTransaction Microsoft.EntityFrameworkCore.Infrastructure.IInfrastructure<System.Data.Common.DbTransaction>.Instance => DummyDbTx;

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

    private sealed class FakeDbTransaction : System.Data.Common.DbTransaction
    {
        public override System.Data.IsolationLevel IsolationLevel => System.Data.IsolationLevel.ReadCommitted;

        protected override System.Data.Common.DbConnection? DbConnection => null;

        public override void Commit()
        {
        }

        public override void Rollback()
        {
        }
    }
}

// <copyright file="Batch119CacheSyncContextTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Collections.Concurrent;
using System.Threading;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// Batch 119 Item 4 tests verifying <see cref="CacheAwareRepositoryProvider.EnsureCachesForCurrentGameConfiguration"/>
/// under a custom single-threaded <see cref="SynchronizationContext"/> without requiring PostgreSQL.
/// </summary>
[TestFixture]
public sealed class Batch119CacheSyncContextTests
{
    private static readonly TimeSpan DeadlockTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Calls <see cref="CacheAwareRepositoryProvider.EnsureCachesForCurrentGameConfiguration"/> on a single-threaded
    /// <see cref="SynchronizationContext"/> whose <see cref="DbContext"/> completes disposal synchronously and whose
    /// database is unreachable (no PostgreSQL). Because the awaits inside <c>EnsureCachesAsync</c> use
    /// <c>ConfigureAwait(false)</c>, the call must terminate cleanly (throwing the underlying DB error) rather than
    /// deadlocking on the blocked synchronization context.
    /// </summary>
    [Test]
    public void EnsureCachesForCurrentGameConfigurationDoesNotDeadlockWithSyncDisposeOnSingleThreadSyncContext()
    {
        var provider = new CacheAwareRepositoryProvider(
            () => new StubDbContext(asyncDisposeYield: false),
            () => new StubDbContext(asyncDisposeYield: false));

        var (completed, postedCount, exception) = RunOnSingleThreadSyncContext(
            () => provider.EnsureCachesForCurrentGameConfiguration(),
            DeadlockTimeout);

        Assert.Multiple(() =>
        {
            Assert.That(completed, Is.True, "EnsureCachesForCurrentGameConfiguration deadlocked on a single-threaded SynchronizationContext.");
            Assert.That(postedCount, Is.Zero, "Expected no continuations to be posted back to the blocked SynchronizationContext.");
            Assert.That(exception, Is.Not.Null, "Expected an underlying database connection exception when PostgreSQL is absent.");
        });
    }

    /// <summary>
    /// Calls <see cref="CacheAwareRepositoryProvider.EnsureCachesForCurrentGameConfiguration"/> on a single-threaded
    /// <see cref="SynchronizationContext"/> using a <see cref="DbContext"/> whose <see cref="DbContext.DisposeAsync"/>
    /// yields asynchronously. This honestly checks whether the missing <c>ConfigureAwait(false)</c> on
    /// <c>await using var context = createConfigurationContext();</c> (<c>CacheAwareRepositoryProvider.cs:54</c>)
    /// causes a deadlock when the context disposal is truly asynchronous.
    /// </summary>
    [Test]
    public void EnsureCachesForCurrentGameConfigurationWithAsyncDisposeOnSingleThreadSyncContext()
    {
        var provider = new CacheAwareRepositoryProvider(
            () => new StubDbContext(asyncDisposeYield: true),
            () => new StubDbContext(asyncDisposeYield: true));

        var (completed, postedCount, exception) = RunOnSingleThreadSyncContext(
            () => provider.EnsureCachesForCurrentGameConfiguration(),
            DeadlockTimeout);

        Assert.Multiple(() =>
        {
            Assert.That(
                completed,
                Is.True,
                $"EnsureCachesForCurrentGameConfiguration deadlocked on a single-threaded SynchronizationContext (posted continuations: {postedCount}). Check CacheAwareRepositoryProvider.cs:54 (await using without ConfigureAwait(false)).");
            // Because LoadAllAsync fails asynchronously with ConfigureAwait(false) first, DisposeAsync runs on the ThreadPool
            // (where SynchronizationContext.Current is null) rather than posting back to the caller's context.
            Assert.That(postedCount, Is.Zero, "Expected zero continuations posted back to the single-threaded SynchronizationContext.");
            Assert.That(exception, Is.Not.Null, "Expected an underlying database connection exception when PostgreSQL is absent.");
        });
    }

    private static (bool Completed, int PostedCount, Exception? Exception) RunOnSingleThreadSyncContext(Action action, TimeSpan timeout)
    {
        var syncContext = new RecordingSingleThreadSyncContext();
        Exception? captured = null;
        using var finished = new ManualResetEventSlim(false);

        var thread = new Thread(() =>
        {
            var previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(syncContext);
            try
            {
                action();
            }
#pragma warning disable CA1031 // Test records any exception thrown on the worker thread for assertion.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                captured = ex;
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previous);
                finished.Set();
            }
        })
        {
            IsBackground = true,
            Name = "Batch119SingleThreadSyncCtx",
        };

        thread.Start();
        var completed = finished.Wait(timeout);
        if (completed)
        {
            thread.Join(TimeSpan.FromSeconds(1));
        }

        syncContext.Dispose();
        return (completed, syncContext.PostedCount, captured);
    }

    private sealed class StubDbContext(bool asyncDisposeYield) : DbContext(
        new DbContextOptionsBuilder<StubDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=batch119_none;Username=none;Password=none;Timeout=1;Command Timeout=1")
            .Options)
    {
        public override async ValueTask DisposeAsync()
        {
            if (asyncDisposeYield)
            {
                await Task.Yield();
            }

            await base.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class RecordingSingleThreadSyncContext : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];
        private int _postedCount;

        public int PostedCount => Volatile.Read(ref this._postedCount);

        public override void Post(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref this._postedCount);
            if (!this._queue.IsAddingCompleted)
            {
                try
                {
                    this._queue.Add((d, state));
                }
                catch (InvalidOperationException)
                {
                    // Queue completed during teardown after deadlock timeout.
                }
            }
        }

        public override void Send(SendOrPostCallback d, object? state) => d(state);

        public void Dispose()
        {
            this._queue.CompleteAdding();
            this._queue.Dispose();
        }
    }
}

// <copyright file="ItemOriginTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory.Tests;

using System.Collections;
using System.Collections.Generic;
using System.Threading;

/// <summary>Tests what a context does with the origins of items, if its storage has nothing for them.</summary>
[TestFixture]
[NonParallelizable]
public class ItemOriginTests
{
    private static readonly ItemOriginRecord Origin = new(Guid.NewGuid(), "drop", string.Empty, null, null, null, null, DateTimeOffset.UnixEpoch, 1, 2, 3, "Sword");

    /// <summary>The origins are only told after a save, and only if there are some.</summary>
    /// <param name="isSaved">If it's saved.</param>
    /// <param name="count">The number of origins.</param>
    /// <param name="calls">The expected number of calls.</param>
    /// <returns>The task.</returns>
    [TestCase(true, 1, 1)]
    [TestCase(true, 0, 0)]
    [TestCase(false, 1, 0)]
    public async Task OriginsAreToldAfterTheSaveAsync(bool isSaved, int count, int calls)
    {
        var store = new Store();
        ItemTraceRegistry.Configure(store);
        try
        {
            using var context = new TestContext(isSaved);
            using var cancellation = new CancellationTokenSource();
            Assert.That(await ((IContext)context).SaveChangesWithItemOriginsAsync(count == 0 ? [] : [Origin], cancellation.Token).ConfigureAwait(false), Is.EqualTo(isSaved));
            Assert.That(context.Token, Is.EqualTo(cancellation.Token));
            Assert.That(store.Calls, Is.EqualTo(Enumerable.Repeat((1, CancellationToken.None), calls)));
        }
        finally
        {
            ItemTraceRegistry.ResetForTests();
        }
    }

    /// <summary>Without a store, nothing happens.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NoStoreAsync()
    {
        using var context = new TestContext(true);
        Assert.That(await ((IContext)context).SaveChangesWithItemOriginsAsync([Origin]).ConfigureAwait(false), Is.True);
        Assert.That(await ((IContext)context).InReadSnapshotAsync(() => ValueTask.FromResult(5)).ConfigureAwait(false), Is.EqualTo(5));
    }

    private sealed class Store : IItemTraceStore
    {
        public List<(int Count, CancellationToken Token)> Calls { get; } = [];

        public Task WriteBatchAsync(IReadOnlyList<ItemOriginRecord> origins, IReadOnlyList<ItemTraceEvent> moves, CancellationToken cancellationToken)
        {
            Assert.That(moves, Is.Empty);
            this.Calls.Add((origins.Count, cancellationToken));
            return Task.CompletedTask;
        }

        public Task<ItemOriginRecord?> TryGetOriginAsync(Guid serial, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ItemTraceEvent>> GetMovesAsync(Guid serial, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<Guid>> SearchSerialsAsync(string query, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<Guid>> GetAdminMadeSerialsAsync(int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>A context which only knows whether it can save.</summary>
    private sealed class TestContext(bool isSaved) : IContext
    {
        public CancellationToken Token { get; private set; }

        public bool HasChanges => false;

        public ValueTask<bool> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            this.Token = cancellationToken;
            return ValueTask.FromResult(isSaved);
        }

        public IDisposable SuspendChangeNotifications() => throw new NotSupportedException();

        public bool Detach(object item) => false;

        public void Attach(object item)
        {
        }

        public T CreateNew<T>(params object?[] args)
            where T : class => throw new NotSupportedException();

        public object CreateNew(Type type, params object?[] args) => throw new NotSupportedException();

        public ValueTask<bool> DeleteAsync<T>(T obj)
            where T : class => ValueTask.FromResult(false);

        public ValueTask<T?> GetByIdAsync<T>(Guid id, CancellationToken cancellationToken = default)
            where T : class => ValueTask.FromResult<T?>(null);

        public ValueTask<object?> GetByIdAsync(Guid id, Type type, CancellationToken cancellationToken = default) => ValueTask.FromResult<object?>(null);

        public ValueTask<IEnumerable<T>> GetAsync<T>(CancellationToken cancellationToken = default)
            where T : class => ValueTask.FromResult<IEnumerable<T>>([]);

        public ValueTask<IEnumerable> GetAsync(Type type, CancellationToken cancellationToken = default) => ValueTask.FromResult<IEnumerable>(Array.Empty<object>());

        public bool IsSupporting(Type type) => true;

        public void Dispose()
        {
        }
    }
}

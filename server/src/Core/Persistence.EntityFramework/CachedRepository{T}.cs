// <copyright file="CachedRepository{T}.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections.Generic;
using System.Threading;

/// <summary>Keeps all objects of a type. They are loaded with the first request, and only once if several come at the same time.</summary>
/// <typeparam name="T">The type.</typeparam>
/// <param name="contextStack">Knows the context which is used.</param>
/// <param name="loadAll">Loads all objects. If it fails, all who wait for it get the error, and the next request tries it again.</param>
public class CachedRepository<T>(IContextStack contextStack, Func<CancellationToken, ValueTask<IEnumerable<T>>> loadAll) : RepositoryBase<T>(contextStack), ICachedRepository
    where T : class, IIdentifiable
{
    private readonly Lock _lock = new();

    /// <summary>It's never changed but replaced, so that a reader always sees either the state before or after a change.</summary>
    private volatile Cache? _cache;
    private Task<Cache>? _loading;

    /// <inheritdoc />
    public override async ValueTask<T?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
        => (await this.GetCacheAsync(cancellationToken).ConfigureAwait(false)).ById.GetValueOrDefault(id);

    /// <inheritdoc />
    public override async ValueTask<IEnumerable<T>> GetAllAsync(CancellationToken cancellationToken = default)
        => (await this.GetCacheAsync(cancellationToken).ConfigureAwait(false)).All;

    /// <inheritdoc />
    public void Refresh(Guid id, object? item)
    {
        lock (this._lock)
        {
            // A load which runs now may have missed the change. Those who wait for it get its result, but it isn't kept.
            this._loading = null;
            if (this._cache is not { } cache)
            {
                return;
            }

            var all = cache.All.ToList();
            var index = all.FindIndex(x => x.Id == id);
            if (item is null)
            {
                all.RemoveAll(x => x.Id == id);
            }
            else if (index < 0)
            {
                all.Add((T)item);
            }
            else
            {
                all[index] = (T)item;
            }

            this._cache = new(all);
        }
    }

    /// <inheritdoc />
    public void Reset()
    {
        lock (this._lock)
        {
            this._loading = null;
            this._cache = null;
        }
    }

    private async ValueTask<Cache> GetCacheAsync(CancellationToken cancellationToken)
    {
        if (this._cache is { } known)
        {
            return known;
        }

        Task<Cache> loading;
        lock (this._lock)
        {
            if (this._cache is { } loaded)
            {
                return loaded;
            }

            if (this._loading is null)
            {
                var source = new TaskCompletionSource<Cache>(TaskCreationOptions.RunContinuationsAsynchronously);
                this._loading = source.Task;
                _ = Task.Run(() => this.LoadAsync(source), CancellationToken.None);
            }

            loading = this._loading;
        }

        return await loading.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task LoadAsync(TaskCompletionSource<Cache> source)
    {
        Cache? cache = null;
        Exception? error = null;
        try
        {
            cache = new([.. await loadAll(CancellationToken.None).ConfigureAwait(false)]);
        }
        catch (Exception ex)
        {
            error = ex;
        }

        lock (this._lock)
        {
            if (this._loading == source.Task)
            {
                this._cache = cache;
                this._loading = null;
            }
        }

        if (cache is not null)
        {
            source.SetResult(cache);
        }
        else
        {
            source.SetException(error!);
        }
    }

    private sealed class Cache(IReadOnlyList<T> all)
    {
        public IReadOnlyList<T> All { get; } = all;

        public Dictionary<Guid, T> ById { get; } = all.ToDictionary(x => x.Id);
    }
}

// <copyright file="CacheAwareRepositoryProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections;
using System.Collections.Generic;
using System.Threading;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

/// <summary>Keeps the configuration in the memory. It's loaded once, and changed objects get their new values in it (section 4.2 of the persistence-ef spec).</summary>
/// <param name="createContext">Creates the context for the repositories when none is used.</param>
/// <param name="createConfigurationContext">Creates the context which loads the configuration.</param>
/// <remarks>
/// Only the types which nobody else owns than the configuration itself have a cache of their own. An object of the memory stays the same one
/// when it changes, so that everything which refers to it sees the new values at once.
/// </remarks>
public class CacheAwareRepositoryProvider(Func<DbContext> createContext, Func<DbContext> createConfigurationContext) : NonCachingRepositoryProvider(createContext), ICacheAwareRepositoryProvider
{
    private static readonly Dictionary<Type, INavigation> Lists = FindLists();

    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly ConfigurationIdReferenceResolver _resolver = new();
    private readonly Dictionary<Type, ICachedRepository> _caches = [];
    private volatile GameConfiguration? _loadedConfiguration;

    /// <summary>Gets the configuration, if it was loaded.</summary>
    public GameConfiguration? LoadedGameConfiguration => this._loadedConfiguration;

    /// <inheritdoc />
#pragma warning disable VSTHRD002 // The contract has no task here.
    public void EnsureCachesForCurrentGameConfiguration() => this.EnsureCachesAsync().AsTask().GetAwaiter().GetResult();
#pragma warning restore VSTHRD002

    /// <summary>Loads the configuration, if it isn't in the memory yet.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public async ValueTask EnsureCachesAsync(CancellationToken cancellationToken = default)
    {
        if (this._loadedConfiguration is not null)
        {
            return;
        }

        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this._loadedConfiguration is null)
            {
                await using var context = createConfigurationContext();
                var configurations = await GameConfigurationRepository.LoadAllAsync(context, this.ConfigurationLoader, cancellationToken).ConfigureAwait(false);
                if (configurations.Count > 0 && configurations[0] is { } configuration)
                {
                    this._resolver.AddConfiguration(configuration);
                    this._loadedConfiguration = configuration;
                }
            }
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <inheritdoc />
    public void ResetCache()
    {
        this._lock.Wait();
        this._loadedConfiguration = null;
        this._resolver.Clear();
        this._lock.Release();

        // A cache which loads at this moment has still got the former objects, so that it has to come after the configuration.
        foreach (var cache in this._caches.Values)
        {
            cache.Reset();
        }
    }

    /// <inheritdoc />
    public async ValueTask UpdateCachedInstanceAsync(object changedInstance)
    {
        await this.EnsureCachesAsync().ConfigureAwait(false);
        if (this.FindShared(changedInstance.GetId()) is not null)
        {
            this.ChangeEntry(changedInstance.GetType(), changedInstance.GetId(), changedInstance, null);
        }
    }

    /// <summary>Gives an object its new values or adds it, if the configuration was loaded. A reader never misses it meanwhile.</summary>
    /// <param name="type">The type.</param>
    /// <param name="id">The identifier.</param>
    /// <param name="item">The stored object. The memory gets a copy, because the object belongs to the context which has changed it.</param>
    public void RefreshCacheEntryForType(Type type, Guid id, object item) => this.ChangeEntry(type, id, item, null);

    /// <summary>Removes an object, if the configuration was loaded.</summary>
    /// <param name="type">The type.</param>
    /// <param name="id">The identifier.</param>
    public void RemoveCacheEntryForType(Type type, Guid id) => this.ChangeEntry(type, id, null, null);

    /// <summary>Adds, changes or removes an object, also in the list of the object to which it belongs.</summary>
    /// <param name="type">The type.</param>
    /// <param name="id">The identifier.</param>
    /// <param name="item">The stored object, or <c>null</c> to remove it.</param>
    /// <param name="parent">The stored object which has it in a list, if it's known.</param>
    /// <param name="list">The list.</param>
    internal void ChangePart(Type type, Guid id, object? item, object? parent, INavigationBase? list)
        => this.ChangeEntry(type, id, item, parent is not null && list is not null ? (parent.GetId(), list) : null);

    /// <inheritdoc />
    /// <remarks>A context with all tables loads everything itself. The others lack the definitions, or get the ones of the memory on purpose.</remarks>
    internal override async ValueTask<Func<Guid, object?>> GetSharedObjectsAsync(EntityFrameworkContextBase? context, CancellationToken cancellationToken)
    {
        if (context is not null and not CachingEntityFrameworkContext && (context.Context.GetType() == typeof(EntityDataContext) || context.Context is ConfigurationContext))
        {
            return await base.GetSharedObjectsAsync(context, cancellationToken).ConfigureAwait(false);
        }

        await this.EnsureCachesAsync(cancellationToken).ConfigureAwait(false);
        return context is null or CachingEntityFrameworkContext
            ? this.FindShared
            : id => this.FindShared(id) is { } item && context.Context.Model.FindEntityType(item.GetType()) is null ? item : null;
    }

    /// <inheritdoc />
    protected override IRepository CreateRepository(Type type)
    {
        var database = base.CreateRepository(type);
        if (type != typeof(GameConfiguration) && !Lists.ContainsKey(type))
        {
            return database;
        }

        return (IRepository)typeof(CacheAwareRepositoryProvider).GetMethod(nameof(this.CreateCachedRepository), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .MakeGenericMethod(type).Invoke(this, [database])!;
    }

    private static Dictionary<Type, INavigation> FindLists()
    {
        var parts = EntityDataContext.CompleteModel.GetEntityTypes().SelectMany(x => x.GetNavigations()).Where(AggregateParts.IsPart).ToLookup(x => x.TargetEntityType.ClrType);
        return parts.Where(x => x.Count() == 1 && x.Single() is { IsCollection: true } list && list.DeclaringEntityType.ClrType == typeof(GameConfiguration)).ToDictionary(x => x.Key, x => x.Single());
    }

    private static IList GetList(GameConfiguration configuration, Type type) => (IList)Lists[type].PropertyInfo!.GetValue(configuration)!;

    private static void Replace(IList list, Guid id, object? item)
    {
        var index = list.Cast<object>().ToList().FindIndex(x => x.GetId() == id);
        if (index < 0)
        {
            if (item is not null)
            {
                list.Add(item);
            }
        }
        else if (item is null)
        {
            list.RemoveAt(index);
        }
        else
        {
            // It's there already.
        }
    }

    private object? FindShared(Guid id) => this._resolver.Find(id);

    private ConfigurationTypeRepository<T> CreateCachedRepository<T>(IRepository<T> database)
        where T : class, IIdentifiable
    {
        var cached = new CachedRepository<T>(this.ContextStack, this.GetLoadedAsync<T>);
        this._caches[typeof(T)] = cached;
        return new(this.ContextStack, cached, database, () => this._loadedConfiguration is not null);
    }

    private async ValueTask<IEnumerable<T>> GetLoadedAsync<T>(CancellationToken cancellationToken)
        where T : class, IIdentifiable
    {
        await this.EnsureCachesAsync(cancellationToken).ConfigureAwait(false);
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return this._loadedConfiguration switch
            {
                null => [],
                T configuration => [configuration],
                { } configuration => [.. GetList(configuration, typeof(T)).Cast<T>()],
            };
        }
        finally
        {
            this._lock.Release();
        }
    }

    private void ChangeEntry(Type type, Guid id, object? item, (Guid Id, INavigationBase List)? parent)
    {
        var stored = typeof(CacheAwareRepositoryProvider).Assembly.GetPersistentTypeOf(type) ?? type;
        object? copy = null;
        this._lock.Wait();
        try
        {
            if (this._loadedConfiguration is not { } configuration || (item is GameConfiguration && configuration.Id != id))
            {
                return;
            }

            if (item is not null)
            {
                var copier = new ConfigurationCopier(this.FindShared);
                copy = copier.Copy(item);
                foreach (var (key, value) in copier.Copies)
                {
                    this._resolver.Replace(key, value);
                }
            }
            else
            {
                this._resolver.Replace(id, null);
            }

            if (Lists.ContainsKey(stored))
            {
                Replace(GetList(configuration, stored), id, copy);
            }
            else if (parent is { } owner && this.FindShared(owner.Id) is { } cachedOwner && owner.List.PropertyInfo!.GetValue(cachedOwner) is IList list)
            {
                Replace(list, id, copy);
            }
            else
            {
                // Nothing has it in a list.
            }
        }
        finally
        {
            this._lock.Release();
        }

        if (this._caches.TryGetValue(stored, out var cache))
        {
            cache.Refresh(id, copy);
        }
    }
}

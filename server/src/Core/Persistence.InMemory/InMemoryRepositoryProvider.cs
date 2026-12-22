// <copyright file="InMemoryRepositoryProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory;

using System.Collections.Concurrent;
using System.Threading;

/// <summary>Provides the repositories in memory. Each one is made when it is needed for the first time.</summary>
public class InMemoryRepositoryProvider : BaseRepositoryProvider
{
    private readonly ConcurrentDictionary<Type, IMemoryRepository> _memoryRepositories = [];
    private readonly Lock _creationLock = new();

    /// <summary>Gets the lock for operations of accounts, which have to follow each other in all contexts.</summary>
    internal SemaphoreSlim AccountLock { get; } = new(1, 1);

    /// <summary>Gets the repositories which are in use.</summary>
    internal IEnumerable<IMemoryRepository> MemoryRepositories => this._memoryRepositories.Values;

    /// <inheritdoc />
    public override IRepository? GetRepository(Type objectType)
    {
        if (base.GetRepository(objectType) is { } registered)
        {
            return registered;
        }

        if (typeof(BasicModel.Account).Assembly.GetPersistentTypeOf(objectType) is not { } storedType)
        {
            return null;
        }

        if (this._memoryRepositories.TryGetValue(storedType, out var repository))
        {
            return repository;
        }

        lock (this._creationLock)
        {
            return this._memoryRepositories.GetOrAdd(
                storedType,
                static type => (IMemoryRepository)Activator.CreateInstance(typeof(MemoryRepository<>).MakeGenericType(type))!);
        }
    }

    /// <inheritdoc />
    public override IRepository<T>? GetRepository<T>()
        => this.GetRepository(typeof(T)) switch
        {
            null => null,
            IMemoryRepository repository => new InMemoryRepositoryAdapter<T>(repository),
            var other => new RepositoryAdapter<T>(other),
        };

    /// <inheritdoc />
    protected override void Initialize()
    {
    }
}

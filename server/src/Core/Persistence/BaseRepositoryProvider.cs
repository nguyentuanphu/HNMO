// <copyright file="BaseRepositoryProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;

/// <summary>The base of a provider whose repositories are registered with the first request.</summary>
public abstract class BaseRepositoryProvider : IRepositoryProvider
{
    private readonly Dictionary<Type, IRepository> _repositories = [];
    private readonly Dictionary<Type, IRepository> _repositoriesOfModel = [];
    private readonly Lock _lock = new();
    private volatile bool _isInitialized;

    /// <inheritdoc />
    public virtual IRepository? GetRepository(Type objectType)
    {
        this.EnsureInitialized();
        return GetTypesOfSameName(objectType).Select(this._repositories.GetValueOrDefault).FirstOrDefault(x => x is not null)
               ?? this._repositoriesOfModel.GetValueOrDefault(objectType);
    }

    /// <inheritdoc />
    public virtual IRepository<T>? GetRepository<T>()
        where T : class
        => this.GetRepository(typeof(T)) is { } repository ? new RepositoryAdapter<T>(repository) : null;

    /// <inheritdoc />
    public virtual TRepository? GetRepository<T, TRepository>()
        where T : class
        where TRepository : class
        => this.GetRepository(typeof(T)) switch
        {
            null => null,
            TRepository repository => repository,
            _ => throw new RepositoryNotFoundException(typeof(T), typeof(TRepository)),
        };

    /// <summary>Registers all repositories. It is called once and must not ask this provider for a repository.</summary>
    protected abstract void Initialize();

    /// <summary>Registers a repository. It is meant for <see cref="Initialize"/> only, because it doesn't lock.</summary>
    /// <param name="type">The type of its objects. A type of the model with the same name gives this repository, too, if it has no own one.</param>
    /// <param name="repository">The repository.</param>
    /// <remarks>Unconfirmed: the name of the method, and that the first one counts if several stored types belong to the same type of the model.</remarks>
    protected void RegisterRepository(Type type, IRepository repository)
    {
        this._repositories[type] = repository;
        foreach (var modelType in GetTypesOfSameName(type).Skip(1))
        {
            this._repositoriesOfModel.TryAdd(modelType, repository);
        }
    }

    /// <summary>Gets a type and the types below it, as long as they have the same name.</summary>
    private static IEnumerable<Type> GetTypesOfSameName(Type type)
    {
        for (var current = type; ; current = current.BaseType)
        {
            yield return current;
            if (current.BaseType is null || current.BaseType.Name != current.Name)
            {
                yield break;
            }
        }
    }

    private void EnsureInitialized()
    {
        if (this._isInitialized)
        {
            return;
        }

        lock (this._lock)
        {
            if (!this._isInitialized)
            {
                this.Initialize();
                this._isInitialized = true;
            }
        }
    }
}

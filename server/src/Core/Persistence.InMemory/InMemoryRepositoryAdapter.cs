// <copyright file="InMemoryRepositoryAdapter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory;

/// <summary>Gives a repository in memory the type of the data model.</summary>
/// <typeparam name="T">The type of the data model.</typeparam>
/// <param name="repository">The repository.</param>
public class InMemoryRepositoryAdapter<T>(IMemoryRepository repository) : RepositoryAdapter<T>(repository), IMemoryRepository
    where T : class
{
    private readonly IMemoryRepository _repository = repository;

    /// <inheritdoc />
    public void Add(Guid key, object obj) => this._repository.Add(key, obj);

    /// <inheritdoc />
    public void Remove(Guid key) => this._repository.Remove(key);

    /// <inheritdoc />
    public void OnSaveChanges() => this._repository.OnSaveChanges();
}

// <copyright file="RepositoryAdapter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections;
using System.Threading;

/// <summary>Gives a repository the methods of a certain type.</summary>
/// <typeparam name="T">The type.</typeparam>
/// <param name="repository">The repository.</param>
public class RepositoryAdapter<T>(IRepository repository) : IRepository<T>
    where T : class
{
    /// <inheritdoc />
    public async ValueTask<T?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
        => (T?)await repository.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<IEnumerable<T>> GetAllAsync(CancellationToken cancellationToken = default)
        => (await repository.GetAllAsync(cancellationToken).ConfigureAwait(false)).Cast<T>();

    /// <inheritdoc />
    public ValueTask<bool> DeleteAsync(object obj) => repository.DeleteAsync(obj);

    /// <inheritdoc />
    public ValueTask<bool> DeleteAsync(Guid id) => repository.DeleteAsync(id);

    /// <inheritdoc />
    ValueTask<object?> IRepository.GetByIdAsync(Guid id, CancellationToken cancellationToken) => repository.GetByIdAsync(id, cancellationToken);

    /// <inheritdoc />
    ValueTask<IEnumerable> IRepository.GetAllAsync(CancellationToken cancellationToken) => repository.GetAllAsync(cancellationToken);
}

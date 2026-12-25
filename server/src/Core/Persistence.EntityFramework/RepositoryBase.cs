// <copyright file="RepositoryBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections;
using System.Collections.Generic;
using System.Threading;

/// <summary>The base of the repositories. They load into the context which is used, and delete with it.</summary>
/// <typeparam name="T">The stored type.</typeparam>
/// <param name="contextStack">Knows the context which is used.</param>
public abstract class RepositoryBase<T>(IContextStack contextStack) : IRepository<T>
    where T : class
{
    /// <summary>Gets the context which is used, if it's one of the database.</summary>
    protected EntityFrameworkContextBase? CurrentContext => contextStack.GetCurrentContext() as EntityFrameworkContextBase;

    /// <inheritdoc />
    public abstract ValueTask<T?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <inheritdoc />
    public abstract ValueTask<IEnumerable<T>> GetAllAsync(CancellationToken cancellationToken = default);

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">No context is used, so that the change couldn't be saved.</exception>
    public ValueTask<bool> DeleteAsync(object obj)
        => (this.CurrentContext ?? throw new InvalidOperationException("Without a context nothing can be deleted.")).DeleteAsync(obj);

    /// <inheritdoc />
    public async ValueTask<bool> DeleteAsync(Guid id) => await this.GetByIdAsync(id).ConfigureAwait(false) is { } item && await this.DeleteAsync(item).ConfigureAwait(false);

    /// <inheritdoc />
    async ValueTask<object?> IRepository.GetByIdAsync(Guid id, CancellationToken cancellationToken) => await this.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    async ValueTask<IEnumerable> IRepository.GetAllAsync(CancellationToken cancellationToken) => await this.GetAllAsync(cancellationToken).ConfigureAwait(false);
}

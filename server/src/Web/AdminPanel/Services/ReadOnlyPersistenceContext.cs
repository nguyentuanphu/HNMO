// <copyright file="ReadOnlyPersistenceContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Collections;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Read-only wrapper around an <see cref="IContext"/> cascaded into edit pages when the caller cannot write.
/// Allows lookup reads while refusing every mutation, creation, deletion, and save call.
/// </summary>
/// <param name="inner">The underlying persistence context (owned and disposed by the page).</param>
internal sealed class ReadOnlyPersistenceContext(IContext inner) : IContext
{
    private readonly IContext _inner = inner ?? throw new ArgumentNullException(nameof(inner));

    /// <inheritdoc />
    public bool HasChanges => false;

    /// <inheritdoc />
    public IReadOnlyList<PendingEntityChange> GetPendingChanges() => [];

    /// <inheritdoc />
    public ValueTask<bool> SaveChangesAsync(CancellationToken cancellationToken = default)
        => throw CreateReadOnlyException();

    /// <inheritdoc />
    public ValueTask<bool> SaveChangesWithItemOriginsAsync(IReadOnlyList<ItemOriginRecord> origins, CancellationToken cancellationToken = default)
        => throw CreateReadOnlyException();

    /// <inheritdoc />
    public IDisposable SuspendChangeNotifications() => this._inner.SuspendChangeNotifications();

    /// <inheritdoc />
    public ValueTask<TResult> InReadSnapshotAsync<TResult>(Func<ValueTask<TResult>> action, CancellationToken cancellationToken = default)
        => this._inner.InReadSnapshotAsync(action, cancellationToken);

    /// <inheritdoc />
    public bool Detach(object item) => throw CreateReadOnlyException();

    /// <inheritdoc />
    public void Attach(object item) => throw CreateReadOnlyException();

    /// <inheritdoc />
    public void RestoreDeleted(object item) => throw CreateReadOnlyException();

    /// <inheritdoc />
    public void AttachWithoutParent(object item) => throw CreateReadOnlyException();

    /// <inheritdoc />
    public T CreateNew<T>(params object?[] args)
        where T : class
        => throw CreateReadOnlyException();

    /// <inheritdoc />
    public object CreateNew(Type type, params object?[] args)
        => throw CreateReadOnlyException();

    /// <inheritdoc />
    public object CreateNewWithId(Type type, Guid id)
        => throw CreateReadOnlyException();

    /// <inheritdoc />
    public ValueTask<bool> DeleteAsync<T>(T obj)
        where T : class
        => throw CreateReadOnlyException();

    /// <inheritdoc />
    public Task<T?> GetByIdAsync<T>(Guid id, CancellationToken cancellationToken = default)
        where T : class
        => this._inner.GetByIdAsync<T>(id, cancellationToken);

    /// <inheritdoc />
    public Task<object?> GetByIdAsync(Guid id, Type type, CancellationToken cancellationToken = default)
        => this._inner.GetByIdAsync(id, type, cancellationToken);

    /// <inheritdoc />
    public ValueTask<IEnumerable<T>> GetAsync<T>(CancellationToken cancellationToken = default)
        where T : class
        => this._inner.GetAsync<T>(cancellationToken);

    /// <inheritdoc />
    public ValueTask<IEnumerable> GetAsync(Type type, CancellationToken cancellationToken = default)
        => this._inner.GetAsync(type, cancellationToken);

    /// <inheritdoc />
    public bool IsSupporting(Type type) => this._inner.IsSupporting(type);

    /// <inheritdoc />
    public void Dispose()
    {
        // The owning page disposes the wrapped context.
    }

    private static UnauthorizedAccessException CreateReadOnlyException()
        => new("This editor context is read-only.");
}

// <copyright file="IContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections;
using System.Threading;

/// <summary>A context in which objects are created, loaded, changed and saved.</summary>
/// <remarks>
/// Unconfirmed: the types of the parameters and results. The spec has only the names, the vectors show some calls.
/// </remarks>
public interface IContext : IDisposable
{
    /// <summary>Gets a value indicating whether there are changes which aren't saved.</summary>
    bool HasChanges { get; }

    /// <summary>Gets a value indicating whether the most recent save sent a coin delta or grant mark commit whose outcome is indeterminate.</summary>
    bool HasIndeterminateCoinCommit => false;

    /// <summary>Gets a value indicating whether the most recent save failed before any commit was sent to the database.</summary>
    bool LastSaveFailedBeforeCommit => false;

    /// <summary>Saves the changes.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if they were saved.</returns>
    ValueTask<bool> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Saves the changes of this context and <paramref name="other"/> together in one atomic transaction.</summary>
    /// <param name="other">The partner context to save atomically with this context.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if both contexts were committed atomically; <c>false</c>, if rolled back with nothing saved.</returns>
    /// <exception cref="NotSupportedException">Thrown when the context does not support atomic cross-context saves.</exception>
    ValueTask<bool> SavePairAtomicallyAsync(IContext other, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Atomic two-context saves are not supported by this persistence context.");

    /// <summary>Saves the changes together with the origins of new items.</summary>
    /// <param name="origins">The origins.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if the changes were saved.</returns>
    async ValueTask<bool> SaveChangesWithItemOriginsAsync(IReadOnlyList<ItemOriginRecord> origins, CancellationToken cancellationToken = default)
    {
        if (!await this.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        if (origins.Count > 0)
        {
            await ItemTraceRegistry.RecordOriginsAsync(origins, CancellationToken.None).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Reads several times without changes of others in between, if the storage can do that.</summary>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="action">Reads.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    async ValueTask<TResult> InReadSnapshotAsync<TResult>(Func<ValueTask<TResult>> action, CancellationToken cancellationToken = default) => await action().ConfigureAwait(false);

    /// <summary>Stops the notifications about changes until the result is disposed.</summary>
    /// <returns>The object which ends the pause.</returns>
    IDisposable SuspendChangeNotifications();

    /// <summary>Takes an object out of the context.</summary>
    /// <param name="item">The object.</param>
    /// <returns>Unconfirmed: <c>true</c>, if the object had unsaved changes. The contexts in memory always give <c>false</c>.</returns>
    bool Detach(object item);

    /// <summary>Brings an object into the context.</summary>
    /// <param name="item">The object.</param>
    void Attach(object item);

    /// <summary>Takes back that an object was deleted.</summary>
    /// <param name="item">The object.</param>
    /// <remarks>Unconfirmed: that the default does nothing.</remarks>
    void RestoreDeleted(object item)
    {
    }

    /// <summary>Brings an object into the context, but not the one to which it belongs.</summary>
    /// <param name="item">The object.</param>
    /// <remarks>Unconfirmed: that the default is the same as <see cref="Attach"/>.</remarks>
    void AttachWithoutParent(object item) => this.Attach(item);

    /// <summary>Creates an object.</summary>
    /// <typeparam name="T">The type of the data model.</typeparam>
    /// <param name="args">The arguments of the constructor.</param>
    /// <returns>The object.</returns>
    T CreateNew<T>(params object?[] args)
        where T : class;

    /// <summary>Creates an object.</summary>
    /// <param name="type">The type of the data model.</param>
    /// <param name="args">The arguments of the constructor.</param>
    /// <returns>The object.</returns>
    object CreateNew(Type type, params object?[] args);

    /// <summary>Creates an object with a given identifier.</summary>
    /// <param name="type">The type of the data model.</param>
    /// <param name="id">The identifier.</param>
    /// <returns>The object.</returns>
    /// <remarks>Unconfirmed: what the default does. It refuses, because a context may take the identifier over at the creation.</remarks>
    object CreateNewWithId(Type type, Guid id) => throw new NotSupportedException();

    /// <summary>Deletes an object.</summary>
    /// <typeparam name="T">The type of the data model.</typeparam>
    /// <param name="obj">The object.</param>
    /// <returns><c>true</c>, if it was deleted.</returns>
    ValueTask<bool> DeleteAsync<T>(T obj)
        where T : class;

    /// <summary>Gets an object.</summary>
    /// <typeparam name="T">The type of the data model.</typeparam>
    /// <param name="id">The identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The object, if there is one.</returns>
    ValueTask<T?> GetByIdAsync<T>(Guid id, CancellationToken cancellationToken = default)
        where T : class;

    /// <summary>Gets an object.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="type">The type of the data model.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The object, if there is one.</returns>
    ValueTask<object?> GetByIdAsync(Guid id, Type type, CancellationToken cancellationToken = default);

    /// <summary>Gets all objects of a type.</summary>
    /// <typeparam name="T">The type of the data model.</typeparam>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The objects.</returns>
    ValueTask<IEnumerable<T>> GetAsync<T>(CancellationToken cancellationToken = default)
        where T : class;

    /// <summary>Gets all objects of a type.</summary>
    /// <param name="type">The type of the data model.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The objects.</returns>
    ValueTask<IEnumerable> GetAsync(Type type, CancellationToken cancellationToken = default);

    /// <summary>Determines whether the context can work with a type.</summary>
    /// <param name="type">The type of the data model.</param>
    /// <returns><c>true</c>, if it can.</returns>
    bool IsSupporting(Type type);
}

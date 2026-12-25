// <copyright file="IContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections;
using System.Threading;

/// <summary>
/// The context for repository actions.
/// </summary>
public interface IContext : IDisposable
{
    /// <summary>
    /// Gets a value indicating whether this instance has changes.
    /// </summary>
    bool HasChanges { get; }

    /// <summary>
    /// Gets a snapshot of pending tracked entity changes before saving.
    /// </summary>
    /// <returns>The pending changes; empty when change tracking is not supported by the provider.</returns>
    IReadOnlyList<PendingEntityChange> GetPendingChanges() => [];

    /// <summary>
    /// Saves the changes of the context.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    ///   <c>True</c>, if the saving was successful; <c>false</c>, otherwise.
    /// </returns>
    ValueTask<bool> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the changes of the context together with <paramref name="origins"/> in one database transaction when
    /// supported; otherwise saves first and records origins without propagating post-save cancellation.
    /// </summary>
    /// <param name="origins">The item origins produced by this save.</param>
    /// <param name="cancellationToken">The cancellation token (honored before commit only).</param>
    /// <returns><c>true</c>, if the saving was successful; <c>false</c>, otherwise.</returns>
    async ValueTask<bool> SaveChangesWithItemOriginsAsync(IReadOnlyList<HNMO.Interfaces.ItemOriginRecord> origins, CancellationToken cancellationToken = default)
    {
        if (!await this.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        if (origins.Count > 0)
        {
            await HNMO.Interfaces.ItemTraceRegistry.RecordOriginsAsync(origins, CancellationToken.None).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    /// Suspends the change notifications.
    /// The notifications are re-enabled when the returned disposable is disposed,
    /// but the notifications are not triggered for the changes which happened during the suspension.
    /// </summary>
    /// <returns>A disposable, which must be disposed to re-enable notifications.</returns>
    IDisposable SuspendChangeNotifications();

    /// <summary>
    /// Executes <paramref name="action"/> within a repeatable-read snapshot transaction when supported by the store.
    /// </summary>
    /// <typeparam name="TResult">The result type.</typeparam>
    /// <param name="action">The read operation to execute.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result of <paramref name="action"/>.</returns>
    async ValueTask<TResult> InReadSnapshotAsync<TResult>(Func<ValueTask<TResult>> action, CancellationToken cancellationToken = default)
        => await action().ConfigureAwait(false);

    /// <summary>
    /// Detaches the specified item from the context, if required.
    /// All reachable navigation properties are recursively detached from the context, too.
    /// </summary>
    /// <param name="item">The item which should be detached.</param>
    /// <returns><c>true</c>, if the object was persisted.</returns>
    /// <remarks>
    /// When calling this method, be sure to clear a back reference property before. Otherwise, you might detach more than you intended.
    /// </remarks>
    bool Detach(object item);

    /// <summary>
    /// Attaches the specified item to the context in an unmodified state.
    /// All reachable navigations are recursively attached to the context, too.
    /// </summary>
    /// <param name="item">The item which should be attached.</param>
    /// <remarks>
    /// When calling this method, be sure to clear a previous back reference property before. Otherwise, you might attach more than you intended.
    /// </remarks>
    void Attach(object item);

    /// <summary>
    /// Takes back the deletion of <paramref name="item"/> (<see cref="DeleteAsync{T}"/>) before it was saved: the same object with the
    /// same identity is tracked again as it was (an unsaved new item as new, a stored one as unchanged), so a later save neither
    /// deletes nor inserts a second row. Used when a change which deleted an item is taken back.
    /// </summary>
    /// <param name="item">The item whose deletion is taken back.</param>
    void RestoreDeleted(object item) => this.Attach(item);

    /// <summary>
    /// Attaches an item and its aggregate members without traversing its parent storage.
    /// This prevents an incoming trade item from recursively attaching unrelated inventory items
    /// which might already be tracked by the receiving player's context.
    /// </summary>
    /// <param name="item">The incoming item.</param>
    /// <remarks>Persistence providers without change-tracking graphs may use the regular attachment.</remarks>
    void AttachWithoutParent(object item) => this.Attach(item);

    /// <summary>
    /// Takes over the tracking of an item and its aggregate members from the context which tracked it until now, with
    /// their states. The previous context doesn't track them anymore afterwards.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="previousContext">The context which tracked the item until now.</param>
    /// <remarks>
    /// Unlike <see cref="Detach"/> followed by <see cref="Attach"/>, an item which was never saved stays a new one, and
    /// changes which weren't saved yet stay pending. Like <see cref="AttachWithoutParent"/>, it doesn't traverse the
    /// parent storage of the item.
    /// </remarks>
    void TakeOver(object item, IContext previousContext)
    {
        previousContext.Detach(item);
        this.AttachWithoutParent(item);
    }

    /// <summary>
    /// Creates a new instance of <typeparamref name="T" />.
    /// Attention: This operation needs a currently used context in the current thread!.
    /// </summary>
    /// <typeparam name="T">The type which should get created.</typeparam>
    /// <param name="args">The arguments.</param>
    /// <returns>
    /// A new instance of <typeparamref name="T" />.
    /// </returns>
    T CreateNew<T>(params object?[] args)
        where T : class;

    /// <summary>
    /// Creates a new instance of the given type.
    /// Attention: This operation needs a currently used context in the current thread!.
    /// </summary>
    /// <param name="type">The type which should get created.</param>
    /// <param name="args">The arguments.</param>
    /// <returns>
    /// A new instance of <paramref name="type" />.
    /// </returns>
    object CreateNew(Type type, params object?[] args);

    /// <summary>Creates a new configuration object with a known identity when restoring an audited deletion.</summary>
    /// <param name="type">The configuration model type.</param>
    /// <param name="id">The original nonempty persistent identity.</param>
    /// <returns>The new object, registered as newly created in this context.</returns>
    object CreateNewWithId(Type type, Guid id) => throw new NotSupportedException("Restoring configuration identities is not supported by this provider.");

    /// <summary>
    /// Deletes the specified object.
    /// </summary>
    /// <typeparam name="T">The type of the object.</typeparam>
    /// <param name="obj">The object.</param>
    /// <returns><c>True</c>, if successful; Otherwise, false.</returns>
    ValueTask<bool> DeleteAsync<T>(T obj)
        where T : class;

    /// <summary>
    /// Gets the object of the specified type by its identifier.
    /// </summary>
    /// <typeparam name="T">The type of the requested object.</typeparam>
    /// <param name="id">The identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The object of the specified type by its identifier.
    /// </returns>
    Task<T?> GetByIdAsync<T>(Guid id, CancellationToken cancellationToken = default)
        where T : class;

    /// <summary>
    /// Gets the object of the specified type by its identifier.
    /// </summary>
    /// <param name="id">The identifier.</param>
    /// <param name="type">The type of the requested object.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The object of the specified type by its identifier.
    /// </returns>
    Task<object?> GetByIdAsync(Guid id, Type type, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets all objects of the specified type. Use with caution!.
    /// </summary>
    /// <typeparam name="T">The type of the requested objects.</typeparam>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// All objects of the specified type.
    /// </returns>
    ValueTask<IEnumerable<T>> GetAsync<T>(CancellationToken cancellationToken = default)
        where T : class;

    /// <summary>
    /// Gets all objects of the specified type. Use with caution!.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// All objects of the specified type.
    /// </returns>
    ValueTask<IEnumerable> GetAsync(Type type, CancellationToken cancellationToken = default);

    /// <summary>
    /// Determines whether the specified type is supported by this instance.
    /// This is usually the case for a type of the object tree of the owner.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>
    ///   <c>true</c> if the specified type is supported; otherwise, <c>false</c>.
    /// </returns>
    bool IsSupporting(Type type);
}
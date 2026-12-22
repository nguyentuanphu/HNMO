// <copyright file="IDataSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections;
using System.Threading;

/// <summary>Holds an object with all objects which belong to it, and the context which loaded them.</summary>
/// <remarks>
/// Unconfirmed: the parameters and results, and what they are when nothing is loaded. The spec has only the names.
/// When another owner is loaded, or can't be found, the changes of the one before which aren't saved are lost. The spec doesn't mention this case.
/// </remarks>
public interface IDataSource : IDisposable
{
    /// <summary>Gets the owner. It is loaded if it isn't there yet.</summary>
    /// <param name="ownerId">The identifier of the owner. The empty one takes the owner who is there, or else the first one.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The owner.</returns>
    /// <exception cref="OwnerNotFoundException">There is no such owner.</exception>
    ValueTask<object> GetOwnerAsync(Guid ownerId = default, CancellationToken cancellationToken = default);

    /// <summary>Gets the context of the owner. The first owner is loaded if there is none yet.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The context.</returns>
    ValueTask<IContext> GetContextAsync(CancellationToken cancellationToken = default);

    /// <summary>Determines whether the loaded context supports a type.</summary>
    /// <param name="type">The type.</param>
    /// <returns><c>true</c>, if it does. <c>false</c>, if nothing is loaded.</returns>
    bool IsSupporting(Type type);

    /// <summary>Gets all objects of a type which belong to the owner.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The objects. There are none if nothing is loaded.</returns>
    IEnumerable GetAll(Type type);

    /// <summary>Gets all objects of a type which belong to the owner.</summary>
    /// <typeparam name="T">The type.</typeparam>
    /// <returns>The objects. There are none if nothing is loaded.</returns>
    IEnumerable<T> GetAll<T>();

    /// <summary>Gets an object which belongs to the owner.</summary>
    /// <param name="id">The identifier.</param>
    /// <returns>The object, if there is one.</returns>
    object? Get(Guid id);

    /// <summary>Forgets the owner if the context has changes.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    ValueTask DiscardChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Forgets the owner.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    ValueTask ForceDiscardChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Forgets the owner as soon as the context has no changes.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    ValueTask InvalidateAsync(CancellationToken cancellationToken = default);
}

/// <summary>Holds an object with all objects which belong to it, and the context which loaded them.</summary>
/// <typeparam name="TOwner">The type of the owner.</typeparam>
public interface IDataSource<TOwner> : IDataSource
    where TOwner : class
{
    /// <summary>Gets the owner. It is loaded if it isn't there yet.</summary>
    /// <param name="ownerId">The identifier of the owner. The empty one takes the owner who is there, or else the first one.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The owner.</returns>
    /// <exception cref="OwnerNotFoundException">There is no such owner.</exception>
    new ValueTask<TOwner> GetOwnerAsync(Guid ownerId = default, CancellationToken cancellationToken = default);
}

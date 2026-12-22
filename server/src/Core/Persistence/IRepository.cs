// <copyright file="IRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections;
using System.Threading;

/// <summary>Gives and deletes stored objects of one type.</summary>
/// <remarks>Unconfirmed: the types and the cancellation tokens of these methods. The spec has only their names.</remarks>
public interface IRepository
{
    /// <summary>Gets an object.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The object, if it exists.</returns>
    ValueTask<object?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Deletes an object.</summary>
    /// <param name="obj">The object.</param>
    /// <returns><c>true</c>, if it was deleted.</returns>
    ValueTask<bool> DeleteAsync(object obj);

    /// <summary>Deletes an object.</summary>
    /// <param name="id">The identifier.</param>
    /// <returns><c>true</c>, if it was deleted.</returns>
    ValueTask<bool> DeleteAsync(Guid id);

    /// <summary>Gets all objects.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The objects.</returns>
    ValueTask<IEnumerable> GetAllAsync(CancellationToken cancellationToken = default);
}

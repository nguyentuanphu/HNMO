// <copyright file="IRepository{T}.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;

/// <summary>Gives and deletes stored objects of one type.</summary>
/// <typeparam name="T">The type.</typeparam>
/// <remarks>Unconfirmed: the types and the cancellation tokens of these methods. The spec has only their names.</remarks>
public interface IRepository<T> : IRepository
    where T : class
{
    /// <summary>Gets an object.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The object, if it exists.</returns>
    new ValueTask<T?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Gets all objects.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The objects.</returns>
    new ValueTask<IEnumerable<T>> GetAllAsync(CancellationToken cancellationToken = default);
}

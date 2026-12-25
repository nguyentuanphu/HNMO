// <copyright file="IItemTraceStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;

/// <summary>Stores where the items come from, and their ways.</summary>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public interface IItemTraceStore
{
    /// <summary>Stores origins and moves.</summary>
    /// <param name="origins">The origins.</param>
    /// <param name="moves">The moves.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task WriteBatchAsync(IReadOnlyList<ItemOriginRecord> origins, IReadOnlyList<ItemTraceEvent> moves, CancellationToken cancellationToken);

    /// <summary>Gets the origin of an item.</summary>
    /// <param name="serial">The serial.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The origin, if it's known.</returns>
    Task<ItemOriginRecord?> TryGetOriginAsync(Guid serial, CancellationToken cancellationToken);

    /// <summary>Gets the moves of an item.</summary>
    /// <param name="serial">The serial.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The moves.</returns>
    Task<IReadOnlyList<ItemTraceEvent>> GetMovesAsync(Guid serial, CancellationToken cancellationToken);

    /// <summary>Searches items.</summary>
    /// <param name="query">The text.</param>
    /// <param name="limit">The highest number of results.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The serials.</returns>
    Task<IReadOnlyList<Guid>> SearchSerialsAsync(string query, int limit, CancellationToken cancellationToken);

    /// <summary>Gets the items which administrators have made.</summary>
    /// <param name="limit">The highest number of results.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The serials.</returns>
    Task<IReadOnlyList<Guid>> GetAdminMadeSerialsAsync(int limit, CancellationToken cancellationToken);
}

// <copyright file="IPendingItemOriginOutbox.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;

/// <summary>
/// Durable pending queue for <see cref="ItemOriginRecord"/> batches that must survive a process stop
/// between item persistence and writing to <see cref="IItemTraceStore"/>.
/// </summary>
public interface IPendingItemOriginOutbox
{
    /// <summary>Durably stages a batch of item origin records before the item database commit.</summary>
    /// <param name="batchId">The unique batch identifier.</param>
    /// <param name="origins">The origin records to stage.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task StageAsync(Guid batchId, IReadOnlyList<ItemOriginRecord> origins, CancellationToken cancellationToken);

    /// <summary>Removes a staged batch after its item save was confirmed not committed or after origins were stored.</summary>
    /// <param name="batchId">The batch identifier to remove.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task RemoveAsync(Guid batchId, CancellationToken cancellationToken);

    /// <summary>Lists all pending batches waiting to be written to the origin store.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The staged batches.</returns>
    Task<IReadOnlyList<(Guid BatchId, IReadOnlyList<ItemOriginRecord> Origins)>> ListPendingAsync(CancellationToken cancellationToken);
}

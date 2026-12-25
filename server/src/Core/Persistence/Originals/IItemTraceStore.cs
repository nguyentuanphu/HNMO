// <copyright file="IItemTraceStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;

/// <summary>Stores where the items come from.</summary>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public interface IItemTraceStore
{
    /// <summary>Stores the origins of new items.</summary>
    /// <param name="origins">The origins.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    ValueTask RecordOriginsAsync(IReadOnlyList<ItemOriginRecord> origins, CancellationToken cancellationToken);
}

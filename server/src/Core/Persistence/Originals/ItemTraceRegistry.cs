// <copyright file="ItemTraceRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;

/// <summary>Knows the store for the origins of the items.</summary>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public static class ItemTraceRegistry
{
    /// <summary>Gets or sets the store. Without one, the origins aren't stored.</summary>
    public static IItemTraceStore? Store { get; set; }

    /// <summary>Stores the origins of new items.</summary>
    /// <param name="origins">The origins.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public static ValueTask RecordOriginsAsync(IReadOnlyList<ItemOriginRecord> origins, CancellationToken cancellationToken)
        => Store?.RecordOriginsAsync(origins, cancellationToken) ?? ValueTask.CompletedTask;
}

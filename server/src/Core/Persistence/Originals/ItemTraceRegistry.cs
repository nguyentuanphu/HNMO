// <copyright file="ItemTraceRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;

/// <summary>Knows the store for the origins of items. The original has a queue and tries again after an error.</summary>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public static class ItemTraceRegistry
{
    /// <summary>Gets the store. Without one, the origins aren't stored.</summary>
    public static IItemTraceStore? Store { get; private set; }

    /// <summary>Sets the store.</summary>
    /// <param name="store">The store.</param>
    /// <param name="loadImmediately">If set to <c>true</c>, the original loads the items of administrators at once.</param>
    public static void Configure(IItemTraceStore store, bool loadImmediately = true) => Store = store;

    /// <summary>Stores the origins of new items.</summary>
    /// <param name="origins">The origins.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public static Task RecordOriginsAsync(IReadOnlyList<ItemOriginRecord> origins, CancellationToken cancellationToken)
        => Store?.WriteBatchAsync(origins, [], cancellationToken) ?? Task.CompletedTask;

    /// <summary>Forgets the store.</summary>
    public static void ResetForTests() => Store = null;
}

// <copyright file="K4Trace.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Entities;
using HNMO.Interfaces;

/// <summary>Reads the K4 trace of an item in tests (the registry's in-memory store).</summary>
internal static class K4Trace
{
    /// <summary>Waits for the queue and reads the origin of <paramref name="item"/>.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The origin, or <see langword="null"/>.</returns>
    public static async Task<ItemOriginRecord?> OriginAsync(Item? item)
    {
        Assert.That(item?.Serial, Is.Not.Null, "the item got a serial");
        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        return await ItemTraceRegistry.GetOriginAsync(item!.Serial).ConfigureAwait(false);
    }

    /// <summary>Waits for the queue and reads the move kinds of <paramref name="serial"/>.</summary>
    /// <param name="serial">The serial.</param>
    /// <returns>The move kinds, oldest first.</returns>
    public static async Task<IReadOnlyList<string>> MovesAsync(Guid serial)
    {
        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        return (await ItemTraceRegistry.GetTimelineAsync(serial).ConfigureAwait(false)).Select(m => m.EventKind).ToList();
    }
}

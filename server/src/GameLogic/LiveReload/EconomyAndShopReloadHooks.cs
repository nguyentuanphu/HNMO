// <copyright file="EconomyAndShopReloadHooks.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.LiveReload;

using System;
using System.Collections.Concurrent;
using System.Threading;

/// <summary>
/// Thread-safe per-season atomic snapshot container using <see cref="Volatile"/> reads/writes.
/// </summary>
/// <typeparam name="TSnapshot">The immutable snapshot type.</typeparam>
public sealed class AtomicSnapshotStore<TSnapshot>
    where TSnapshot : class
{
    private readonly ConcurrentDictionary<string, SnapshotHolder> _holders = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets the currently active snapshot for <paramref name="realmKey"/>, or <c>null</c> if none has been published.
    /// </summary>
    /// <param name="realmKey">The target season key.</param>
    /// <returns>The active immutable snapshot, or <c>null</c>.</returns>
    public TSnapshot? GetSnapshot(string realmKey)
    {
        if (!this._holders.TryGetValue(Normalize(realmKey), out var holder))
        {
            return null;
        }

        return Volatile.Read(ref holder.Current);
    }

    /// <summary>
    /// Atomically swaps the active snapshot for <paramref name="realmKey"/>.
    /// </summary>
    /// <param name="realmKey">The target season key.</param>
    /// <param name="snapshot">The validated immutable snapshot.</param>
    public void Swap(string realmKey, TSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var holder = this._holders.GetOrAdd(Normalize(realmKey), static _ => new SnapshotHolder());
        Volatile.Write(ref holder.Current, snapshot);
    }

    private static string Normalize(string? realmKey) =>
        string.IsNullOrWhiteSpace(realmKey) ? "default" : realmKey.Trim().ToLowerInvariant();

    private sealed class SnapshotHolder
    {
        public TSnapshot? Current;
    }
}

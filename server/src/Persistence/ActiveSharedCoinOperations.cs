// <copyright file="ActiveSharedCoinOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections.Concurrent;
using System.Threading;

/// <summary>
/// The shared coin operations this program is working on now. The database lock of an operation is gone when its
/// connection breaks, although the work goes on; recovery in the same program leaves these operations alone.
/// </summary>
public static class ActiveSharedCoinOperations
{
    private static readonly ConcurrentDictionary<string, int> Running = new(StringComparer.Ordinal);

    /// <summary>Marks an operation as being worked on until the result is disposed.</summary>
    /// <param name="gid">The prepared transaction identifier.</param>
    /// <returns>The mark; dispose it when the work has ended.</returns>
    public static IDisposable Enter(string gid)
    {
        Running.AddOrUpdate(gid, 1, static (_, count) => count + 1);
        return new Mark(gid);
    }

    /// <summary>Whether this program is working on an operation.</summary>
    /// <param name="gid">The prepared transaction identifier.</param>
    /// <returns><c>true</c> while it does.</returns>
    public static bool IsActive(string gid) => Running.ContainsKey(gid);

    private static void Leave(string gid)
    {
        while (Running.TryGetValue(gid, out var count))
        {
            if (count > 1 ? Running.TryUpdate(gid, count - 1, count) : Running.TryRemove(new KeyValuePair<string, int>(gid, count)))
            {
                return;
            }
        }
    }

    private sealed class Mark(string gid) : IDisposable
    {
        private int _left;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this._left, 1) == 0)
            {
                Leave(gid);
            }
        }
    }
}

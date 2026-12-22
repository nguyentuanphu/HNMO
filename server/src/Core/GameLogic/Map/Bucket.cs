// <copyright file="Bucket.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections;
using System.Threading;

/// <summary>
/// The things in one sector of a map. It's thread-safe; whoever enumerates it gets the things of that moment.
/// </summary>
/// <typeparam name="T">The type of the things.</typeparam>
/// <param name="index">The number of the sector.</param>
public sealed class Bucket<T>(int index) : IReadOnlyCollection<T>
    where T : class
{
    private readonly Lock _lock = new();
    private readonly List<T> _items = [];

    /// <summary>Gets the number of the sector, counted row by row.</summary>
    public int Index { get; } = index;

    /// <inheritdoc />
    public int Count
    {
        get
        {
            lock (this._lock)
            {
                return this._items.Count;
            }
        }
    }

    /// <inheritdoc />
    public IEnumerator<T> GetEnumerator()
    {
        lock (this._lock)
        {
            return this._items.ToList().GetEnumerator();
        }
    }

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

    /// <summary>Adds a thing at the end.</summary>
    /// <param name="item">The thing.</param>
    internal void Add(T item)
    {
        lock (this._lock)
        {
            this._items.Add(item);
        }
    }

    /// <summary>Removes a thing.</summary>
    /// <param name="item">The thing.</param>
    internal void Remove(T item)
    {
        lock (this._lock)
        {
            this._items.Remove(item);
        }
    }
}

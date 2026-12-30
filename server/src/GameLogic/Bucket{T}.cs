// <copyright file="Bucket{T}.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections;
using System.Threading;
using HNMO.PlugIns;

/// <summary>
/// A bucket, which can be observed for added and removed items.
/// </summary>
/// <remarks>
/// Whoever enumerates it gets the items of that moment. The lock is only held for the short time of copying them. It must
/// not be one which is awaited by writers and blocks readers: when many players die or change the map at once, the blocked
/// readers take all threads of the server, and none is left for the writer who has to release the lock.
/// </remarks>
/// <typeparam name="T">The type which should be hold by this bucket.</typeparam>
public sealed class Bucket<T> : IEnumerable<T>
{
    private readonly List<T> _innerList;

    private readonly Lock _lock = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="Bucket{T}"/> class.
    /// </summary>
    /// <param name="capacity">The initial capacity.</param>
    public Bucket(int capacity)
    {
        this._innerList = new List<T>(capacity);
    }

    /// <summary>
    /// Occurs when an item has been added.
    /// </summary>
    public event AsyncEventHandler<T>? ItemAdded;

    /// <summary>
    /// Occurs when an item has been removed.
    /// </summary>
    public event AsyncEventHandler<T>? ItemRemoved;

    /// <summary>
    /// Gets the count.
    /// </summary>
    public int Count
    {
        get
        {
            lock (this._lock)
            {
                return this._innerList.Count;
            }
        }
    }

    /// <summary>
    /// Adds the specified item.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="condition">
    /// The optional condition which must still be met when the item is added. It's checked while no one else can change this bucket.
    /// </param>
    /// <returns><c>true</c>, if the item was added.</returns>
    public async ValueTask<bool> AddAsync(T item, Func<bool>? condition = null)
    {
        lock (this._lock)
        {
            if (condition is not null && !condition())
            {
                return false;
            }

            this._innerList.Add(item);
        }

        if (this.ItemAdded is { } eventHandler)
        {
            await eventHandler(item).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    /// Removes the specified item.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="condition">
    /// The optional condition which must still be met when the item is removed. It's checked while no one else can change this bucket.
    /// </param>
    /// <returns>The success.</returns>
    public async ValueTask<bool> RemoveAsync(T item, Func<bool>? condition = null)
    {
        bool result;
        lock (this._lock)
        {
            if (condition is not null && !condition())
            {
                return false;
            }

            result = this._innerList.Remove(item);
        }

        if (result && this.ItemRemoved is { } eventHandler)
        {
            await eventHandler(item).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>
    /// Tells the observers of this bucket that the item is gone, although it wasn't in this bucket (anymore).
    /// </summary>
    /// <param name="item">The item.</param>
    public async ValueTask NotifyRemovedAsync(T item)
    {
        if (this.ItemRemoved is { } eventHandler)
        {
            await eventHandler(item).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public IEnumerator<T> GetEnumerator()
    {
        T[] items;
        lock (this._lock)
        {
            items = this._innerList.Count == 0 ? [] : this._innerList.ToArray();
        }

        return ((IEnumerable<T>)items).GetEnumerator();
    }

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator()
    {
        return this.GetEnumerator();
    }
}
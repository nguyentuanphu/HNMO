// <copyright file="Bucket{T}.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections;
using HNMO.PlugIns;
using Nito.AsyncEx;

/// <summary>
/// A bucket, which can be observed for added and removed items.
/// </summary>
/// <typeparam name="T">The type which should be hold by this bucket.</typeparam>
public sealed class Bucket<T> : IEnumerable<T>
{
    private readonly List<T> _innerList;

    private readonly AsyncReaderWriterLock _locker = new();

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
    public int Count => this._innerList.Count;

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
        using (await this._locker.WriterLockAsync().ConfigureAwait(false))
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
        using (await this._locker.WriterLockAsync().ConfigureAwait(false))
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
        return new LockingEnumerator<T>(this._locker, this._innerList);
    }

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator()
    {
        return this.GetEnumerator();
    }

    private sealed class LockingEnumerator<TEnumerated> : IEnumerator<TEnumerated>
    {
        private readonly AsyncReaderWriterLock _locker;
        private readonly IEnumerable<TEnumerated> _enumerable;
        private IEnumerator<TEnumerated>? _enumerator;
        private IDisposable? _lockRelease;

        public LockingEnumerator(AsyncReaderWriterLock locker, IEnumerable<TEnumerated> enumerable)
        {
            this._locker = locker;
            this._enumerable = enumerable;
        }

        public TEnumerated Current => this.Enumerator.Current;

        object IEnumerator.Current => this.Enumerator.Current!;

        private IEnumerator<TEnumerated> Enumerator
        {
            get
            {
                if (this._enumerator is { })
                {
                    return this._enumerator;
                }

                this._lockRelease = this._locker.ReaderLock();
                return this._enumerator ??= this._enumerable.GetEnumerator();
            }
        }

        public bool MoveNext()
        {
            return this.Enumerator.MoveNext();
        }

        public void Reset()
        {
            this.Enumerator.Reset();
        }

        public void Dispose()
        {
            this._enumerator?.Dispose();
            this._lockRelease?.Dispose();
        }
    }
}
// <copyright file="RingBuffer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared;

/// <summary>Fixed-capacity circular buffer.</summary>
/// <typeparam name="T">The element type.</typeparam>
/// <param name="capacity">The maximum number of elements retained.</param>
public sealed class RingBuffer<T>(int capacity)
{
    private readonly T[] _buffer = capacity > 0 ? new T[capacity] : throw new ArgumentOutOfRangeException(nameof(capacity));
    private int _start;
    private int _count;

    /// <summary>Gets the number of elements currently in the buffer.</summary>
    public int Count => this._count;

    /// <summary>Adds an item, overwriting the oldest element when full.</summary>
    /// <param name="item">The item to add.</param>
    public void Add(T item)
    {
        if (this._count < this._buffer.Length)
        {
            this._buffer[(this._start + this._count) % this._buffer.Length] = item;
            this._count++;
        }
        else
        {
            this._buffer[this._start] = item;
            this._start = (this._start + 1) % this._buffer.Length;
        }
    }

    /// <summary>Returns the elements in insertion order.</summary>
    /// <returns>A snapshot array.</returns>
    public T[] ToArray()
    {
        var result = new T[this._count];
        for (var i = 0; i < this._count; i++)
        {
            result[i] = this._buffer[(this._start + i) % this._buffer.Length];
        }

        return result;
    }

    /// <summary>Clears all elements.</summary>
    public void Clear()
    {
        Array.Clear(this._buffer);
        this._start = 0;
        this._count = 0;
    }
}

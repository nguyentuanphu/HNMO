// <copyright file="BinaryMinHeap.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

/// <summary>
/// Zero-indexed array-backed binary min-heap implementing exact deterministic tie-breaking.
/// </summary>
/// <typeparam name="T">The element type stored in the heap.</typeparam>
public class BinaryMinHeap<T> : IPriorityQueue<T>
{
    private const int DefaultInitialCapacity = 16;

    private readonly IComparer<T> _comparer;
    private T[] _items;
    private int _count;

    /// <summary>
    /// Initializes a new instance of the <see cref="BinaryMinHeap{T}"/> class using the default comparer.
    /// </summary>
    public BinaryMinHeap()
        : this(Comparer<T>.Default, DefaultInitialCapacity)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BinaryMinHeap{T}"/> class with the specified comparer.
    /// </summary>
    /// <param name="comparer">The comparer used to order elements.</param>
    public BinaryMinHeap(IComparer<T> comparer)
        : this(comparer, DefaultInitialCapacity)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BinaryMinHeap{T}"/> class with the specified comparer and capacity.
    /// </summary>
    /// <param name="comparer">The comparer used to order elements.</param>
    /// <param name="capacity">The initial backing array capacity.</param>
    public BinaryMinHeap(IComparer<T> comparer, int capacity)
    {
        ArgumentNullException.ThrowIfNull(comparer);
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);

        this._comparer = comparer;
        this._items = capacity == 0 ? [] : new T[capacity];
    }

    /// <inheritdoc />
    public int Count => this._count;

    /// <inheritdoc />
    public void Push(T item)
    {
        if (this._count == this._items.Length)
        {
            int nextCapacity = this._items.Length == 0 ? DefaultInitialCapacity : this._items.Length * 2;
            Array.Resize(ref this._items, nextCapacity);
        }

        int index = this._count++;
        this._items[index] = item;

        while (index > 0)
        {
            int parent = (index - 1) >> 1;
            if (this._comparer.Compare(this._items[index], this._items[parent]) < 0)
            {
                (this._items[index], this._items[parent]) = (this._items[parent], this._items[index]);
                index = parent;
            }
            else
            {
                break;
            }
        }
    }

    /// <inheritdoc />
    public T Pop()
    {
        if (this._count == 0)
        {
            throw new InvalidOperationException("The priority queue is empty.");
        }

        T root = this._items[0];
        this._count--;
        this._items[0] = this._items[this._count];
        this._items[this._count] = default!;

        int index = 0;
        while (true)
        {
            int smallest = index;
            int left = (smallest << 1) + 1;
            int right = left + 1;

            if (left < this._count && this._comparer.Compare(this._items[index], this._items[left]) > 0)
            {
                index = left;
            }

            if (right < this._count && this._comparer.Compare(this._items[index], this._items[right]) > 0)
            {
                index = right;
            }

            if (index == smallest)
            {
                break;
            }

            (this._items[smallest], this._items[index]) = (this._items[index], this._items[smallest]);
        }

        return root;
    }

    /// <inheritdoc />
    public T Peek()
    {
        if (this._count == 0)
        {
            throw new InvalidOperationException("The priority queue is empty.");
        }

        return this._items[0];
    }

    /// <inheritdoc />
    public void Clear()
    {
        if (this._count > 0)
        {
            Array.Clear(this._items, 0, this._count);
            this._count = 0;
        }
    }
}

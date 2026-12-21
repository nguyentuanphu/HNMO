// <copyright file="BinaryMinHeap.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

using System.Diagnostics.CodeAnalysis;

/// <summary>
/// Zero-indexed array-backed binary min-heap preserving deterministic left-child and insertion tie order.
/// </summary>
/// <typeparam name="T">The element type stored in the heap.</typeparam>
public class BinaryMinHeap<T> : IPriorityQueue<T>
{
    private const int DefaultSeedCapacity = 16;

    private readonly IComparer<T> _priorityOrder;
    private T[] _heapBuffer;
    private int _liveCount;

    /// <summary>
    /// Initializes a new instance of the <see cref="BinaryMinHeap{T}"/> class using the default comparer.
    /// </summary>
    public BinaryMinHeap()
        : this(Comparer<T>.Default, DefaultSeedCapacity)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BinaryMinHeap{T}"/> class with the specified comparer.
    /// </summary>
    /// <param name="comparer">The comparer used to order elements.</param>
    public BinaryMinHeap(IComparer<T> comparer)
        : this(comparer, DefaultSeedCapacity)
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

        this._priorityOrder = comparer;
        this._heapBuffer = capacity == 0 ? [] : new T[capacity];
    }

    /// <inheritdoc />
    public int Count => this._liveCount;

    /// <inheritdoc />
    public void Push(T item)
    {
        this.EnsureFreeSlot();
        int leafSlot = this._liveCount++;
        this._heapBuffer[leafSlot] = item;
        this.BubbleUpFromLeaf(leafSlot);
    }

    /// <inheritdoc />
    public T Pop()
    {
        if (this._liveCount == 0)
        {
            ThrowQueueEmpty();
        }

        T minElement = this._heapBuffer[0];
        int tailSlot = --this._liveCount;
        if (tailSlot > 0)
        {
            this._heapBuffer[0] = this._heapBuffer[tailSlot];
            this._heapBuffer[tailSlot] = default!;
            this.SinkRootElement(tailSlot);
        }
        else
        {
            this._heapBuffer[0] = default!;
        }

        return minElement;
    }

    /// <inheritdoc />
    public T Peek()
    {
        if (this._liveCount == 0)
        {
            ThrowQueueEmpty();
        }

        return this._heapBuffer[0];
    }

    /// <inheritdoc />
    public void Clear()
    {
        int occupied = this._liveCount;
        if (occupied > 0)
        {
            this._heapBuffer.AsSpan(0, occupied).Clear();
            this._liveCount = 0;
        }
    }

    [DoesNotReturn]
    private static void ThrowQueueEmpty()
        => throw new InvalidOperationException("Cannot read or remove an element from an empty priority queue.");

    private void EnsureFreeSlot()
    {
        int currentLength = this._heapBuffer.Length;
        if (this._liveCount < currentLength)
        {
            return;
        }

        int expandedLength = currentLength == 0 ? DefaultSeedCapacity : currentLength << 1;
        T[] expandedBuffer = new T[expandedLength];
        if (currentLength > 0)
        {
            Array.Copy(this._heapBuffer, expandedBuffer, currentLength);
        }

        this._heapBuffer = expandedBuffer;
    }

    private void BubbleUpFromLeaf(int startSlot)
    {
        for (int cursorSlot = startSlot; cursorSlot > 0;)
        {
            int ancestorSlot = (cursorSlot - 1) / 2;
            if (!this.PrecedesInOrder(cursorSlot, ancestorSlot))
            {
                return;
            }

            this.SwapBufferSlots(cursorSlot, ancestorSlot);
            cursorSlot = ancestorSlot;
        }
    }

    private void SinkRootElement(int activeBound)
    {
        int parentSlot = 0;
        for (int leftChildSlot = 1; leftChildSlot < activeBound; leftChildSlot = (parentSlot * 2) + 1)
        {
            int dominantChildSlot = this.SelectDominantChild(leftChildSlot, activeBound);
            if (!this.PrecedesInOrder(dominantChildSlot, parentSlot))
            {
                return;
            }

            this.SwapBufferSlots(parentSlot, dominantChildSlot);
            parentSlot = dominantChildSlot;
        }
    }

    private int SelectDominantChild(int leftChildSlot, int activeBound)
    {
        int rightChildSlot = leftChildSlot + 1;
        return rightChildSlot < activeBound && this.PrecedesInOrder(rightChildSlot, leftChildSlot)
            ? rightChildSlot
            : leftChildSlot;
    }

    private bool PrecedesInOrder(int candidateSlot, int baselineSlot)
        => this._priorityOrder.Compare(this._heapBuffer[candidateSlot], this._heapBuffer[baselineSlot]) < 0;

    private void SwapBufferSlots(int firstSlot, int secondSlot)
    {
        T displaced = this._heapBuffer[firstSlot];
        this._heapBuffer[firstSlot] = this._heapBuffer[secondSlot];
        this._heapBuffer[secondSlot] = displaced;
    }
}

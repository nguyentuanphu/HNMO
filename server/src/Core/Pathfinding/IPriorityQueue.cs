// <copyright file="IPriorityQueue.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Pathfinding;

/// <summary>
/// Defines a minimal priority queue contract for ordering open search nodes.
/// </summary>
/// <typeparam name="T">The element type stored in the queue.</typeparam>
public interface IPriorityQueue<T>
{
    /// <summary>
    /// Gets the number of elements currently in the queue.
    /// </summary>
    int Count { get; }

    /// <summary>
    /// Inserts an element into the queue.
    /// </summary>
    /// <param name="item">The element to insert.</param>
    void Push(T item);

    /// <summary>
    /// Removes and returns the minimum element in the queue.
    /// </summary>
    /// <returns>The removed minimum element.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the queue is empty.</exception>
    T Pop();

    /// <summary>
    /// Returns the minimum element without removing it.
    /// </summary>
    /// <returns>The current minimum element.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the queue is empty.</exception>
    T Peek();

    /// <summary>
    /// Removes all elements from the queue.
    /// </summary>
    void Clear();
}

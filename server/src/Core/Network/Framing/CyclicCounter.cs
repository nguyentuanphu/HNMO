// <copyright file="CyclicCounter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

/// <summary>
/// Thread-safe cyclic packet counter spanning an inclusive integer range.
/// </summary>
public sealed class Counter
{
    private readonly object sync = new();
    private readonly int min;
    private readonly int max;
    private int count;

    /// <summary>
    /// Initializes a new instance of the <see cref="Counter"/> class.
    /// </summary>
    /// <param name="min">Inclusive minimum value (default <c>0</c>).</param>
    /// <param name="max">Inclusive maximum value (default <c>255</c>).</param>
    public Counter(int min = 0, int max = 255)
    {
        if (min > max)
        {
            throw new ArgumentOutOfRangeException(nameof(min), min, "Minimum cannot exceed maximum.");
        }

        this.min = min;
        this.max = max;
        this.count = min;
    }

    /// <summary>Gets the current counter value.</summary>
    public int Count
    {
        get
        {
            lock (this.sync)
            {
                return this.count;
            }
        }
    }

    /// <summary>Advances the counter by one, wrapping from <c>max</c> back to <c>min</c>.</summary>
    public void Increase()
    {
        lock (this.sync)
        {
            this.count = this.count == this.max ? this.min : this.count + 1;
        }
    }

    /// <summary>Resets the counter back to its minimum value.</summary>
    public void Reset()
    {
        lock (this.sync)
        {
            this.count = this.min;
        }
    }
}

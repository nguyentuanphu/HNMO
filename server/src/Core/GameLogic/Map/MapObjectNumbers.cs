// <copyright file="MapObjectNumbers.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Hands out the object numbers of one map. It is thread-safe.
/// </summary>
public sealed class MapObjectNumbers
{
    /// <summary>The highest number of a dropped item or dropped money. The lowest is 0.</summary>
    public const ushort LastDropNumber = 0x01FF;

    /// <summary>The lowest number of a player, monster or other object.</summary>
    public const ushort FirstObjectNumber = 0x0201;

    /// <summary>The highest number of a player, monster or other object.</summary>
    public const ushort LastObjectNumber = 0x7FFF;

    private readonly Pool _drops = new(0, LastDropNumber, reusesAtOnce: true);
    private readonly Pool _objects = new(FirstObjectNumber, LastObjectNumber, reusesAtOnce: false);

    /// <summary>Takes a number for something which was dropped.</summary>
    /// <returns>A number which nothing else on the map has.</returns>
    /// <exception cref="InvalidOperationException">Every number is in use.</exception>
    public ushort TakeForDrop() => this._drops.Take();

    /// <summary>Takes a number for a player, monster or other object.</summary>
    /// <returns>A number which nothing else on the map has.</returns>
    /// <exception cref="InvalidOperationException">Every number is in use.</exception>
    public ushort TakeForObject() => this._objects.Take();

    /// <summary>
    /// Gives a number back, so that it can be used again. The number 0 is never reused.
    /// </summary>
    /// <param name="number">The number. Nothing happens if it isn't in use.</param>
    public void Release(ushort number)
    {
        if (number is > 0 and <= LastDropNumber)
        {
            this._drops.Release(number);
        }
        else if (number is >= FirstObjectNumber and <= LastObjectNumber)
        {
            this._objects.Release(number);
        }
    }

    /// <summary>
    /// Hands out new numbers in ascending order. Released numbers come first or last, in the order of their release.
    /// </summary>
    private sealed class Pool
    {
        private readonly Queue<ushort> _released = [];
        private readonly HashSet<ushort> _inUse = [];
        private readonly ushort _last;
        private readonly bool _reusesAtOnce;
        private ushort _next;

        public Pool(ushort first, ushort last, bool reusesAtOnce)
        {
            this._next = first;
            this._last = last;
            this._reusesAtOnce = reusesAtOnce;
        }

        public ushort Take()
        {
            lock (this._inUse)
            {
                var hasNewOnes = this._next <= this._last;
                if ((hasNewOnes && !this._reusesAtOnce) || !this._released.TryDequeue(out var number))
                {
                    number = hasNewOnes ? this._next++ : throw new InvalidOperationException($"All numbers up to {this._last} are in use.");
                }

                this._inUse.Add(number);
                return number;
            }
        }

        public void Release(ushort number)
        {
            lock (this._inUse)
            {
                if (this._inUse.Remove(number))
                {
                    this._released.Enqueue(number);
                }
            }
        }
    }
}

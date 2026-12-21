// <copyright file="SeededRandomSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Numerics;

/// <summary>
/// Thread-safe, cross-platform deterministic <see cref="IRandomSource"/> powered by
/// SplitMix64 seeding and the xoshiro256** generator.
/// Produces identical sequences for identical seeds regardless of OS, CPU, or .NET runtime version.
/// </summary>
public sealed class SeededRandomSource : IRandomSource
{
    private const double DoubleScale = 1.0 / (1UL << 53);

    private readonly object _sync = new();
    private ulong _s0;
    private ulong _s1;
    private ulong _s2;
    private ulong _s3;

    /// <summary>
    /// Initializes a new instance of the <see cref="SeededRandomSource"/> class.
    /// </summary>
    /// <param name="seed">The 64-bit seed value.</param>
    public SeededRandomSource(ulong seed)
    {
        this.Seed = seed;
        var sm = seed;
        this._s0 = NextSplitMix64(ref sm);
        this._s1 = NextSplitMix64(ref sm);
        this._s2 = NextSplitMix64(ref sm);
        this._s3 = NextSplitMix64(ref sm);
    }

    /// <summary>
    /// Gets the seed used to initialize this generator.
    /// </summary>
    public ulong Seed { get; }

    /// <inheritdoc />
    public bool NextRandomBool()
    {
        return this.NextInt(0, 2) == 1;
    }

    /// <inheritdoc />
    public bool NextRandomBool(int percent)
    {
        if (percent == 0)
        {
            return false;
        }

        if (percent == 100)
        {
            return true;
        }

        return this.NextInt(0, 100) <= percent;
    }

    /// <inheritdoc />
    public bool NextRandomBool(double chance)
    {
        if (chance == 0.0)
        {
            return false;
        }

        return this.NextDouble() <= chance;
    }

    /// <inheritdoc />
    public bool NextRandomBool(int chance, int basis)
    {
        return this.NextInt(0, basis) <= chance;
    }

    /// <inheritdoc />
    public int NextInt(int min, int max)
    {
        if (min > max)
        {
            throw new ArgumentOutOfRangeException(nameof(min), min, $"'{nameof(min)}' must be less than or equal to '{nameof(max)}' ({max}).");
        }

        if (min == max)
        {
            return min;
        }

        var range = (ulong)((long)max - min);
        var offset = this.NextUInt64Bounded(range);
        return (int)(min + (long)offset);
    }

    /// <inheritdoc />
    public int NextInt(uint min, uint max)
    {
        return this.NextInt((int)min, (int)max);
    }

    /// <inheritdoc />
    public uint NextUInt(uint min, uint max)
    {
        return (uint)this.NextInt((int)System.Math.Max(min, 0), (int)max);
    }

    /// <inheritdoc />
    public double NextDouble()
    {
        return (this.NextUInt64() >> 11) * DoubleScale;
    }

    private static ulong NextSplitMix64(ref ulong state)
    {
        state += 0x9E3779B97F4A7C15UL;
        var z = state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    private ulong NextUInt64Bounded(ulong exclusiveUpperBound)
    {
        // Rejection sampling eliminates modulo bias across the entire 32-bit int range.
        var threshold = (0UL - exclusiveUpperBound) % exclusiveUpperBound;
        while (true)
        {
            var value = this.NextUInt64();
            if (value >= threshold)
            {
                return value % exclusiveUpperBound;
            }
        }
    }

    private ulong NextUInt64()
    {
        lock (this._sync)
        {
            var result = BitOperations.RotateLeft(this._s1 * 5UL, 7) * 9UL;
            var t = this._s1 << 17;

            this._s2 ^= this._s0;
            this._s3 ^= this._s1;
            this._s1 ^= this._s2;
            this._s0 ^= this._s3;

            this._s2 ^= t;
            this._s3 = BitOperations.RotateLeft(this._s3, 45);

            return result;
        }
    }
}

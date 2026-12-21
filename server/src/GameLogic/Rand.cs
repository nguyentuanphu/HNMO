// <copyright file="Rand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;

/// <summary>
/// A static class to provide random functions backed by an ambient <see cref="IRandomSource"/>
/// (<see cref="AsyncLocal{T}"/>), defaulting to <see cref="SystemRandomSource.Instance"/>.
/// </summary>
public static class Rand
{
    private static readonly IRandomizer Randomizer = new SimpleRandomizer();
    private static readonly AsyncLocal<IRandomSource?> AmbientSource = new();

    /// <summary>
    /// Gets the active <see cref="IRandomSource"/> for the current asynchronous execution flow,
    /// defaulting to <see cref="SystemRandomSource.Instance"/>.
    /// </summary>
    public static IRandomSource Current => AmbientSource.Value ?? SystemRandomSource.Instance;

    /// <summary>
    /// Gets the default Randomizer which is implementing the interface <see cref="IRandomizer"/>.
    /// Delegates to <see cref="Current"/> so captured references respect active <see cref="UseScope"/> overrides.
    /// </summary>
    /// <returns>The default Randomizer which is implementing the interface <see cref="IRandomizer"/>.</returns>
    public static IRandomizer GetRandomizer()
    {
        return Randomizer;
    }

    /// <summary>
    /// Temporarily replaces <see cref="Current"/> for the current asynchronous execution flow
    /// until the returned scope is disposed.
    /// </summary>
    /// <param name="source">The random source to activate.</param>
    /// <returns>An <see cref="IDisposable"/> that restores the previous random source when disposed.</returns>
    public static IDisposable UseScope(IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var previous = AmbientSource.Value;
        AmbientSource.Value = source;
        return new ScopeGuard(previous);
    }

    /// <summary>
    /// Returns a random boolean value.
    /// </summary>
    /// <returns>Random boolean value.</returns>
    public static bool NextRandomBool()
    {
        return Current.NextRandomBool();
    }

    /// <summary>
    /// Returns a random boolean value, with <paramref name="percent"/> percent of a chance to be true.
    /// </summary>
    /// <param name="percent">Percentage of true.</param>
    /// <returns>Random boolean value.</returns>
    public static bool NextRandomBool(int percent)
    {
        return Current.NextRandomBool(percent);
    }

    /// <summary>
    /// Returns a random boolean value, with <paramref name="chance"/> between 0 and 1 to be true.
    /// </summary>
    /// <param name="chance">Chance between 0 and 1 to be true.</param>
    /// <returns>Random boolean value.</returns>
    public static bool NextRandomBool(double chance)
    {
        return Current.NextRandomBool(chance);
    }

    /// <summary>
    /// Returns a random boolean value with the chance <paramref name="chance" /> of <paramref name="basis"/>.
    /// </summary>
    /// <param name="chance">Chance to be true.</param>
    /// <param name="basis">Base of the chance.</param>
    /// <returns>Random boolean value.</returns>
    public static bool NextRandomBool(int chance, int basis)
    {
        return Current.NextRandomBool(chance, basis);
    }

    /// <summary>
    /// Returns a random integer between min and max.
    /// </summary>
    /// <param name="min">The inclusive lower bound of the random number returned.</param>
    /// <param name="max">The exclusive upper bound of the random number returned.</param>
    /// <returns>A random number.</returns>
    public static int NextInt(int min, int max)
    {
        return Current.NextInt(min, max);
    }

    /// <summary>
    /// Returns a random integer between min and max.
    /// </summary>
    /// <param name="min">The inclusive lower bound of the random number returned.</param>
    /// <param name="max">The exclusive upper bound of the random number returned.</param>
    /// <returns>A random number.</returns>
    public static int NextInt(uint min, uint max)
    {
        return Current.NextInt(min, max);
    }

    /// <summary>
    /// Returns a random integer between min and max.
    /// </summary>
    /// <param name="min">The inclusive lower bound of the random number returned.</param>
    /// <param name="max">The exclusive upper bound of the random number returned.</param>
    /// <returns>A random number.</returns>
    public static uint NextUInt(uint min, uint max)
    {
        return Current.NextUInt(min, max);
    }

    /// <summary>
    /// Returns a random double between 0 and 1.
    /// </summary>
    /// <returns>A random double between 0 and 1.</returns>
    public static double NextDouble()
    {
        return Current.NextDouble();
    }

    private sealed class ScopeGuard(IRandomSource? previous) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this._disposed, 1) == 0)
            {
                AmbientSource.Value = previous;
            }
        }
    }

    private class SimpleRandomizer : IRandomizer
    {
        bool IRandomizer.NextRandomBool()
        {
            return Rand.NextRandomBool();
        }

        bool IRandomizer.NextRandomBool(int percent)
        {
            return Rand.NextRandomBool(percent);
        }

        bool IRandomizer.NextRandomBool(int chance, int basis)
        {
            return Rand.NextRandomBool(chance, basis);
        }

        bool IRandomizer.NextRandomBool(double chance)
        {
            return Rand.NextRandomBool(chance);
        }

        int IRandomizer.NextInt(int min, int max)
        {
            return Rand.NextInt(min, max);
        }

        int IRandomizer.NextInt(uint min, uint max)
        {
            return Rand.NextInt(min, max);
        }

        uint IRandomizer.NextUInt(uint min, uint max)
        {
            return Rand.NextUInt(min, max);
        }

        double IRandomizer.NextDouble()
        {
            return Rand.NextDouble();
        }
    }
}
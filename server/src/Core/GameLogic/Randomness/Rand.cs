// <copyright file="Rand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Static access to a random source, for callers which have no source injected.
/// </summary>
public static class Rand
{
    private static readonly IRandomSource Source = new SourceOfEachThread();

    /// <summary>Gets the static random source.</summary>
    /// <returns>The source. It can be kept, and used by several threads at once.</returns>
    public static IRandomSource GetRandomizer() => Source;

    /// <inheritdoc cref="IRandomizer.NextRandomBool()"/>
    public static bool NextRandomBool() => GetRandomizer().NextRandomBool();

    /// <inheritdoc cref="IRandomizer.NextRandomBool(int)"/>
    public static bool NextRandomBool(int percent) => GetRandomizer().NextRandomBool(percent);

    /// <inheritdoc cref="IRandomizer.NextRandomBool(int, int)"/>
    public static bool NextRandomBool(int chance, int basis) => GetRandomizer().NextRandomBool(chance, basis);

    /// <inheritdoc cref="IRandomizer.NextRandomBool(double)"/>
    public static bool NextRandomBool(double chance) => GetRandomizer().NextRandomBool(chance);

    /// <inheritdoc cref="IRandomizer.NextInt(int, int)"/>
    public static int NextInt(int min, int max) => GetRandomizer().NextInt(min, max);

    /// <inheritdoc cref="IRandomizer.NextInt(uint, uint)"/>
    public static int NextInt(uint min, uint max) => GetRandomizer().NextInt(min, max);

    /// <inheritdoc cref="IRandomizer.NextUInt(uint, uint)"/>
    public static uint NextUInt(uint min, uint max) => GetRandomizer().NextUInt(min, max);

    /// <inheritdoc cref="IRandomizer.NextDouble()"/>
    public static double NextDouble() => GetRandomizer().NextDouble();

    /// <summary>Draws from the generator of the thread which calls, because a generator can't be shared.</summary>
    private sealed class SourceOfEachThread : RandomSourceBase
    {
        [ThreadStatic]
        private static Random? _random;

        private static Random Generator => _random ??= new Random();

        /// <inheritdoc />
        public override int NextInt(int min, int max) => Generator.Next(min, max);

        /// <inheritdoc />
        public override double NextDouble() => Generator.NextDouble();
    }
}

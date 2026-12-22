// <copyright file="Rand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Static access to a random source of the current thread, for callers which have no source injected.
/// </summary>
public static class Rand
{
    [ThreadStatic]
    private static SystemRandomSource? _current;

    /// <summary>Gets the random source of the current thread.</summary>
    /// <returns>The source. Don't hand it to another thread.</returns>
    public static IRandomSource GetRandomizer() => _current ??= new SystemRandomSource(new Random());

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
}

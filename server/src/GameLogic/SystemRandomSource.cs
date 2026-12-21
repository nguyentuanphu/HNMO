// <copyright file="SystemRandomSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Default <see cref="IRandomSource"/> backed by a thread-local <see cref="System.Random"/> instance,
/// preserving the existing runtime behavior and thread safety of <see cref="Rand"/>.
/// </summary>
public sealed class SystemRandomSource : IRandomSource
{
    [ThreadStatic]
    private static Random? _randomInstance;

    private SystemRandomSource()
    {
    }

    /// <summary>
    /// Gets the singleton default <see cref="SystemRandomSource"/> instance.
    /// </summary>
    public static SystemRandomSource Instance { get; } = new();

    private static Random RandomInstance => _randomInstance ??= new Random();

    /// <inheritdoc />
    public bool NextRandomBool()
    {
        int a = RandomInstance.Next(0, 2);
        return a == 1;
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

        int a = RandomInstance.Next(0, 100);
        return a <= percent;
    }

    /// <inheritdoc />
    public bool NextRandomBool(double chance)
    {
        if (chance == 0.0)
        {
            return false;
        }

        var lot = RandomInstance.NextDouble();
        return lot <= chance;
    }

    /// <inheritdoc />
    public bool NextRandomBool(int chance, int basis)
    {
        int a = RandomInstance.Next(0, basis);
        return a <= chance;
    }

    /// <inheritdoc />
    public int NextInt(int min, int max)
    {
        return RandomInstance.Next(min, max);
    }

    /// <inheritdoc />
    public int NextInt(uint min, uint max)
    {
        return RandomInstance.Next((int)min, (int)max);
    }

    /// <inheritdoc />
    public uint NextUInt(uint min, uint max)
    {
        return (uint)RandomInstance.Next((int)System.Math.Max(min, 0), (int)max);
    }

    /// <inheritdoc />
    public double NextDouble()
    {
        return RandomInstance.NextDouble();
    }
}

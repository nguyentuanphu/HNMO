// <copyright file="FixedRandom.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>A random source which always gives the same number, or the nearest one of the range.</summary>
/// <param name="number">The number.</param>
internal sealed class FixedRandom(int number) : RandomSourceBase
{
    private readonly List<(int Minimum, int Maximum)> _ranges = [];

    /// <summary>Gets the ranges of the numbers which were drawn.</summary>
    public IReadOnlyList<(int Minimum, int Maximum)> Ranges => this._ranges;

    public override int NextInt(int min, int max)
    {
        this._ranges.Add((min, max));
        return Math.Clamp(number, min, max - 1);
    }

    public override double NextDouble() => 0.5;
}

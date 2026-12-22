// <copyright file="SeededRandomSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Draws from a seeded generator and records each draw with its result.
/// </summary>
internal sealed class SeededRandomSource(int seed) : RandomSourceBase
{
    private readonly Random _random = new(seed);

    public List<(string Range, double Value)> Draws { get; } = [];

    public override int NextInt(int min, int max)
    {
        var value = this._random.Next(min, max);
        this.Draws.Add(($"int {min}..{max}", value));
        return value;
    }

    public override double NextDouble()
    {
        var value = this._random.NextDouble();
        this.Draws.Add(("double", value));
        return value;
    }
}

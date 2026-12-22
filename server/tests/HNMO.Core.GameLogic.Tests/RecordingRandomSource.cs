// <copyright file="RecordingRandomSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Draws from a seeded generator and records each draw with its range.
/// </summary>
internal sealed class RecordingRandomSource(int seed) : RandomSourceBase
{
    private readonly Random _random = new(seed);

    public List<string> Draws { get; } = [];

    public override int NextInt(int min, int max)
    {
        this.Draws.Add($"int {min}..{max}");
        return this._random.Next(min, max);
    }

    public override double NextDouble()
    {
        this.Draws.Add("double");
        return this._random.NextDouble();
    }
}

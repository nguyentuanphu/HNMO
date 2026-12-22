// <copyright file="DamageRange.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The range of the damage before it is rolled.
/// </summary>
/// <param name="Min">The smallest damage.</param>
/// <param name="Max">The upper bound. A normal hit doesn't reach it.</param>
public readonly record struct DamageRange(int Min, int Max)
{
    /// <summary>Adds the same value to both bounds. Its decimals are cut off first.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The new range.</returns>
    public DamageRange Add(float value) => this.Add(value, value);

    /// <summary>Adds a value to each bound. Their decimals are cut off first.</summary>
    /// <param name="min">The value for the lower bound.</param>
    /// <param name="max">The value for the upper bound.</param>
    /// <returns>The new range.</returns>
    public DamageRange Add(float min, float max) => new(this.Min + (int)min, this.Max + (int)max);
}

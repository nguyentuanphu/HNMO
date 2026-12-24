// <copyright file="RandomizerExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>More ways to draw random numbers.</summary>
internal static class RandomizerExtensions
{
    /// <summary>Rolls an exact percentage, unlike <see cref="IRandomizer.NextRandomBool(int)"/>, which has one point more.</summary>
    /// <param name="random">The random source.</param>
    /// <param name="percent">The percentage.</param>
    /// <returns><c>true</c> if a number from 0 to 99 is below the percentage.</returns>
    public static bool NextPercent(this IRandomizer random, int percent) => random.NextInt(0, 100) < percent;
}

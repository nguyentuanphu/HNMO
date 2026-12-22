// <copyright file="DinorantRolls.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crafting;

/// <summary>The rolls for the options of a new Dinorant.</summary>
public static class DinorantRolls
{
    /// <summary>Rolls up to two different options. If the second draw selects the first option again, there is only one.</summary>
    /// <typeparam name="T">The type of the options.</typeparam>
    /// <param name="options">The options which a Dinorant can have.</param>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <returns>The options.</returns>
    public static IReadOnlyList<T> RollOptions<T>(IReadOnlyList<T> options, IRandomizer randomizer)
    {
        if (!randomizer.NextRandomBool(30))
        {
            return [];
        }

        var first = options.Count == 0 ? 0 : randomizer.NextInt(0, options.Count);
        var hasSecond = randomizer.NextRandomBool(20);
        if (options.Count == 0)
        {
            return [];
        }

        if (!hasSecond)
        {
            return [options[first]];
        }

        var second = randomizer.NextInt(0, options.Count);
        return second == first ? [options[first]] : [options[first], options[second]];
    }
}

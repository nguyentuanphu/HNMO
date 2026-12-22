// <copyright file="EnumerableExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Random selection from lists.
/// </summary>
public static class EnumerableExtensions
{
    /// <summary>
    /// Selects one element with equal chances. An empty list costs no draw, any other list exactly one.
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="list">The list.</param>
    /// <param name="randomizer">The random source; by default the one of the current thread.</param>
    /// <returns>The element, or the default value when the list is empty.</returns>
    public static T? SelectRandom<T>(this IReadOnlyList<T> list, IRandomizer? randomizer = null)
    {
        return list.Count == 0 ? default : list[(randomizer ?? Rand.GetRandomizer()).NextInt(0, list.Count)];
    }

    /// <summary>
    /// Selects one element by weight with one draw. When no weight is positive, a second draw selects with equal chances.
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="list">The list.</param>
    /// <param name="weights">The weight of each element, in the same order.</param>
    /// <param name="randomizer">The random source; by default the one of the current thread.</param>
    /// <returns>The element, or the default value when the list is empty.</returns>
    public static T? SelectWeightedRandom<T>(this IReadOnlyList<T> list, IReadOnlyList<int> weights, IRandomizer? randomizer = null)
    {
        randomizer ??= Rand.GetRandomizer();
        var roll = randomizer.NextInt(0, weights.Sum());
        var reached = 0;
        for (var i = 0; i < list.Count; i++)
        {
            reached += weights[i];
            if (roll < reached)
            {
                return list[i];
            }
        }

        return list.SelectRandom(randomizer);
    }
}

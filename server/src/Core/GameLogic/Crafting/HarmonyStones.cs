// <copyright file="HarmonyStones.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crafting;

/// <summary>The rules for new refine stones and for taking a harmony option off.</summary>
public static class HarmonyStones
{
    private static readonly int[] RestorePrices =
    [
        100_000, 110_000, 120_000, 130_000, 140_000, 150_000, 200_000,
        220_000, 240_000, 280_000, 320_000, 360_000, 400_000, 500_000,
    ];

    /// <summary>Rolls how many Higher Refine Stones come out. Each item has its own draw.</summary>
    /// <param name="items">The number of suitable items.</param>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <returns>The number of stones.</returns>
    public static int RollHigherStones(int items, IRandomizer randomizer) => Roll(items, 50, randomizer);

    /// <summary>Rolls how many Lower Refine Stones come out. Each item has its own draw.</summary>
    /// <param name="items">The number of suitable items.</param>
    /// <param name="randomizer">The source of random numbers.</param>
    /// <returns>The number of stones.</returns>
    public static int RollLowerStones(int items, IRandomizer randomizer) => Roll(items, 20, randomizer);

    /// <summary>Gets the price to take off a harmony option.</summary>
    /// <param name="level">The level of the option, from 0 on. Higher ones than 13 cost the same as it.</param>
    /// <returns>The price in Zen.</returns>
    public static int GetRestorePrice(int level) => RestorePrices[Math.Clamp(level, 0, RestorePrices.Length - 1)];

    private static int Roll(int items, int percentage, IRandomizer randomizer)
    {
        var result = 0;
        for (var i = 0; i < items; i++)
        {
            result += randomizer.NextRandomBool(percentage) ? 1 : 0;
        }

        return result;
    }
}

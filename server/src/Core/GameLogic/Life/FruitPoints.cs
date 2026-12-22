// <copyright file="FruitPoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The maximum number of fruit points of a character.
/// </summary>
public static class FruitPoints
{
    private const int MaximumLevel = 400;

    private static readonly int[] Default = CreateTable(400);
    private static readonly int[] DarkLord = CreateTable(500);
    private static readonly int[] MagicGladiator = CreateTable(700);

    /// <summary>Gets the maximum number of fruit points.</summary>
    /// <param name="family">The class family.</param>
    /// <param name="level">The level, from 1 to 400.</param>
    /// <returns>The maximum.</returns>
    /// <exception cref="IndexOutOfRangeException">The level is outside of its range.</exception>
    public static int GetMaximum(CharacterFamily family, int level)
    {
        var table = family switch
        {
            CharacterFamily.DarkLord => DarkLord,
            CharacterFamily.MagicGladiator => MagicGladiator,
            _ => Default,
        };
        return table[level - 1];
    }

    private static int[] CreateTable(int divisor)
    {
        var table = new int[MaximumLevel];
        var points = 2;
        for (var i = 0; i < table.Length; i++)
        {
            if ((i + 1) % 10 == 0)
            {
                points += (3 * (i + 11) / divisor) + 2;
            }

            table[i] = points;
        }

        return table;
    }
}

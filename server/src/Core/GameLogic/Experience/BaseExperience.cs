// <copyright file="BaseExperience.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The experience a monster is worth before any rate applies.
/// </summary>
public static class BaseExperience
{
    /// <summary>Calculates the experience of a monster.</summary>
    /// <param name="monsterLevel">The level of the monster.</param>
    /// <param name="killerLevel">The total level of the killer, or the average one of the party.</param>
    /// <param name="isSummoned">Whether it's a summoned monster. These are worth nothing.</param>
    /// <returns>The experience, which is never negative.</returns>
    public static double Of(float monsterLevel, float killerLevel, bool isSummoned)
    {
        if (isSummoned)
        {
            return 0;
        }

        var experience = (double)(monsterLevel + 25) * monsterLevel / 3.0;
        var highestFullLevel = monsterLevel + 10;
        if (killerLevel > highestFullLevel)
        {
            experience *= highestFullLevel / killerLevel;
        }

        if (monsterLevel >= 65)
        {
            experience += (monsterLevel - 64) * (monsterLevel / 4f);
        }

        return Math.Max(experience, 0) * 1.25;
    }
}

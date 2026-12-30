// <copyright file="ExperienceFormula.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Reusable normal-level experience curve and monster reward helpers matching <see cref="ExperienceTables"/> and <see cref="BaseExperience"/>.</summary>
public static class ExperienceFormula
{
    /// <summary>Calculates the cumulative experience required to reach <paramref name="level"/>.</summary>
    /// <param name="level">The target normal level.</param>
    /// <returns>The required experience, or <c>0</c> for non-positive levels.</returns>
    public static long CalculateExperienceForLevel(long level)
    {
        if (level <= 0)
        {
            return 0;
        }

        var experience = 10 * (level + 8) * (level - 1) * (level - 1);
        return level < 256 ? experience : experience + (1000 * (level - 247) * (level - 256) * (level - 256));
    }

    /// <summary>Creates the normal level experience table up to <paramref name="maximumLevel"/>.</summary>
    /// <param name="maximumLevel">The highest normal level.</param>
    /// <returns>The table indexed by level.</returns>
    public static long[] CreateTable(int maximumLevel) => ExperienceTables.CreateNormal(maximumLevel);

    /// <summary>Calculates normal monster experience with an optional server rate multiplier.</summary>
    /// <param name="monsterLevel">The monster level.</param>
    /// <param name="killerLevel">The killer total level or average party level.</param>
    /// <param name="isSummoned">Whether the monster was summoned.</param>
    /// <param name="serverRate">The server normal experience multiplier (defaults to 1.0).</param>
    /// <returns>The scaled experience, never negative.</returns>
    public static double CalculateMonsterExperience(float monsterLevel, float killerLevel, bool isSummoned = false, double serverRate = 1.0)
        => BaseExperience.Of(monsterLevel, killerLevel, isSummoned) * Math.Max(0.0, serverRate);
}

// <copyright file="MasterExperienceFormula.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Reusable master-level experience curve and monster reward helpers matching <see cref="ExperienceTables"/> and <see cref="BaseExperience"/>.</summary>
public static class MasterExperienceFormula
{
    /// <summary>Calculates the cumulative master experience required to reach <paramref name="masterLevel"/>.</summary>
    /// <param name="masterLevel">The target master level.</param>
    /// <returns>The required master experience, or <c>0</c> for non-positive levels.</returns>
    public static long CalculateExperienceForLevel(long masterLevel)
        => masterLevel <= 0 ? 0 : ((((505 * masterLevel) + 228_045) * masterLevel) + 35_278_500) * masterLevel;

    /// <summary>Creates the master level experience table up to <paramref name="maximumMasterLevel"/>.</summary>
    /// <param name="maximumMasterLevel">The highest master level.</param>
    /// <returns>The table indexed by master level.</returns>
    public static long[] CreateTable(int maximumMasterLevel) => ExperienceTables.CreateMaster(maximumMasterLevel);

    /// <summary>Calculates master monster experience with an optional master server rate multiplier.</summary>
    /// <param name="monsterLevel">The monster level.</param>
    /// <param name="killerLevel">The killer total level or average party level.</param>
    /// <param name="isSummoned">Whether the monster was summoned.</param>
    /// <param name="masterServerRate">The server master experience multiplier (defaults to 1.0).</param>
    /// <returns>The scaled master experience, never negative.</returns>
    public static double CalculateMonsterExperience(float monsterLevel, float killerLevel, bool isSummoned = false, double masterServerRate = 1.0)
        => BaseExperience.Of(monsterLevel, killerLevel, isSummoned) * Math.Max(0.0, masterServerRate);
}

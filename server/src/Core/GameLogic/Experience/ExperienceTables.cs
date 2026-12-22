// <copyright file="ExperienceTables.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Creates the tables of the experience which is needed to reach each level. The index is the level.
/// </summary>
public static class ExperienceTables
{
    /// <summary>Creates the table for normal levels.</summary>
    /// <param name="maximumLevel">The highest level. The table has one more entry behind it.</param>
    /// <returns>The table.</returns>
    public static long[] CreateNormal(int maximumLevel) => Create(maximumLevel, NormalExperience);

    /// <summary>Creates the table for master levels.</summary>
    /// <param name="maximumMasterLevel">The highest master level. The table has one more entry behind it.</param>
    /// <returns>The table.</returns>
    public static long[] CreateMaster(int maximumMasterLevel)
    {
        return Create(maximumMasterLevel, level => ((((505 * level) + 228_045) * level) + 35_278_500) * level);
    }

    private static long NormalExperience(long level)
    {
        if (level == 0)
        {
            return 0;
        }

        var experience = 10 * (level + 8) * (level - 1) * (level - 1);
        return level < 256 ? experience : experience + (1000 * (level - 247) * (level - 256) * (level - 256));
    }

    private static long[] Create(int maximumLevel, Func<long, long> experienceOfLevel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumLevel);
        var table = new long[maximumLevel + 2];
        for (var level = 0; level < table.Length; level++)
        {
            table[level] = experienceOfLevel(level);
        }

        return table;
    }
}

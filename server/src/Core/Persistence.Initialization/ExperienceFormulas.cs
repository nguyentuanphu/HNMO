// <copyright file="ExperienceFormulas.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization;

/// <summary>The formulas of the experience. The texts stand in the database exactly like this.</summary>
public static class ExperienceFormulas
{
    /// <summary>The formula for characters.</summary>
    public const string Character = "if(level == 0, 0, if(level < 256, 10 * (level + 8) * (level - 1) * (level - 1), (10 * (level + 8) * (level - 1) * (level - 1)) + (1000 * (level - 247) * (level - 256) * (level - 256))))";

    /// <summary>The formula for master levels.</summary>
    public const string Master = "(505 * level * level * level) + (35278500 * level) + (228045 * level * level)";

    /// <summary>Calculates the experience which a character needs for a level.</summary>
    /// <param name="level">The level.</param>
    /// <returns>The experience.</returns>
    public static long GetNeededExperience(long level)
    {
        if (level == 0)
        {
            return 0;
        }

        var experience = 10 * (level + 8) * (level - 1) * (level - 1);
        return level < 256 ? experience : experience + (1000 * (level - 247) * (level - 256) * (level - 256));
    }
}

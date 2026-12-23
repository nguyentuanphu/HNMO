// <copyright file="ExperienceTableExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Extensions for the experience tables of the <see cref="IGameContext"/>.
/// </summary>
public static class ExperienceTableExtensions
{
    /// <summary>
    /// Gets the experience which the level after <paramref name="level"/> needs. The table ends one level behind the
    /// maximum level; a character can be above it after the host lowered the maximum, and gets the last entry.
    /// </summary>
    /// <param name="experienceTable">The cumulative experience, indexed by level.</param>
    /// <param name="level">The current level.</param>
    /// <returns>The experience of the next level.</returns>
    public static long ExperienceForNextLevel(this long[] experienceTable, int level) =>
        experienceTable[Math.Clamp(level + 1, 0, experienceTable.Length - 1)];
}

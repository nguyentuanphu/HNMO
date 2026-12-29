// <copyright file="PointLimits.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>The rules to spend and to get level up points.</summary>
public static class PointLimits
{
    /// <summary>The previous rank needs a skill of this level, before a skill of the next one can be learned.</summary>
    public const int RequiredLevelOfPreviousRank = 10;

    /// <summary>Gets how many points can be added to a stat.</summary>
    /// <param name="requested">The requested points.</param>
    /// <param name="available">The free points of the character.</param>
    /// <param name="stat">The value of the stat.</param>
    /// <param name="maximumStat">The highest value of the stat.</param>
    /// <returns>The points.</returns>
    public static int GetStatPoints(int requested, int available, int stat, int maximumStat)
        => Math.Max(0, Math.Min(Math.Min(requested, available), maximumStat - stat));

    /// <summary>Gets the points for the next level of a master skill. Learning it takes all points of its first level.</summary>
    /// <param name="level">The level of the skill, or 0, if it isn't learned yet.</param>
    /// <param name="minimumLevel">The first level of the skill.</param>
    /// <returns>The points, which are also the levels it gets.</returns>
    public static int GetMasterPoints(int level, int minimumLevel) => level == 0 ? minimumLevel : 1;

    /// <summary>Determines whether the rank of a master skill allows to learn it.</summary>
    /// <param name="rank">The rank of the skill.</param>
    /// <param name="previousRankLevels">The levels of the learned skills of the previous rank with the same root.</param>
    /// <returns><c>true</c>, if it can be learned.</returns>
    public static bool IsRankReached(int rank, IEnumerable<int> previousRankLevels)
        => rank == 1 || previousRankLevels.Any(level => level >= RequiredLevelOfPreviousRank);

    /// <summary>Gets the points which a character gets afterwards, when a quest raises the points for each level.</summary>
    /// <param name="level">The level of the character.</param>
    /// <param name="questLevel">The lowest level for the quest.</param>
    /// <param name="additionalPoints">The additional points for each level.</param>
    /// <returns>The points.</returns>
    public static int GetPointsOfQuest(int level, int questLevel, int additionalPoints)
        => (int)Math.Min(int.MaxValue, Math.Max(0L, Math.Max(0, level - questLevel) * (long)Math.Max(0, additionalPoints)));
}

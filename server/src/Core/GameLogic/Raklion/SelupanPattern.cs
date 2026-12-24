// <copyright file="SelupanPattern.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Raklion;

/// <summary>How Selupan fights. It gets angrier the less health it has.</summary>
public static class SelupanPattern
{
    /// <summary>The highest pattern.</summary>
    public const int Last = 7;

    private static readonly int[] Thresholds = [80, 60, 50, 40, 20, 10];
    private static readonly int[] BerserkLevels = [0, 1, 2, 2, 3, 4, 4];

    private static readonly (SelupanSkill Skill, int FirstPattern)[] Skills =
    [
        (SelupanSkill.Poison, 1),
        (SelupanSkill.IceStorm, 1),
        (SelupanSkill.IceStrike, 1),
        (SelupanSkill.Teleport, 1),
        (SelupanSkill.Freeze, 2),
        (SelupanSkill.Heal, 4),
        (SelupanSkill.Summon, 5),
        (SelupanSkill.Invincibility, Last),
    ];

    /// <summary>Gets the pattern for some health.</summary>
    /// <param name="healthPercentage">The health in percent of the maximum.</param>
    /// <returns>The pattern, from 1 on.</returns>
    public static int Get(double healthPercentage) => 1 + Thresholds.Count(x => healthPercentage <= x);

    /// <summary>Gets how angry Selupan is.</summary>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The level.</returns>
    public static int GetBerserkLevel(int pattern) => BerserkLevels[pattern - 1];

    /// <summary>Gets the skills which Selupan uses.</summary>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The skills.</returns>
    public static IReadOnlyList<SelupanSkill> GetSkills(int pattern) => [.. Skills.Where(x => x.FirstPattern <= pattern).Select(x => x.Skill)];

    /// <summary>Gets the state which the clients know.</summary>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The state.</returns>
    public static SelupanState ToState(int pattern) => SelupanState.Pattern1 + pattern - 1;
}

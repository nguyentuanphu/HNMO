// <copyright file="SelupanPattern.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Raklion;

/// <summary>How Selupan fights. It gets angrier the less health it has.</summary>
public static class SelupanPattern
{
    /// <summary>The last pattern which the clients know.</summary>
    public const int Last = 7;

    /// <summary>Gets the pattern for some health.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="healthPercentage">The health in percent of the maximum.</param>
    /// <returns>The pattern, from 1 on.</returns>
    public static int Get(RaklionEventDefinition settings, double healthPercentage) => 1 + settings.PatternHealthThresholds.Count(x => healthPercentage <= x);

    /// <summary>Gets how angry Selupan is.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The level; 0 for a pattern without one.</returns>
    public static int GetBerserkLevel(RaklionEventDefinition settings, int pattern) => settings.PatternBerserkLevels.ElementAtOrDefault(pattern - 1);

    /// <summary>Gets the skills which Selupan uses, and how often it does.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The skills with their weights.</returns>
    public static IReadOnlyList<(SelupanSkill Skill, int Weight)> GetSkills(RaklionEventDefinition settings, int pattern)
    {
        (SelupanSkill Skill, int Weight, int FirstPattern)[] skills =
        [
            (SelupanSkill.Poison, 3, 1),
            (SelupanSkill.IceStorm, 3, 1),
            (SelupanSkill.IceStrike, 3, 1),
            (SelupanSkill.Teleport, 2, 1),
            (SelupanSkill.Freeze, 2, settings.FreezeStartPattern),
            (SelupanSkill.Heal, 2, settings.HealStartPattern),
            (SelupanSkill.Summon, 2, settings.SummonStartPattern),
            (SelupanSkill.Invincibility, 2, settings.InvincibilityStartPattern),
        ];
        return [.. skills.Where(x => x.FirstPattern <= pattern).Select(x => (x.Skill, x.Weight))];
    }

    /// <summary>Gets the stored skill which decides about the damage, and its factor for the final damage.</summary>
    /// <param name="skill">The skill of Selupan.</param>
    /// <returns>The number and the factor; <c>null</c> if it does the usual damage or none.</returns>
    public static (short Number, float Factor)? GetDamage(SelupanSkill skill) => skill switch
    {
        SelupanSkill.Poison => (250, 2.0f),
        SelupanSkill.IceStorm => (251, 2.2f),
        SelupanSkill.IceStrike => (252, 2.3f),
        SelupanSkill.Fall => (253, 2.5f),
        _ => null,
    };

    /// <summary>Gets the state which the clients know.</summary>
    /// <param name="pattern">The pattern.</param>
    /// <returns>The state.</returns>
    public static SelupanState ToState(int pattern) => SelupanState.Pattern1 + Math.Clamp(pattern, 1, Last) - 1;
}

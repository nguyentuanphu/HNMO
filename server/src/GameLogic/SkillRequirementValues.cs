// <copyright file="SkillRequirementValues.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;

/// <summary>
/// What a skill asks of a character. The games took it from a file of their own before, which asks for a level the server
/// doesn't know, and which doesn't follow what a host changes.
/// </summary>
/// <param name="Number">The number of the skill.</param>
/// <param name="Level">The required level.</param>
/// <param name="Strength">The required strength.</param>
/// <param name="Agility">The required agility.</param>
/// <param name="Energy">The required energy.</param>
/// <param name="Leadership">The required command.</param>
public readonly record struct SkillRequirementValues(int Number, int Level, int Strength, int Agility, int Energy, int Leadership)
{
    /// <summary>
    /// Gets what the skills of a character class ask, as <see cref="Player.CompliesRequirements"/> checks it.
    /// </summary>
    /// <param name="skills">All skills of the game.</param>
    /// <param name="characterClass">The class of the character.</param>
    /// <returns>The values, one per skill.</returns>
    public static IReadOnlyList<SkillRequirementValues> Of(IEnumerable<Skill> skills, CharacterClass characterClass)
        => Of(skills, characterClass, liftLearntLevel: false, learnedSkillNumbers: null);

    /// <summary>
    /// Gets what the skills of a character class ask, as <see cref="Player.CompliesRequirements"/> checks it,
    /// optionally clearing the required level for already-learnt skills after a reset.
    /// </summary>
    /// <param name="skills">All skills of the game.</param>
    /// <param name="characterClass">The class of the character.</param>
    /// <param name="liftLearntLevel">When <c>true</c>, skills in <paramref name="learnedSkillNumbers"/> report required level <c>0</c>.</param>
    /// <param name="learnedSkillNumbers">The skill numbers stored on the character's <see cref="HNMO.DataModel.Entities.Character.LearnedSkills"/>.</param>
    /// <returns>The values, one per skill.</returns>
    public static IReadOnlyList<SkillRequirementValues> Of(
        IEnumerable<Skill> skills,
        CharacterClass characterClass,
        bool liftLearntLevel,
        IReadOnlySet<int>? learnedSkillNumbers)
        => skills
            .Where(skill => skill.Number > 0 && skill.QualifiedCharacters?.Contains(characterClass) == true)
            .DistinctBy(skill => skill.Number)
            .Select(skill => new SkillRequirementValues(
                skill.Number,
                liftLearntLevel && learnedSkillNumbers?.Contains(skill.Number) is true ? 0 : Required(skill, Stats.Level),
                Required(skill, Stats.TotalStrength),
                Required(skill, Stats.TotalAgility),
                Required(skill, Stats.TotalEnergy),
                Required(skill, Stats.TotalLeadership)))
            .ToList();

    private static int Required(Skill skill, AttributeDefinition attribute)
        => skill.Requirements?.Where(r => r.Attribute == attribute).Select(r => Math.Max(0, r.MinimumValue)).DefaultIfEmpty(0).Max() ?? 0;
}

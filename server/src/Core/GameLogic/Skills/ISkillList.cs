// <copyright file="ISkillList.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>The skills which a character can use, and the passive ones which always count.</summary>
public interface ISkillList
{
    /// <summary>Gets the learned skills, and then those which only the worn items give.</summary>
    IReadOnlyList<SkillEntry> Skills { get; }

    /// <summary>Gets a skill.</summary>
    /// <param name="skillId">The number of the skill.</param>
    /// <returns>The skill; <c>null</c> if the character can't use it.</returns>
    SkillEntry? GetSkill(ushort skillId);

    /// <summary>Determines whether the character can use a skill.</summary>
    /// <param name="skillId">The number of the skill.</param>
    /// <returns><c>true</c>, if it can.</returns>
    bool ContainsSkill(ushort skillId);

    /// <summary>Lets the character learn a skill. The caller may change the stored data of the player.</summary>
    /// <param name="skill">The skill.</param>
    /// <param name="level">The level of a master skill.</param>
    /// <returns>The learned skill, also if the character knew it already.</returns>
    SkillEntry Learn(Skill skill, int level = 0);

    /// <summary>Gets a learned master skill and the learned skills which it replaces.</summary>
    /// <param name="skill">The skill.</param>
    /// <returns>The skill itself first.</returns>
    IReadOnlyList<SkillEntry> GetWithReplaced(SkillEntry skill);

    /// <summary>Gets a skill as it counts for an attack of this character.</summary>
    /// <param name="skill">The skill.</param>
    /// <returns>The skill with what master skills and the attributes of the character add.</returns>
    AttackSkill GetAttackSkill(SkillEntry skill);
}

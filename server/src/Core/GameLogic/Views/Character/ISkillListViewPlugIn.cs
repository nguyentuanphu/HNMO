// <copyright file="ISkillListViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

using HNMO.DataModel.Configuration;

/// <summary>
/// Shows the skills of the character.
/// </summary>
public interface ISkillListViewPlugIn : IViewPlugIn
{
    /// <summary>Shows a new skill.</summary>
    /// <param name="skill">The skill.</param>
    /// <returns>The task.</returns>
    ValueTask AddSkillAsync(Skill skill);

    /// <summary>Shows that a skill is gone.</summary>
    /// <param name="skill">The skill.</param>
    /// <returns>The task.</returns>
    ValueTask RemoveSkillAsync(Skill skill);

    /// <summary>Shows the whole list.</summary>
    /// <returns>The task.</returns>
    ValueTask UpdateSkillListAsync();

    /// <summary>Gets a skill by its place in the list of the client. Old clients use skills with it.</summary>
    /// <param name="index">The place.</param>
    /// <returns>The skill; <c>null</c> if there is none.</returns>
    Skill? GetSkillByIndex(byte index);
}

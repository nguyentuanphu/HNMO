// <copyright file="IMasterSkillLevelChangedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows the level of a master skill.
/// </summary>
public interface IMasterSkillLevelChangedPlugIn : IViewPlugIn
{
    /// <summary>Shows that a master skill was learned or raised.</summary>
    /// <param name="learnedSkill">The master skill with its level.</param>
    /// <returns>The task.</returns>
    ValueTask MasterSkillLevelChangedAsync(SkillEntry learnedSkill);
}

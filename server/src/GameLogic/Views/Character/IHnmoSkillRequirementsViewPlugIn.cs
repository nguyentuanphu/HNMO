// <copyright file="IHnmoSkillRequirementsViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

/// <summary>
/// Tells the game what the skills ask of the character, when it enters the world.
/// </summary>
public interface IHnmoSkillRequirementsViewPlugIn : IViewPlugIn
{
    /// <summary>
    /// Sends the requirements.
    /// </summary>
    /// <param name="requirements">The requirements, one per skill.</param>
    ValueTask ShowSkillRequirementsAsync(IReadOnlyList<SkillRequirementValues> requirements);
}

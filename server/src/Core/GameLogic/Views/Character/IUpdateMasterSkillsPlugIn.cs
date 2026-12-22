// <copyright file="IUpdateMasterSkillsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

/// <summary>
/// Shows the master skills of the character.
/// </summary>
public interface IUpdateMasterSkillsPlugIn : IViewPlugIn
{
    /// <summary>Shows the whole list.</summary>
    /// <returns>The task.</returns>
    ValueTask UpdateMasterSkillsAsync();
}

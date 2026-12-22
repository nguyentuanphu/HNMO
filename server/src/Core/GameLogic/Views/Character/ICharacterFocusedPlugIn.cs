// <copyright file="ICharacterFocusedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows which character is selected.
/// </summary>
public interface ICharacterFocusedPlugIn : IViewPlugIn
{
    /// <summary>Shows that a character of the list was selected.</summary>
    /// <param name="character">The character.</param>
    /// <returns>The task.</returns>
    ValueTask CharacterFocusedAsync(Character character);
}

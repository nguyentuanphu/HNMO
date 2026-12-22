// <copyright file="IShowCreatedCharacterPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows a new character.
/// </summary>
public interface IShowCreatedCharacterPlugIn : IViewPlugIn
{
    /// <summary>Shows the character which was created.</summary>
    /// <param name="character">The character.</param>
    /// <returns>The task.</returns>
    ValueTask ShowCreatedCharacterAsync(Character character);
}

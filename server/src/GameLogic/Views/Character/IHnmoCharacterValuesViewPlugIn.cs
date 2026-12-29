// <copyright file="IHnmoCharacterValuesViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

/// <summary>Shows the values the server fights with in the character window.</summary>
public interface IHnmoCharacterValuesViewPlugIn : IViewPlugIn
{
    /// <summary>Sends the values.</summary>
    /// <param name="values">The values.</param>
    /// <returns>A task representing the send operation.</returns>
    ValueTask ShowCharacterValuesAsync(CharacterValues values);
}

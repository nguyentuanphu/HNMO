// <copyright file="IShowCharacterDeleteResponsePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

/// <summary>
/// Shows the result of deleting a character.
/// </summary>
public interface IShowCharacterDeleteResponsePlugIn : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="result">The result.</param>
    /// <returns>The task.</returns>
    ValueTask ShowCharacterDeleteResponseAsync(CharacterDeleteResult result);
}

// <copyright file="IShowCharacterCreationFailedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

/// <summary>
/// Shows that a character couldn't be created.
/// </summary>
public interface IShowCharacterCreationFailedPlugIn : IViewPlugIn
{
    /// <summary>Shows the failure.</summary>
    /// <returns>The task.</returns>
    ValueTask ShowCharacterCreationFailedAsync();
}

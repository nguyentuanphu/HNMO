// <copyright file="IShowCharacterListPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

/// <summary>
/// Shows the characters of the account.
/// </summary>
public interface IShowCharacterListPlugIn : IViewPlugIn
{
    /// <summary>Shows the list.</summary>
    /// <returns>The task.</returns>
    ValueTask ShowCharacterListAsync();
}

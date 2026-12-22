// <copyright file="CharacterDeleteResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

/// <summary>
/// The results of deleting a character.
/// </summary>
public enum CharacterDeleteResult
{
    /// <summary>The character wasn't deleted.</summary>
    Unsuccessful,

    /// <summary>The character was deleted.</summary>
    Successful,

    /// <summary>The security code was wrong.</summary>
    WrongSecurityCode,
}

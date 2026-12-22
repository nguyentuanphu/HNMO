// <copyright file="CharacterStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// The status of a character.
/// </summary>
public enum CharacterStatus
{
    /// <summary>A normal character.</summary>
    Normal = 0,

    /// <summary>The character is banned.</summary>
    Banned = 1,

    /// <summary>The character is a game master.</summary>
    GameMaster = 32,
}

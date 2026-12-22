// <copyright file="CharacterPose.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// The poses of a character.
/// </summary>
public enum CharacterPose : byte
{
    /// <summary>The character stands.</summary>
    Standing = 0,

    /// <summary>The character sits.</summary>
    Sitting = 2,

    /// <summary>The character leans.</summary>
    Leaning = 3,

    /// <summary>The character hangs.</summary>
    Hanging = 4,
}

// <copyright file="ItemRequirementKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// What an item requires from a character.
/// </summary>
public enum ItemRequirementKind
{
    /// <summary>Anything without a formula. It is required as it is stored.</summary>
    Other,

    /// <summary>The level.</summary>
    Level,

    /// <summary>The total strength.</summary>
    Strength,

    /// <summary>The total agility.</summary>
    Agility,

    /// <summary>The total vitality.</summary>
    Vitality,

    /// <summary>The total energy.</summary>
    Energy,

    /// <summary>The total leadership.</summary>
    Leadership,
}

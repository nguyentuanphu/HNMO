// <copyright file="DamageType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The kinds of damage of a skill.
/// </summary>
public enum DamageType
{
    /// <summary>No damage type.</summary>
    None = -1,

    /// <summary>Physical damage.</summary>
    Physical = 0,

    /// <summary>Wizardry damage.</summary>
    Wizardry = 1,

    /// <summary>Curse damage.</summary>
    Curse = 2,

    /// <summary>Fenrir damage.</summary>
    Fenrir = 4,
}

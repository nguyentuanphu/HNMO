// <copyright file="ExperienceType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

/// <summary>
/// The type of gained experience.
/// </summary>
public enum ExperienceType : byte
{
    /// <summary>Undefined.</summary>
    Undefined,

    /// <summary>Normal experience.</summary>
    Normal,

    /// <summary>Master experience.</summary>
    Master,

    /// <summary>The maximum level is reached.</summary>
    MaxLevelReached,

    /// <summary>The maximum master level is reached.</summary>
    MaxMasterLevelReached,

    /// <summary>The level of the monster is too low for master experience.</summary>
    MonsterLevelTooLowForMasterExperience,
}

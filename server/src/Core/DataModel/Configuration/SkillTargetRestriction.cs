// <copyright file="SkillTargetRestriction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The restrictions of the target of a skill.
/// </summary>
public enum SkillTargetRestriction
{
    /// <summary>Not defined.</summary>
    Undefined = 0,

    /// <summary>Restricted to oneself.</summary>
    Self = 1,

    /// <summary>Restricted to the party.</summary>
    Party = 2,

    /// <summary>Restricted to players.</summary>
    Player = 3,
}

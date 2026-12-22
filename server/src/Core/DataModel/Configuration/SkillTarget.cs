// <copyright file="SkillTarget.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The targets of a skill.
/// </summary>
public enum SkillTarget
{
    /// <summary>Not defined.</summary>
    Undefined = 0,

    /// <summary>An explicit target.</summary>
    Explicit = 1,

    /// <summary>Implicitly the party.</summary>
    ImplicitParty = 2,

    /// <summary>Implicitly the players in range.</summary>
    ImplicitPlayersInRange = 3,

    /// <summary>Implicitly the NPCs in range.</summary>
    ImplicitNpcsInRange = 4,

    /// <summary>Implicitly all in range.</summary>
    ImplicitAllInRange = 5,

    /// <summary>An explicit target, with implicit ones in range.</summary>
    ExplicitWithImplicitInRange = 6,

    /// <summary>Implicitly the player.</summary>
    ImplicitPlayer = 7,
}

// <copyright file="SkillType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The types of skills.
/// </summary>
public enum SkillType
{
    /// <summary>A direct hit.</summary>
    DirectHit = 0,

    /// <summary>A special skill of the castle siege.</summary>
    CastleSiegeSpecial = 1,

    /// <summary>A skill of the castle siege.</summary>
    CastleSiegeSkill = 2,

    /// <summary>An area skill with automatic hits.</summary>
    AreaSkillAutomaticHits = 3,

    /// <summary>An area skill with explicit hits.</summary>
    AreaSkillExplicitHits = 4,

    /// <summary>An area skill with an explicit target.</summary>
    AreaSkillExplicitTarget = 5,

    /// <summary>A buff.</summary>
    Buff = 10,

    /// <summary>A regeneration.</summary>
    Regeneration = 11,

    /// <summary>A passive boost.</summary>
    PassiveBoost = 20,

    /// <summary>Summons a monster.</summary>
    SummonMonster = 30,

    /// <summary>Any other skill.</summary>
    Other = 40,
}

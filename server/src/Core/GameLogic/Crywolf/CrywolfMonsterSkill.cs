// <copyright file="CrywolfMonsterSkill.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

/// <summary>A skill which a monster of the army sometimes uses in place of its usual attack.</summary>
/// <remarks>Unconfirmed: the names. Without the real numbers there is none by default.</remarks>
public class CrywolfMonsterSkill
{
    /// <summary>Gets or sets the number of the monster.</summary>
    public short MonsterNumber { get; set; }

    /// <summary>Gets or sets the number of the skill for the client.</summary>
    public short SkillNumber { get; set; }

    /// <summary>Gets or sets the chance in percent.</summary>
    public int Chance { get; set; }
}

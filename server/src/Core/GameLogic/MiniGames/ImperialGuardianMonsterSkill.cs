// <copyright file="ImperialGuardianMonsterSkill.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>A skill which a monster of the Imperial Guardian uses instead of its usual attack.</summary>
public class ImperialGuardianMonsterSkill
{
    /// <summary>Gets or sets the number of the monster.</summary>
    public short MonsterNumber { get; set; }

    /// <summary>Gets or sets the number of the skill, which the client shows.</summary>
    public short SkillNumber { get; set; }

    /// <summary>Gets or sets how far away players are hit; with 0 only the target is.</summary>
    public int Radius { get; set; }

    /// <summary>Gets or sets a value indicating whether the monster is in the middle, and not the target.</summary>
    public bool IsAroundMonster { get; set; }

    /// <summary>Gets or sets the chance in percent to stun each player who is hit.</summary>
    public int StunChance { get; set; }

    /// <summary>Gets or sets how long somebody is stunned.</summary>
    public TimeSpan StunDuration { get; set; }
}

// <copyright file="CrywolfMonsterSkill.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

/// <summary>A skill which a monster of the army uses in place of its usual attack. Each chance is drawn for each player who was hit.</summary>
public class CrywolfMonsterSkill
{
    /// <summary>Gets or sets the number of the monster.</summary>
    public short MonsterNumber { get; set; }

    /// <summary>Gets or sets the number of the skill for the client.</summary>
    public short SkillNumber { get; set; }

    /// <summary>Gets or sets how far away from the monster players are hit; with 0 it hits only its target.</summary>
    public int Radius { get; set; }

    /// <summary>Gets or sets the chance to push a player away, in percent.</summary>
    public int PushChance { get; set; }

    /// <summary>Gets or sets the chance to stun a player, in percent.</summary>
    public int StunChance { get; set; }

    /// <summary>Gets or sets the chance to take the effect of a greater defence away, in percent.</summary>
    public int RemoveDefenseChance { get; set; }

    /// <summary>Gets or sets the chance to take half of the mana, in percent.</summary>
    public int HalveManaChance { get; set; }

    /// <summary>Gets or sets the chance to take half of the ability points, in percent.</summary>
    public int HalveAbilityChance { get; set; }
}

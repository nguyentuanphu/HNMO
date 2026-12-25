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

    /// <summary>Gets or sets how far a player is pushed.</summary>
    public int PushDistance { get; set; } = 3;

    /// <summary>Gets or sets the chance to stun a player, in percent.</summary>
    public int StunChance { get; set; }

    /// <summary>Gets or sets how long a player is stunned.</summary>
    public TimeSpan StunDuration { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>Gets or sets the number of the effect which a player can lose.</summary>
    public short RemovedMagicEffectNumber { get; set; }

    /// <summary>Gets or sets the chance to take that effect away, in percent.</summary>
    public int RemoveEffectChance { get; set; }

    /// <summary>Gets or sets the chance to take a part of the mana, in percent.</summary>
    public int ManaDecreaseChance { get; set; }

    /// <summary>Gets or sets the chance to take a part of the ability points, in percent.</summary>
    public int AbilityDecreaseChance { get; set; }

    /// <summary>Gets or sets the size of that part, in percent.</summary>
    public int DecreasePercentage { get; set; } = 50;
}

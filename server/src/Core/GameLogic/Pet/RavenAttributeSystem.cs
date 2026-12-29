// <copyright file="RavenAttributeSystem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Pet;

using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Combat;

/// <summary>The strength of a dark raven. It follows from its level and from the leadership and the scepter of its owner.</summary>
/// <remarks>
/// The text of the specification and its vectors differ. Here the vectors count: a scepter raises the damage, the attack rate grows by 16 in 15 levels,
/// and three of ten attacks are critical. Unconfirmed: the bonus of the owner is added to this chance; the chance for excellent damage
/// is divided by 1.5, as in the text; whatever isn't named here has no effect for a raven.
/// </remarks>
/// <param name="owner">The attributes of the owner.</param>
public sealed class RavenAttributeSystem(IAttributeSystem owner) : ICombatAttributes
{
    private const float CriticalDamageChance = 0.3f;
    private const float ExcellentDivisor = 1.5f;
    private const int SlowestAttack = 1500;
    private const int FastestAttack = 100;

    /// <summary>Gets the attack speed.</summary>
    public float AttackSpeed => 20 + (4 * this.Level / 5) + ((int)owner[Stats.TotalLeadership] / 50) + owner[Stats.RavenAttackSpeed];

    /// <summary>Gets the time from one attack to the next one.</summary>
    public TimeSpan AttackDelay => TimeSpan.FromMilliseconds(Math.Max(FastestAttack, SlowestAttack - (int)(this.AttackSpeed * 10)));

    private int Level => (int)owner[Stats.RavenLevel];

    /// <inheritdoc />
    public float this[CombatAttribute attribute] => attribute switch
    {
        CombatAttribute.MinimumPhysBaseDmg => this.GetDamage(180, 8),
        CombatAttribute.MaximumPhysBaseDmg => this.GetDamage(200, 4),
        CombatAttribute.AttackRatePvm or CombatAttribute.AttackRatePvp => 1000 + (this.Level * 16 / 15f),
        CombatAttribute.CriticalDamageChance => CriticalDamageChance + owner[Stats.RavenCriticalDamageChance],
        CombatAttribute.ExcellentDamageChance => owner[Stats.RavenExcDamageChance] / ExcellentDivisor,
        CombatAttribute.DoubleDamageChance => owner[Stats.RavenDoubleDamageChance],
        CombatAttribute.DefenseIgnoreChance => owner[Stats.RavenDefenseIgnoreChance],
        CombatAttribute.RavenBonusDamage => owner[Stats.RavenBonusDamage],
        CombatAttribute.Level => owner[Stats.Level],
        CombatAttribute.TotalLevel => owner[Stats.TotalLevel],
        CombatAttribute.AttackDamageIncrease or CombatAttribute.SkillMultiplier => 1,
        _ => 0,
    };

    private float GetDamage(int start, int leadershipDivisor)
        => (start + (15 * this.Level) + ((int)owner[Stats.TotalLeadership] / leadershipDivisor))
            * (1 + (owner[Stats.ScepterRise] / 100))
            * (1 + owner[Stats.RavenAttackDamageIncrease]);
}

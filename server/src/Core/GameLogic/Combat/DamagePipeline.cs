// <copyright file="DamagePipeline.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;

/// <summary>
/// Calculates the damage of one attack which hits, step by step.
/// </summary>
/// <remarks>
/// The order of the steps and draws is fixed, and so is the number type of every product:
/// a product of <c>float</c> and one of <c>double</c> can differ when the decimals are cut off.
/// </remarks>
internal sealed class DamagePipeline
{
    private const double DuelFactor = 0.6;
    private const double ExcellentFactor = 1.2;
    private const double WeakAttackFactor = 0.3;
    private const double DinorantFactor = 1.3;
    private const double NormalPetHitDivisor = 1.5;
    private const float BlessFactor = 1.2f;
    private const float StrongestSoulBarrier = 0.9f;

    private readonly Attack _attack;
    private readonly IRandomizer _random;
    private readonly ICombatAttributes _attacker;
    private readonly ICombatAttributes _defender;
    private readonly bool _isPvp;
    private readonly bool _isPet;
    private readonly DamageType _damageType;
    private int _damage;
    private DamageAttributes _attributes;

    /// <summary>
    /// Initializes a new instance of the <see cref="DamagePipeline"/> class.
    /// </summary>
    /// <param name="attack">The attack.</param>
    /// <param name="random">The random source.</param>
    public DamagePipeline(Attack attack, IRandomizer random)
    {
        this._attack = attack;
        this._random = random;
        this._attacker = attack.Attacker.Attributes;
        this._defender = attack.Defender.Attributes;
        this._isPvp = attack.IsPvp;
        this._isPet = attack.Attacker.Kind == CombatantKind.Pet;
        this._damageType = attack.Skill?.DamageType ?? DamageType.Physical;
    }

    /// <summary>Calculates the damage.</summary>
    /// <returns>The damage.</returns>
    public DamageOutcome Run()
    {
        // All three are always rolled, also when the result of an earlier one makes a later one meaningless.
        var isCritical = this.Roll(this._attacker[CombatAttribute.CriticalDamageChance] + this.UnlessPvp(CombatAttribute.CriticalDamageChancePvm));
        var isExcellent = this.Roll(this._attacker[CombatAttribute.ExcellentDamageChance]);
        var isIgnoringDefense = this.Roll(this._attacker[CombatAttribute.DefenseIgnoreChance]);

        var defense = isIgnoringDefense ? 0 : this.GetDefense();
        this._attributes |= isIgnoringDefense ? DamageAttributes.IgnoreDefense : DamageAttributes.Undefined;
        this._attributes |= isExcellent ? DamageAttributes.Excellent : isCritical ? DamageAttributes.Critical : DamageAttributes.Undefined;

        var range = BaseDamage.Get(this._attacker, this._attack.Skill, this._isPvp);
        if (this._damageType == DamageType.Physical)
        {
            this.HitPhysically(range, defense);
        }
        else
        {
            this.HitMagically(range, defense);
        }

        this.ApplyBuffsAndArmor();
        this._damage = Math.Max(this._damage, this.GetSmallestDamage());
        var petDamage = this._damage;

        this.ApplyMultipliers();
        var manaToll = this.ApplySoulBarrier();
        this._damage += (int)this._attacker[CombatAttribute.FinalDamageBonus];
        var elementalDamage = this.AddElementalDamage();
        this.ApplyPvpBonus();
        if (this._damage > 0)
        {
            this.ApplyComboAndDoubleDamage();
        }

        foreach (var adjustment in this._attack.Adjustments)
        {
            this._damage = adjustment.Adjust(this._damage, this._attack);
        }

        this._damage = Math.Max(0, this._damage);
        return new(this._damage, this._attributes, petDamage, manaToll, elementalDamage);
    }

    private int GetDefense()
    {
        var defense = this._defender[this._isPvp ? CombatAttribute.DefensePvp : CombatAttribute.DefensePvm];
        var decrement = this._defender[CombatAttribute.DefenseDecrement];
        return Math.Max(0, (int)((defense + this._defender[CombatAttribute.GreaterDefenseBonus]) * decrement));
    }

    private void HitPhysically(DamageRange range, int defense)
    {
        var maximumBonus = this._attacker[CombatAttribute.BerserkerMaxPhysDmgBonus];
        var strongBonus = (int)(this._attacker[CombatAttribute.CriticalDamageBonus] + maximumBonus);
        if (this.Is(DamageAttributes.Excellent))
        {
            this._damage = (int)((range.Max * ExcellentFactor) + this.GetExcellentBonus()) + strongBonus;
        }
        else if (this.Is(DamageAttributes.Critical))
        {
            this._damage = range.Max + strongBonus;
        }
        else
        {
            this._damage = this.RollDamage(range.Add(this._attacker[CombatAttribute.BerserkerMinPhysDmgBonus], maximumBonus));
        }

        if (this.HasAttackerAny(CombatAttribute.HasDoubleWield))
        {
            this._damage += this._damage;
        }

        this.SubtractDefense(defense);
        this._damage += WeaponBonuses.GetEarly(this._attacker);
        if (this.HasAttackerAny(CombatAttribute.IsTwoHandedWeaponEquipped))
        {
            this._damage += (int)(this._damage * this._attacker[CombatAttribute.TwoHandedWeaponDamageIncrease]);
        }

        if (this._isPet)
        {
            this._damage += (int)this._attacker[CombatAttribute.RavenBonusDamage];
            if (!this.Is(DamageAttributes.Excellent) && !this.Is(DamageAttributes.Critical))
            {
                this._damage = (int)(this._damage / NormalPetHitDivisor);
            }
        }
    }

    private void HitMagically(DamageRange range, int defense)
    {
        this._damage = this.Is(DamageAttributes.Excellent) || this.Is(DamageAttributes.Critical) ? range.Max : this.RollDamage(range);
        this.SubtractDefense(defense);
        if (this.Is(DamageAttributes.Excellent))
        {
            this._damage = (int)((this._damage * ExcellentFactor) + this.GetExcellentBonus());
        }
        else if (this.Is(DamageAttributes.Critical))
        {
            this._damage += (int)this._attacker[CombatAttribute.CriticalDamageBonus];
        }
    }

    private void SubtractDefense(int defense)
    {
        this._damage = (int)((this._damage * (this._isPvp && this._attack.IsDuel ? DuelFactor : 1.0)) - defense);
    }

    private void ApplyBuffsAndArmor()
    {
        this._damage += (int)this._attacker[CombatAttribute.GreaterDamageBonus];
        if (this._damageType == DamageType.Physical)
        {
            this._damage -= (int)(this._damage * this._attacker[CombatAttribute.WeaknessPhysDmgDecrement]);
            this._damage += WeaponBonuses.GetLate(this._attacker) + (int)this._attacker[CombatAttribute.MasterSkillPhysBonusDmg];
        }

        if (!this._isPvp && HitChance.GetDefenseRatePvm(this._defender) > this._attacker[CombatAttribute.AttackRatePvm])
        {
            this._damage = (int)(this._damage * WeakAttackFactor);
        }

        this._damage -= (int)(this._damage * this._defender[CombatAttribute.ArmorDamageDecrease]);
    }

    private int GetSmallestDamage()
    {
        var level = this._attack.Attacker switch
        {
            { Kind: CombatantKind.Player } => this._attacker[CombatAttribute.TotalLevel],
            { Kind: CombatantKind.Pet, Owner: { } owner } => owner.Attributes[CombatAttribute.Level],
            _ => this._attacker[CombatAttribute.Level],
        };
        return Math.Max(1, (int)level / 10);
    }

    private void ApplyMultipliers()
    {
        this._damage = (int)(this._damage * this._attacker[CombatAttribute.AttackDamageIncrease]);
        if (this._attack.Defender.Kind == CombatantKind.SiegeStructure && this._attack.AttackingPlayer?.HasEffect(EffectRules.PotionOfBless) is true)
        {
            this._damage = (int)(this._damage * BlessFactor);
        }

        var receiveDecrement = this._defender[CombatAttribute.DamageReceiveDecrement];
        if (receiveDecrement <= 0f)
        {
            this._damage = 0;
        }
        else if (this._damage > 1)
        {
            this._damage = (int)(this._damage * receiveDecrement);
        }

        if (this._attack.Skill is { } skill)
        {
            this._damage += (int)(skill.Attributes?[CombatAttribute.SkillFinalDamageBonus] ?? 0);
            this._damage = (int)((this._damage * this.GetSkillMultiplier(skill)) * this._attack.DamageFactor);
        }
        else if (this.HasAttackerAny(CombatAttribute.IsDinorantEquipped))
        {
            this._damage = (int)(this._damage * DinorantFactor);
        }
    }

    private float GetSkillMultiplier(AttackSkill skill)
    {
        if (!this._isPvp && skill.Attributes?[CombatAttribute.SkillFinalMultiplierPvm] is > 0 and var multiplierPvm)
        {
            return multiplierPvm;
        }

        return skill.Attributes?[CombatAttribute.SkillFinalMultiplier] is > 0 and var multiplier
            ? multiplier
            : this._attacker[CombatAttribute.SkillMultiplier];
    }

    private float ApplySoulBarrier()
    {
        var toll = this._defender[CombatAttribute.SoulBarrierManaTollPerHit];
        if (!(toll > 0 && this._defender[CombatAttribute.CurrentMana] > toll))
        {
            return 0;
        }

        var reduction = Math.Clamp(this._defender[CombatAttribute.SoulBarrierReceiveDecrement], 0f, StrongestSoulBarrier);
        this._damage -= (int)(this._damage * reduction);
        return toll;
    }

    private int AddElementalDamage()
    {
        if (this._attack is not { Realm: RealmKind.SeasonNine, Attacker.Kind: CombatantKind.Player, Pentagrams: { IsEnabled: true } pentagrams })
        {
            return 0;
        }

        var elementalDamage = ElementalDamage.Get(pentagrams, this._isPvp);
        this._damage += elementalDamage;
        return elementalDamage;
    }

    private void ApplyPvpBonus()
    {
        if (!this._isPvp || this._isPet)
        {
            return;
        }

        this._damage += (int)this._attacker[CombatAttribute.FinalDamageIncreasePvp] + WeaponBonuses.GetPvp(this._attacker);
        if (this._attack.IsInChaosCastle)
        {
            this._damage /= 2;
        }
    }

    private void ApplyComboAndDoubleDamage()
    {
        if (this._attack.IsCombo)
        {
            this._damage += (int)this._attacker[CombatAttribute.ComboBonus];
            this._damage = (int)(this._damage * (1 + this._attacker[CombatAttribute.ComboDamageIncrease]));
            this._attributes |= DamageAttributes.Combo;
        }

        if (this.Roll(this._attacker[CombatAttribute.DoubleDamageChance]))
        {
            this._damage *= 2;
            this._attributes |= DamageAttributes.Double;
        }

        if (this._isPvp && this._attack.IsInChaosCastle && this._defender[CombatAttribute.MaximumShield] == 0)
        {
            this._damage /= 2;
        }
    }

    private int RollDamage(DamageRange range) => range.Max <= range.Min ? range.Min : this._random.NextInt(range.Min, range.Max);

    private bool Roll(float chance) => this._random.NextRandomBool((double)chance);

    private bool Is(DamageAttributes attribute) => (this._attributes & attribute) != 0;

    private bool HasAttackerAny(CombatAttribute attribute) => this._attacker[attribute] > 0;

    private float GetExcellentBonus() => this._attacker[CombatAttribute.ExcellentDamageBonus] + this.UnlessPvp(CombatAttribute.ExcellentDamageBonusPvm);

    private float UnlessPvp(CombatAttribute attribute) => this._isPvp ? 0 : this._attacker[attribute];
}

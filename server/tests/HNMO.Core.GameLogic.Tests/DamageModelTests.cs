// <copyright file="DamageModelTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using static HNMO.GameLogic.CombatAttribute;

/// <summary>
/// Compares whole attacks with a plain model, which writes the rules down one after the other.
/// </summary>
[TestFixture]
internal class DamageModelTests
{
    private static readonly CombatAttribute[] Chances =
    [
        CriticalDamageChance, CriticalDamageChancePvm, ExcellentDamageChance, DefenseIgnoreChance, DoubleDamageChance, ShieldBypassChance,
        HitShockChance, DragonSlasherShieldDamageChance,
    ];

    private static readonly CombatAttribute[] Factors =
    [
        WizardryAttackDamageIncrease, CurseAttackDamageIncrease, SkillMultiplier, SkillBaseMultiplier, SkillFinalMultiplier, SkillFinalMultiplierPvm,
        AttackDamageIncrease, WeaknessPhysDmgDecrement, ComboDamageIncrease, TwoHandedWeaponDamageIncrease, DefenseDecrement, ArmorDamageDecrease,
        DamageReceiveDecrement, SoulBarrierReceiveDecrement, ShieldRatio, ShieldRateIncrease, ShieldDecreaseRateIncrease, DragonSlasherShieldDamageRate,
    ];

    private static readonly CombatAttribute[] Flags =
    [
        HasDoubleWield, IsTwoHandedWeaponEquipped, IsBowEquipped, IsCrossBowEquipped, IsTwoHandedSwordEquipped, IsOneHandedSwordEquipped, IsMaceEquipped,
        IsSpearEquipped, IsScepterEquipped, IsGloveWeaponEquipped, IsTwoHandedStaffEquipped, IsStickEquipped, IsUniriaEquipped, IsDinorantEquipped, IsHorseEquipped,
    ];

    private static readonly float[] UsualFactors = [0f, 0.03f, 0.1f, 0.7f, 0.9f, 1f, 1f, 1.1f, 1.15f, 1.5f, 2f];

    [TestCase(RealmKind.SeasonSix, 21)]
    [TestCase(RealmKind.SeasonNine, 22)]
    [TestCase(RealmKind.Arena, 23)]
    [TestCase(RealmKind.Classic, 24)]
    public void RandomAttacksFollowTheModel(RealmKind realm, int seed)
    {
        var input = new Random(seed);
        var misses = 0;
        var seen = DamageAttributes.Undefined;
        for (var round = 0; round < 40_000; round++)
        {
            var attack = CreateAttack(input, realm);
            var actualDraws = new RecordingRandomSource(round);
            var modelDraws = new RecordingRandomSource(round);

            var actual = DamageCalculator.CalculateHit(attack, actualDraws);
            var expected = RunModel(attack, modelDraws);

            Assert.That(actualDraws.Draws, Is.EqualTo(modelDraws.Draws), $"Draws of round {round}");
            Assert.That(actual, Is.EqualTo(expected), $"Round {round}");
            misses += actual == default ? 1 : 0;
            seen |= actual.Hit.Attributes;
        }

        Assert.That(misses, Is.InRange(1000, 39_000));
        Assert.That((int)seen, Is.EqualTo(31), "Every kind of hit must occur.");
    }

    private static Attack CreateAttack(Random input, RealmKind realm)
    {
        var player = new TestCombatant(CombatantKind.Player, CreateAttributes(input)) { Effects = { EffectRules.PotionOfBless } };
        var attacker = input.Next(4) switch
        {
            0 => new TestCombatant(CombatantKind.Monster, CreateAttributes(input)),
            1 => TestCombatant.Pet(player, CreateAttributes(input)),
            _ => player,
        };
        var defenderKind = input.Next(5) switch
        {
            0 => CombatantKind.SiegeStructure,
            1 => CombatantKind.Monster,
            _ => CombatantKind.Player,
        };
        var defender = new TestCombatant(defenderKind, CreateAttributes(input));
        defender.RealmView = new RealmAttributes(realm, defender.Values, 115, 125);
        attacker.RealmView = new RealmAttributes(realm, attacker.Values, 115, 125);
        var resistance = input.Next(3) == 0 ? (CombatAttribute?)null : IceResistance + input.Next(7);
        var skill = new AttackSkill((DamageType)input.Next(4), input.Next(300))
        {
            ElementalModifier = resistance,
            MasterValues = Enumerable.Range(0, input.Next(3)).Select(_ => input.NextSingle() * 20).ToArray(),
            Attributes = input.Next(2) == 0 ? null : CreateAttributes(input),
        };
        return new(realm, attacker, defender, input.Next(5) == 0 ? null : skill)
        {
            IsCombo = input.Next(3) == 0,
            IsDuel = input.Next(3) == 0,
            IsInChaosCastle = input.Next(3) == 0,
            DamageFactor = input.Next(2) == 0 ? 1.0 : input.NextDouble() * 2,
        };
    }

    private static TestAttributes CreateAttributes(Random input)
    {
        var attributes = new TestAttributes();
        var scale = input.Next(20) == 0 ? 2_000_000 : 300;
        foreach (var attribute in Enum.GetValues<CombatAttribute>())
        {
            attributes[attribute] = input.Next(3) switch
            {
                0 => 0,
                1 => input.Next(scale),
                _ => input.NextSingle() * scale,
            };
        }

        foreach (var chance in Chances)
        {
            attributes[chance] = input.Next(3) == 0 ? 0 : input.NextSingle() * 0.7f;
        }

        foreach (var factor in Factors)
        {
            attributes[factor] = UsualFactors[input.Next(UsualFactors.Length)];
        }

        foreach (var flag in Flags)
        {
            attributes[flag] = input.Next(4) == 0 ? 1 : 0;
        }

        // Most attacks hit.
        attributes[AttackRatePvm] = 100 + input.Next(500);
        attributes[AttackRatePvp] = 300 + input.Next(500);
        attributes[MaximumShield] = input.Next(3) == 0 ? 0 : 500;
        return attributes;
    }

    private static HitResult RunModel(Attack attack, IRandomizer random)
    {
        var a = attack.Attacker.Attributes;
        var d = attack.Defender.Attributes;
        var fromPlayer = attack.Attacker.Kind == CombatantKind.Player;
        var fromPet = attack.Attacker.Kind == CombatantKind.Pet;
        var toPlayer = attack.Defender.Kind == CombatantKind.Player;
        var pvp = toPlayer && (fromPlayer || fromPet);
        if (!random.NextRandomBool((double)HitChance.Get(attack.Attacker, attack.Defender)))
        {
            return default;
        }

        // Rolls and defense.
        var critical = random.NextRandomBool((double)(pvp ? a[CriticalDamageChance] : a[CriticalDamageChance] + a[CriticalDamageChancePvm]));
        var excellent = random.NextRandomBool((double)a[ExcellentDamageChance]);
        var ignored = random.NextRandomBool((double)a[DefenseIgnoreChance]);
        var defenseSum = (pvp ? d[DefensePvp] : d[DefensePvm]) + d[GreaterDefenseBonus];
        var defense = ignored ? 0 : Math.Max(0, (int)(defenseSum * d[DefenseDecrement]));
        var flags = ignored ? DamageAttributes.IgnoreDefense : 0;

        // Skill and weapon.
        int low = 0, high = 0;
        var type = DamageType.Physical;
        var summoner = false;
        var s = attack.Skill?.Attributes ?? new TestAttributes();
        if (attack.Skill is { } skill)
        {
            type = skill.DamageType;
            summoner = a[MinimumCurseBaseDmg] > 0 && type != DamageType.Fenrir;
            low = skill.AttackDamage;
            foreach (var value in skill.MasterValues)
            {
                low += (int)value;
            }

            high = low + (low / 2);
            var elemental = skill.ElementalModifier switch
            {
                IceResistance => (int)a[IceDamageBonus],
                PoisonResistance => (int)a[PoisonDamageBonus],
                LightningResistance => (int)a[LightningDamageBonus],
                FireResistance => (int)a[FireDamageBonus],
                EarthResistance => (int)a[EarthDamageBonus],
                WindResistance => (int)a[WindDamageBonus],
                WaterResistance => (int)a[WaterDamageBonus],
                _ => 0,
            };
            var both = elemental + (summoner || type == DamageType.Fenrir ? 0 : (int)a[SkillDamageBonus]) + (int)s[SkillBaseDamageBonus];
            low += both;
            high += both;
            if (s[SkillBaseMultiplier] > 0)
            {
                low = (int)(low * s[SkillBaseMultiplier]);
                high = (int)(high * s[SkillBaseMultiplier]);
            }

            if (type == DamageType.Physical && a[HasDoubleWield] > 0)
            {
                low /= 2;
                high /= 2;
            }

            if (summoner)
            {
                low += (int)(a[WizardryAndCurseBaseDmgBonus] + a[MinWizardryAndCurseDmgBonus]);
                high += (int)(a[WizardryAndCurseBaseDmgBonus] + a[MaxWizardryAndCurseDmgBonus]);
                low += type == DamageType.Wizardry ? (int)a[BerserkerMinWizDmgBonus] : type == DamageType.Curse ? (int)a[BerserkerMinCurseDmgBonus] : 0;
                high += type == DamageType.Wizardry ? (int)a[BerserkerMaxWizDmgBonus] : type == DamageType.Curse ? (int)a[BerserkerMaxCurseDmgBonus] : 0;
            }
        }

        switch (type)
        {
            case DamageType.Wizardry:
                low = (int)((a[MinimumWizBaseDmg] + low) * a[WizardryAttackDamageIncrease]);
                high = (int)((a[MaximumWizBaseDmg] + high) * a[WizardryAttackDamageIncrease]);
                break;
            case DamageType.Curse:
                low = (int)((a[MinimumCurseBaseDmg] + low) * a[CurseAttackDamageIncrease]);
                high = (int)((a[MaximumCurseBaseDmg] + high) * a[CurseAttackDamageIncrease]);
                break;
            case DamageType.Fenrir:
                low += (int)a[FenrirBaseDmg];
                high += (int)a[FenrirBaseDmg];
                break;
            default:
                low += (int)a[MinimumPhysBaseDmg];
                high += (int)a[MaximumPhysBaseDmg];
                break;
        }

        low += summoner ? (int)a[SkillDamageBonus] : 0;
        high += summoner ? (int)a[SkillDamageBonus] : 0;
        if (!pvp)
        {
            var bonus = a[BaseDamageBonusPvm] + (attack.Skill is null ? 0f : a[SkillDamageBonusPvm]);
            low += (int)bonus;
            high += (int)(bonus + a[BaseMaxDamageBonusPvm]);
        }

        // The roll and the defense.
        var duel = pvp && attack.IsDuel ? 0.6 : 1.0;
        var excellentBonus = a[ExcellentDamageBonus] + (pvp ? 0f : a[ExcellentDamageBonusPvm]);
        flags |= excellent ? DamageAttributes.Excellent : critical ? DamageAttributes.Critical : 0;
        int damage;
        if (type == DamageType.Physical)
        {
            var special = (int)(a[CriticalDamageBonus] + a[BerserkerMaxPhysDmgBonus]);
            if (excellent)
            {
                damage = (int)((high * 1.2) + excellentBonus) + special;
            }
            else if (critical)
            {
                damage = high + special;
            }
            else
            {
                low += (int)a[BerserkerMinPhysDmgBonus];
                high += (int)a[BerserkerMaxPhysDmgBonus];
                damage = high <= low ? low : random.NextInt(low, high);
            }

            damage = a[HasDoubleWield] > 0 ? 2 * damage : damage;
            damage = (int)((damage * duel) - defense);
            damage += a[IsBowEquipped] > 0 ? (int)a[BowStrBonusDamage]
                : a[IsCrossBowEquipped] > 0 ? (int)a[CrossBowStrBonusDamage]
                : a[IsTwoHandedSwordEquipped] > 0 ? (int)a[TwoHandedSwordStrBonusDamage] : 0;
            damage += a[IsTwoHandedWeaponEquipped] > 0 ? (int)(damage * a[TwoHandedWeaponDamageIncrease]) : 0;
            if (fromPet)
            {
                damage += (int)a[RavenBonusDamage];
                damage = excellent || critical ? damage : (int)(damage / 1.5);
            }
        }
        else if (excellent)
        {
            damage = (int)((high * duel) - defense);
            damage = (int)((damage * 1.2) + excellentBonus);
        }
        else if (critical)
        {
            damage = (int)((high * duel) - defense) + (int)a[CriticalDamageBonus];
        }
        else
        {
            damage = high <= low ? low : random.NextInt(low, high);
            damage = (int)((damage * duel) - defense);
        }

        // Buffs and the smallest damage.
        damage += (int)a[GreaterDamageBonus];
        if (type == DamageType.Physical)
        {
            damage -= (int)(damage * a[WeaknessPhysDmgDecrement]);
            var (sword, mace) = (a[IsOneHandedSwordEquipped] > 0, a[IsMaceEquipped] > 0);
            damage += a[IsSpearEquipped] > 0 ? (int)a[SpearBonusDamage]
                : a[IsScepterEquipped] > 0 ? (int)a[ScepterStrBonusDamage]
                : a[IsGloveWeaponEquipped] > 0 ? (int)a[GloveWeaponBonusDamage]
                : sword && mace ? (int)((a[OneHandedSwordBonusDamage] + a[MaceBonusDamage]) / 2)
                : sword ? (int)a[OneHandedSwordBonusDamage]
                : mace ? (int)a[MaceBonusDamage] : 0;
            damage += (int)a[MasterSkillPhysBonusDmg];
        }

        if (!pvp && d[DefenseRatePvm] + d[IncreaseBlockBonus] > a[AttackRatePvm])
        {
            damage = (int)(damage * 0.3);
        }

        damage -= (int)(damage * d[ArmorDamageDecrease]);
        var level = fromPlayer ? a[TotalLevel] : fromPet ? attack.Attacker.Owner!.Attributes[Level] : a[Level];
        var floor = Math.Max(1, (int)level / 10);
        damage = damage < floor ? floor : damage;
        var wear = damage;

        // Multipliers.
        damage = (int)(damage * a[AttackDamageIncrease]);
        if (attack.Defender.Kind == CombatantKind.SiegeStructure && (fromPlayer || fromPet))
        {
            damage = (int)(damage * 1.2f);
        }

        damage = d[DamageReceiveDecrement] <= 0f ? 0 : damage > 1 ? (int)(damage * d[DamageReceiveDecrement]) : damage;
        if (attack.Skill is not null)
        {
            var multiplier = !pvp && s[SkillFinalMultiplierPvm] > 0 ? s[SkillFinalMultiplierPvm]
                : s[SkillFinalMultiplier] > 0 ? s[SkillFinalMultiplier] : a[SkillMultiplier];
            damage += (int)s[SkillFinalDamageBonus];
            damage = (int)((double)(float)(damage * multiplier) * attack.DamageFactor);
        }
        else if (a[IsDinorantEquipped] > 0)
        {
            damage = (int)(damage * 1.3);
        }

        var toll = 0f;
        if (d[SoulBarrierManaTollPerHit] > 0 && d[CurrentMana] > d[SoulBarrierManaTollPerHit])
        {
            toll = d[SoulBarrierManaTollPerHit];
            damage -= (int)(damage * Math.Min(0.9f, Math.Max(0f, d[SoulBarrierReceiveDecrement])));
        }

        damage += (int)a[FinalDamageBonus];
        if (pvp && !fromPet)
        {
            damage += (int)a[FinalDamageIncreasePvp];
            damage += a[IsTwoHandedSwordEquipped] > 0 ? (int)a[TwoHandedSwordMasteryBonusDamage]
                : a[IsTwoHandedStaffEquipped] > 0 ? (int)a[TwoHandedStaffMasteryBonusDamage]
                : a[IsCrossBowEquipped] > 0 ? (int)a[CrossBowMasteryBonusDamage]
                : a[IsStickEquipped] > 0 ? (int)a[StickMasteryBonusDamage]
                : a[IsScepterEquipped] > 0 ? (int)a[ScepterMasteryBonusDamage] : 0;
            damage /= attack.IsInChaosCastle ? 2 : 1;
        }

        if (damage > 0)
        {
            if (attack.IsCombo)
            {
                damage += (int)a[ComboBonus];
                damage = (int)(damage * (1 + a[ComboDamageIncrease]));
                flags |= DamageAttributes.Combo;
            }

            if (random.NextRandomBool((double)a[DoubleDamageChance]))
            {
                damage *= 2;
                flags |= DamageAttributes.Double;
            }

            damage /= pvp && attack.IsInChaosCastle && d[MaximumShield] == 0 ? 2 : 1;
        }

        // The split.
        var total = (uint)damage;
        var rides = d[IsUniriaEquipped] > 0 || d[IsDinorantEquipped] > 0 || d[IsHorseEquipped] > 0;
        var shock = toPlayer && !rides && total >= d[HitShockDamageThreshold] && random.NextRandomBool((double)d[HitShockChance]);
        if (attack.Skill?.Attributes is not null && random.NextRandomBool((double)s[DragonSlasherShieldDamageChance]))
        {
            return new(new(total, (uint)(d[CurrentShield] * s[DragonSlasherShieldDamageRate]), flags, toll, wear), shock);
        }

        if (random.NextRandomBool((double)a[ShieldBypassChance]) || !(fromPlayer || fromPet) || d[CurrentShield] < 1)
        {
            return new(new(total, 0, flags, toll, wear), shock);
        }

        var share = Math.Clamp(d[ShieldRatio] - a[ShieldDecreaseRateIncrease], 0f, 1f);
        return new(new((uint)(total * (1 - share)), (uint)(total * share), flags, toll, wear), shock);
    }
}

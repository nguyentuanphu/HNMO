// <copyright file="SkillsInitializer.RankEightActives.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.VersionSeasonSix;

using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.CharacterClasses;
using HNMO.Persistence.Initialization.Properties;
using HNMO.Persistence.Initialization.Skills;

/// <summary>
/// The active skills of ranks 6-9 of the Season 6 and Season 9 server suites' master trees (<c>MasterSkillTree.xml</c>,
/// <c>SkillList.xml</c>: maximum level 10, all 10 points needed) and their strengtheners. What each does follows the
/// Season 9 client's master skill tooltips (<c>docs/audit/data/client-s9/master_tooltips.csv</c>); where they leave a value
/// open, the closest existing skill's behaviour is used (see the remarks of each).
/// </summary>
internal partial class SkillsInitializer
{
    /// <summary>
    /// Gets the numbers of the rank 6-9 active skills and their strengtheners.
    /// </summary>
    internal static IReadOnlyList<SkillNumber> RankSixToNineActiveSkillNumbers { get; } =
    [
        SkillNumber.BloodStorm,
        SkillNumber.BloodStormStrengthener,
        SkillNumber.EarthPrison,
        SkillNumber.EarthPrisonStr,
        SkillNumber.IronDefenseLordEmperor,
        SkillNumber.IronDefenseStr,
        SkillNumber.Cure,
        SkillNumber.PartyHealing,
        SkillNumber.PartyHealingStr,
        SkillNumber.Bless,
        SkillNumber.BlessStrengthener,
        SkillNumber.PoisonArrow,
        SkillNumber.PoisonArrowStr,
        SkillNumber.SummonSatyros,
        SkillNumber.Blind,
        SkillNumber.BlindStrengthener,
        SkillNumber.BloodHowling,
        SkillNumber.BloodHowlingStrengthener,
    ];

    /// <summary>
    /// Adds the rank 6-9 active skills and their strengtheners which aren't there yet. Safe to repeat.
    /// </summary>
    internal void AddRankSixToNineActiveSkills()
    {
        this.UseExistingMasterSkillRoots();
        this.AddBloodStorm();
        this.AddEarthPrison();
        this.AddIronDefense();
        this.AddCureAndPartyHealing();
        this.AddBlessAndPoisonArrow();
        this.AddSummonSatyrosAndBlind();
        this.AddBloodHowling();
        MasterSkillPassivePowerUps.AddMissing(this.Context, this.GameConfiguration);
    }

    /// <summary>
    /// Blood Storm (344, Blade Master and Duel Master, rank 8): damage 170 (STID 25) to the targets around the target point,
    /// cast range 3, 87 mana and 29 AG. Blood Storm Strengthener (346, rank 9) adds 5.02 to 44.08 damage (STID 22).
    /// </summary>
    /// <remarks>
    /// "Damages targets within 3 tiles": an area of 3 tiles around the target point, as Cometfall's. The suites' 10 s cool
    /// time ("Cool Time-10 sec", <c>Delay="10000"</c>) is the server's skill delay (<c>SkillDelays</c>, 344 and 346), checked
    /// when the cast spends its mana and AG; both clients start the same 10 s from their skill data.
    /// </remarks>
    private void AddBloodStorm()
    {
        if (this.AddActiveSkill(SkillNumber.BloodStorm, () => SkillNames.BloodStorm, CharacterClasses.BladeMaster | CharacterClasses.DuelMaster, 8, "170", DamageType.Physical, 170, 3, 29, 87, skillType: SkillType.AreaSkillAutomaticHits))
        {
            this.AddAreaSkillSettings(SkillNumber.BloodStorm, false, default, default, default, targetAreaDiameter: 3, useTargetAreaFilter: true);
        }

        this.AddActiveStrengthener(SkillNumber.BloodStormStrengthener, () => SkillNames.BloodStormStrengthener, CharacterClasses.BladeMaster | CharacterClasses.DuelMaster, SkillNumber.BloodStorm, 3, 29, 87);
    }

    /// <summary>
    /// Earth Prison (495, Grand Master and Duel Master, rank 8): 150 wizardry damage (STID 26) of the earth element to the targets
    /// around the target point, which can't move for 5 seconds; cast range 3, 180 mana, 15 AG, 127 energy. Earth Prison
    /// Strengthener (497, rank 9) adds 5.02 to 44.08 damage (STID 22).
    /// </summary>
    /// <remarks>
    /// The Grand Master's node of the suites' tree is labelled "Nova Cast Strengthener" in <c>MasterSkillTree.xml</c>, but its
    /// skill is 495, Earth Prison (<c>SkillList.xml</c>: Dark Wizard and Magic Gladiator; both clients' trees give 495/497 to
    /// both classes). "Damages and immobilizes targets for 5 sec": the area is 3 tiles around the target point, as Blood Storm's,
    /// and the earth resistance can resist the immobilization as other elements resist theirs. The 10 s cool time is the
    /// server's skill delay (<c>SkillDelays</c>, 495 and 497), as Blood Storm's.
    /// </remarks>
    private void AddEarthPrison()
    {
        if (this.AddActiveSkill(SkillNumber.EarthPrison, () => SkillNames.EarthPrison, CharacterClasses.GrandMaster | CharacterClasses.DuelMaster, 8, "150", DamageType.Wizardry, 150, 3, 15, 180, 127, ElementalType.Earth, SkillType.AreaSkillAutomaticHits))
        {
            this.AddAreaSkillSettings(SkillNumber.EarthPrison, false, default, default, default, targetAreaDiameter: 3, useTargetAreaFilter: true);
            this.GameConfiguration.Skills.First(s => s.Number == (short)SkillNumber.EarthPrison).MagicEffectDef = this.CreateEffect(ElementalType.Earth, MagicEffectNumber.Freeze, Stats.IsFrozen, 5);
        }

        this.AddActiveStrengthener(SkillNumber.EarthPrisonStr, () => SkillNames.EarthPrisonStrengthener, CharacterClasses.GrandMaster | CharacterClasses.DuelMaster, SkillNumber.EarthPrison, 3, 17, 198);
    }

    /// <summary>
    /// Iron Defense (521, Lord Emperor, rank 8): 800 more defense and health (STID 28) for 10 seconds, on the caster; 64 mana,
    /// 29 AG, cool time 1 minute (<c>IronDefenseSkillPlugIn</c>). Iron Defense Strengthener (521 → 524, rank 9) adds 6.32 to
    /// 53.2 (STID 3) to both.
    /// </summary>
    /// <remarks>
    /// "Increases Defense and HP by 800 (max)": both get a flat 800 (the strengthener's "defense rate" is taken as the same
    /// defense).
    /// </remarks>
    private void AddIronDefense()
    {
        this.EnsureAttribute(Stats.IronDefenseBonus);
        if (this.AddActiveSkill(SkillNumber.IronDefenseLordEmperor, () => SkillNames.IronDefense, CharacterClasses.LordEmperor, 8, "800", ability: 29, mana: 64, skillType: SkillType.Buff, target: SkillTarget.ImplicitPlayer, restriction: SkillTargetRestriction.Self))
        {
            var effect = this.CreateBuffEffect(MagicEffectNumber.IronDefense, () => MagicEffectNames.IronDefenseEffect, 10);
            this.AddBuffPowerUp(effect, Stats.DefenseFinal, 800, Stats.IronDefenseBonus, 1);
            this.AddBuffPowerUp(effect, Stats.MaximumHealth, 800, Stats.IronDefenseBonus, 1);
            this.GameConfiguration.Skills.First(s => s.Number == (short)SkillNumber.IronDefenseLordEmperor).MagicEffectDef = effect;
        }

        this.AddActiveStrengthener(SkillNumber.IronDefenseStr, () => SkillNames.IronDefenseStrengthener, CharacterClasses.LordEmperor, SkillNumber.IronDefenseLordEmperor, 0, 31, 70, Formula632, Formula632, Stats.IronDefenseBonus);
    }

    /// <summary>
    /// Cure (425, High Elf, rank 6 after Defense Increase Mastery): takes the debuffs off a player; range 6, 72 mana, 10 AG, cool
    /// time 20 seconds (<c>CureSkillPlugIn</c>). Party Healing (426, rank 7): heals the target and up to 3 party members around it,
    /// each 20 % less; range 6, 66 mana, 12 AG, 100 energy, cool time 10 seconds (<c>PartyHealingSkillPlugIn</c>). Party Healing
    /// Strengthener (429, rank 8) heals 5.02 % to 44.08 % more (STID 22).
    /// </summary>
    /// <remarks>
    /// Neither the suites nor the tooltips give Party Healing's amount: it heals as Heal (5 + energy / 5).
    /// </remarks>
    private void AddCureAndPartyHealing()
    {
        this.AddActiveSkill(SkillNumber.Cure, () => SkillNames.Cure, CharacterClasses.HighElf, 6, "0", distance: 6, ability: 10, mana: 72, skillType: SkillType.Other, restriction: SkillTargetRestriction.Player, parent: SkillNumber.DefenseIncreaseMastery);
        if (this.AddActiveSkill(SkillNumber.PartyHealing, () => SkillNames.PartyHealing, CharacterClasses.HighElf, 7, "0", distance: 6, ability: 12, mana: 66, energy: 100, skillType: SkillType.Regeneration, restriction: SkillTargetRestriction.Player))
        {
            var heal = this.GameConfiguration.Skills.First(s => s.Number == (short)SkillNumber.Heal);
            this.GameConfiguration.Skills.First(s => s.Number == (short)SkillNumber.PartyHealing).MagicEffectDef = heal.MagicEffectDef;
        }

        this.AddActiveStrengthener(SkillNumber.PartyHealingStr, () => SkillNames.PartyHealingStrengthener, CharacterClasses.HighElf, SkillNumber.PartyHealing, 6, 13, 72, Formula502, Formula502, Stats.MasterSkillEffectValue, rank: 8);
    }

    /// <summary>
    /// Bless (430, High Elf, rank 8): every stat of a player +1 per 100 base energy of the caster (the total energy would feed
    /// Bless's own energy bonus) for 300 seconds (the suites' <c>Duration</c>; effect 142, the Season 9 suite's buff index);
    /// range 6, 108 mana, 18 AG, 100 energy. Bless Strengthener
    /// (433, rank 9) adds 8.03 to 70.53 (STID 10). Poison Arrow (427, rank 8): 130 damage (STID 27) and poison for 10 seconds;
    /// range 6, 22 mana, 27 AG, cool time 10 seconds (<c>PoisonArrowSkillPlugIn</c>). Poison Arrow Strengthener (434, rank 9)
    /// adds 5.02 to 44.08 damage (STID 22).
    /// </summary>
    /// <remarks>
    /// The poison is the one of the other poison skills (Decay's 10 seconds), resisted by the poison resistance.
    /// </remarks>
    private void AddBlessAndPoisonArrow()
    {
        this.EnsureAttribute(Stats.BlessBonus);
        if (this.AddActiveSkill(SkillNumber.Bless, () => SkillNames.Bless, CharacterClasses.HighElf, 8, "0", distance: 6, ability: 18, mana: 108, energy: 100, skillType: SkillType.Buff, restriction: SkillTargetRestriction.Player))
        {
            var effect = this.CreateBuffEffect(MagicEffectNumber.Bless, () => MagicEffectNames.BlessEffect, 300);
            foreach (var stat in new[] { Stats.TotalStrength, Stats.TotalAgility, Stats.TotalVitality, Stats.TotalEnergy, Stats.TotalLeadership })
            {
                this.AddBuffPowerUp(effect, stat, 0, Stats.BaseEnergy, 1f / 100);
                this.AddBuffPowerUp(effect, stat, 0, Stats.BlessBonus, 1);
            }

            this.GameConfiguration.Skills.First(s => s.Number == (short)SkillNumber.Bless).MagicEffectDef = effect;
        }

        this.AddActiveStrengthener(SkillNumber.BlessStrengthener, () => SkillNames.BlessStrengthener, CharacterClasses.HighElf, SkillNumber.Bless, 6, 20, 118, Formula803, Formula803, Stats.BlessBonus);

        this.AddActiveSkill(SkillNumber.PoisonArrow, () => SkillNames.PoisonArrow, CharacterClasses.HighElf, 8, "130", DamageType.Physical, 130, 6, 27, 22, element: ElementalType.Poison);
        this.AddActiveStrengthener(SkillNumber.PoisonArrowStr, () => SkillNames.PoisonArrowStrengthener, CharacterClasses.HighElf, SkillNumber.PoisonArrow, 6, 29, 24);
    }

    /// <summary>
    /// Summon Satyros (432, High Elf, rank 8 after Summoned Monster Strengthener 3): summons the Season 9 suite's Summoned Satyros
    /// (monster 597) to fight for the elf, or in the Season 6.3 realm, which has no such monster, Kanturu's Satyros (353); 525 mana,
    /// 52 AG, 280 energy. Blind (461, Dimension Master, rank 8 after Weakness and Innovation Strengthener): blinds the target and
    /// those next to it for 7 seconds (the suites' <c>Duration</c>), lowering their attack success rate by half; no damage;
    /// range 3, 115 mana, 25 AG, 201 energy, cool time 10 seconds (<c>BlindSkillPlugIn</c>). Blind Strengthener (463, rank 9):
    /// a 1.2 % to 9.02 % chance (STID 1) to stun each of them for 2 seconds.
    /// </summary>
    /// <remarks>
    /// The suites don't give how much Blind lowers the attack success rate: half is taken. The summon's strength is the
    /// monster's own, strengthened by the Summoned Monster Strengtheners like the other summons.
    /// </remarks>
    private void AddSummonSatyrosAndBlind()
    {
        this.AddActiveSkill(SkillNumber.SummonSatyros, () => SkillNames.SummonSatyros, CharacterClasses.HighElf, 8, "0", ability: 52, mana: 525, energy: 280, skillType: SkillType.SummonMonster, parent: SkillNumber.SummonedMonsterStr3);

        if (this.AddActiveSkill(SkillNumber.Blind, () => SkillNames.Blind, CharacterClasses.DimensionMaster, 8, "0", DamageType.Curse, 0, 3, 25, 115, 201, parent: SkillNumber.WeaknessStrengthener))
        {
            var blind = this.GameConfiguration.Skills.First(s => s.Number == (short)SkillNumber.Blind);
            blind.MasterDefinition!.RequiredMasterSkills.Add(this.GameConfiguration.Skills.First(s => s.Number == (short)SkillNumber.InnovationStrengthener));
            var effect = this.CreateBuffEffect(MagicEffectNumber.Blind, () => MagicEffectNames.BlindEffect, 7);
            this.AddBuffPowerUp(effect, Stats.AttackRatePvm, 0.5f, aggregateType: AggregateType.Multiplicate);
            this.AddBuffPowerUp(effect, Stats.AttackRatePvp, 0.5f, aggregateType: AggregateType.Multiplicate);
            blind.MagicEffectDef = effect;
        }

        this.AddActiveStrengthener(SkillNumber.BlindStrengthener, () => SkillNames.BlindStrengthener, CharacterClasses.DimensionMaster, SkillNumber.Blind, 3, 27, 126, Formula120Value, Formula120, Stats.MasterSkillEffectValue);
    }

    /// <summary>
    /// Blood Howling (565, Fist Master, rank 8): for 60 seconds (the suites' <c>Duration</c>), each hit of an attack skill has a
    /// 10 % chance to make the target bleed, 200 damage every half second for 10 seconds; 100 mana, 200 AG, cool time 2 minutes
    /// (<c>BloodHowlingSkillPlugIn</c>, <c>MasterSkillProcs</c>). Blood Howling Strengthener (567, rank 9) raises the chance by
    /// 1 to 3.34 points and the bleeding by 1 % to 3.34 % (STID 38).
    /// </summary>
    /// <remarks>
    /// The strengthener's "bleeding effect and chance rate by %": added to the chance as points and to the damage as percent.
    /// </remarks>
    private void AddBloodHowling()
    {
        this.EnsureAttribute(Stats.BloodHowlingChance);
        this.EnsureAttribute(Stats.BloodHowlingBonus);
        if (this.AddActiveSkill(SkillNumber.BloodHowling, () => SkillNames.BloodHowling, CharacterClasses.FistMaster, 8, "0", ability: 200, mana: 100, skillType: SkillType.Buff, target: SkillTarget.ImplicitPlayer, restriction: SkillTargetRestriction.Self))
        {
            var effect = this.CreateBuffEffect(MagicEffectNumber.BloodHowling, () => MagicEffectNames.BloodHowlingEffect, 60);
            this.AddBuffPowerUp(effect, Stats.BloodHowlingChance, 0.1f, Stats.BloodHowlingBonus, 1);
            this.GameConfiguration.Skills.First(s => s.Number == (short)SkillNumber.BloodHowling).MagicEffectDef = effect;
        }

        this.AddActiveStrengthener(SkillNumber.BloodHowlingStrengthener, () => SkillNames.BloodHowlingStrengthener, CharacterClasses.FistMaster, SkillNumber.BloodHowling, 0, 220, 110, FormulaRate6Value, FormulaRate6, Stats.BloodHowlingBonus);
    }

    private void EnsureAttribute(AttributeDefinition attribute)
    {
        if (this.GameConfiguration.Attributes.All(a => a.Id != attribute.Id))
        {
            var persistent = this.Context.CreateNew<AttributeDefinition>(attribute.Id, attribute.Designation, attribute.Description);
            persistent.MaximumValue = attribute.MaximumValue;
            this.GameConfiguration.Attributes.Add(persistent);
        }
    }

    private MagicEffectDefinition CreateBuffEffect(MagicEffectNumber number, System.Linq.Expressions.Expression<Func<string>> name, float durationInSeconds)
    {
        var effect = this.Context.CreateNew<MagicEffectDefinition>();
        this.GameConfiguration.MagicEffects.Add(effect);
        effect.Number = (short)number;
        effect.Name = LocalizedString.FromResource(name);
        effect.InformObservers = true;
        effect.SendDuration = true;
        effect.StopByDeath = true;
        effect.Duration = this.Context.CreateNew<PowerUpDefinitionValue>();
        effect.Duration.ConstantValue.Value = durationInSeconds;
        return effect;
    }

    /// <summary>
    /// Adds a power-up to a buff: the constant value plus the caster's <paramref name="input"/> times <paramref name="factor"/>.
    /// </summary>
    private void AddBuffPowerUp(MagicEffectDefinition effect, AttributeDefinition target, float value, AttributeDefinition? input = null, float factor = 0, AggregateType aggregateType = AggregateType.AddRaw)
    {
        var powerUp = this.Context.CreateNew<PowerUpDefinition>();
        powerUp.TargetAttribute = target.GetPersistent(this.GameConfiguration);
        powerUp.Boost = this.Context.CreateNew<PowerUpDefinitionValue>();
        powerUp.Boost.ConstantValue.Value = value;
        powerUp.Boost.ConstantValue.AggregateType = aggregateType;
        if (input is not null)
        {
            var related = this.Context.CreateNew<AttributeRelationship>();
            related.InputAttribute = input.GetPersistent(this.GameConfiguration);
            related.InputOperator = InputOperator.Multiply;
            related.InputOperand = factor;
            powerUp.Boost.RelatedValues.Add(related);
        }

        effect.PowerUpDefinitions.Add(powerUp);
    }

    /// <summary>
    /// Adds an active skill of the master tree: maximum level 10, which works with all 10 points.
    /// </summary>
    /// <returns><c>true</c>, if it was added; <c>false</c>, if it existed.</returns>
    private bool AddActiveSkill(
        SkillNumber number,
        System.Linq.Expressions.Expression<Func<string>> name,
        CharacterClasses classes,
        byte rank,
        string displayValue,
        DamageType damageType = DamageType.None,
        int damage = 0,
        short distance = 0,
        int ability = 0,
        int mana = 0,
        int energy = 0,
        ElementalType element = ElementalType.Undefined,
        SkillType skillType = SkillType.DirectHit,
        SkillTarget target = SkillTarget.Explicit,
        SkillTargetRestriction restriction = SkillTargetRestriction.Undefined,
        SkillNumber parent = SkillNumber.Undefined,
        byte root = 2)
    {
        if (this.GameConfiguration.Skills.Any(s => s.Number == (short)number) || !this._masterSkillRoots.ContainsKey(root))
        {
            return false;
        }

        this.CreateSkill(number, LocalizedString.FromResource(name), classes, damageType, damage, distance, ability, mana, energyRequirement: energy, elementalModifier: element, skillType: skillType, skillTarget: target, targetRestriction: restriction);

        // The value isn't added to the damage (it's in AttackDamage); the skill works from the 10th point.
        this.AddMasterSkillDefinition(number, parent, SkillNumber.Undefined, root, rank, SkillNumber.Undefined, 10, "0", displayValue, Stats.MasterSkillEffectValue, AggregateType.AddRaw);
        this.GameConfiguration.Skills.First(s => s.Number == (short)number).MasterDefinition!.MinimumLevel = 10;
        return true;
    }

    /// <summary>
    /// Adds the strengthener of an active skill of the master tree (rank 9): it takes the skill's place; its value adds
    /// damage (<paramref name="target"/> <c>null</c>) or goes to <paramref name="target"/>.
    /// </summary>
    private void AddActiveStrengthener(
        SkillNumber number,
        System.Linq.Expressions.Expression<Func<string>> name,
        CharacterClasses classes,
        SkillNumber active,
        short distance,
        int ability,
        int mana,
        string? valueFormula = null,
        string? displayFormula = null,
        AttributeDefinition? target = null,
        byte root = 2,
        byte rank = 9)
    {
        if (this.GameConfiguration.Skills.Any(s => s.Number == (short)number)
            || this.GameConfiguration.Skills.FirstOrDefault(s => s.Number == (short)active)?.MasterDefinition is null)
        {
            return;
        }

        this.CreateSkill(number, LocalizedString.FromResource(name), classes, distance: distance, abilityConsumption: ability, manaConsumption: mana);
        this.AddMasterSkillDefinition(number, active, SkillNumber.Undefined, root, rank, active, 20, valueFormula ?? Formula502, displayFormula ?? valueFormula ?? Formula502, target, AggregateType.AddRaw);
    }
}

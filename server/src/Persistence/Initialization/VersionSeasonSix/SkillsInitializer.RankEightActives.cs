// <copyright file="SkillsInitializer.RankEightActives.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.VersionSeasonSix;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.CharacterClasses;
using HNMO.Persistence.Initialization.Properties;
using HNMO.Persistence.Initialization.Skills;

/// <summary>
/// The active skills of ranks 6-9 of the Season 6 and Season 9 server suites' master trees (<c>IGC_MasterSkillTree.xml</c>,
/// <c>IGC_SkillList.xml</c>: maximum level 10, all 10 points needed) and their strengtheners. What each does follows the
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
    ];

    /// <summary>
    /// Adds the rank 6-9 active skills and their strengtheners which aren't there yet. Safe to repeat.
    /// </summary>
    internal void AddRankSixToNineActiveSkills()
    {
        this.UseExistingMasterSkillRoots();
        this.AddBloodStorm();
        MasterSkillPassivePowerUps.AddMissing(this.Context, this.GameConfiguration);
    }

    /// <summary>
    /// Blood Storm (344, Blade Master and Duel Master, rank 8): damage 170 (STID 25) to the targets around the target point,
    /// cast range 3, 87 mana and 29 AG. Blood Storm Strengthener (346, rank 9) adds 5.02 to 44.08 damage (STID 22).
    /// </summary>
    /// <remarks>
    /// "Damages targets within 3 tiles": an area of 3 tiles around the target point, as Cometfall's. The suites' 10 s cool
    /// time isn't kept (area skills have no cool time in HNMO).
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
        byte root = 2)
    {
        if (this.GameConfiguration.Skills.Any(s => s.Number == (short)number)
            || this.GameConfiguration.Skills.FirstOrDefault(s => s.Number == (short)active)?.MasterDefinition is null)
        {
            return;
        }

        this.CreateSkill(number, LocalizedString.FromResource(name), classes, distance: distance, abilityConsumption: ability, manaConsumption: mana);
        this.AddMasterSkillDefinition(number, active, SkillNumber.Undefined, root, 9, active, 20, valueFormula ?? Formula502, displayFormula ?? valueFormula ?? Formula502, target, AggregateType.AddRaw);
    }
}

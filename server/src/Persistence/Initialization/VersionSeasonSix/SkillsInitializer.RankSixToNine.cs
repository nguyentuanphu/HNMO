// <copyright file="SkillsInitializer.RankSixToNine.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.VersionSeasonSix;

using System.Linq.Expressions;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.CharacterClasses;
using HNMO.Persistence.Initialization.Properties;
using HNMO.Persistence.Initialization.Skills;

/// <summary>
/// The class nodes of ranks 6 to 9 of the Season 6 and Season 9 master skill tree definitions
/// which aren't active skills: strengtheners, proficiencies, masteries and passives. Values, ranks, maximum levels and parents
/// follow the Season skill table STID and master skill point curves; what each node does is taken from the
/// Season 9 client's master skill tooltips (<c>docs/audit/data/client-s9/master_tooltips.csv</c>).
/// </summary>
internal partial class SkillsInitializer
{
    /// <summary>Gets or sets the season check (tests); <see cref="HnmoSeasonInstance.IsSeasonNine"/> by default.</summary>
    internal static Func<bool> IsSeasonNineRealm { get; set; } = static () => HnmoSeasonInstance.IsSeasonNine;

    private static readonly string Formula181Percent = $"{Formula181} / 100";

    /// <summary>
    /// The rank 6-9 class nodes which aren't active skills.
    /// </summary>
    /// <remarks>
    /// A node with a <see cref="ClassNode.Replaced"/> skill takes its place in the skill list (like the strengtheners of
    /// ranks 1-5); a node without one is a passive. A node whose target attribute is <see cref="Stats.MasterSkillEffectValue"/>
    /// has an extra effect which is read per skill (chances in <c>MasterSkillProcs</c>), so its value doesn't add damage.
    /// </remarks>
    private static readonly ClassNode[] RankSixToNineClassNodes =
    [
        // Blade Master
        new(SkillNumber.DeathStabProficiency, () => SkillNames.DeathStabProficiency, CharacterClasses.BladeMaster, 2, 6, SkillNumber.DeathStabStrengthener, Formula181Percent, Formula181, Stats.MasterSkillEffectValue, Range: 2, Mana: 30, Ability: 26),
        new(SkillNumber.StrikeofDestrProf, () => SkillNames.StrikeOfDestructionProficiency, CharacterClasses.BladeMaster, 2, 6, SkillNumber.StrikeofDestrStr, Formula181Percent, Formula181, Stats.MasterSkillEffectValue, Range: 5, Mana: 30, Ability: 24),
        new(SkillNumber.DeathStabMastery, () => SkillNames.DeathStabMastery, CharacterClasses.BladeMaster, 2, 7, SkillNumber.DeathStabProficiency, Formula181Percent, Formula181, Stats.MasterSkillEffectValue, Range: 2, Mana: 30, Ability: 26),
        new(SkillNumber.StrikeofDestrMast, () => SkillNames.StrikeOfDestructionMastery, CharacterClasses.BladeMaster, 2, 7, SkillNumber.StrikeofDestrProf, Formula120Value, Formula120, Stats.MasterSkillEffectValue, Range: 5, Mana: 30, Ability: 24),
        new(SkillNumber.ComboStrengthener, () => SkillNames.ComboStrengthener, CharacterClasses.BladeMaster, 2, 8, SkillNumber.Undefined, Formula181Percent, Formula181, Stats.ComboDamageIncrease),
        new(SkillNumber.SwellLifeMastery, () => SkillNames.SwellLifeMastery, CharacterClasses.BladeMaster, 3, 6, SkillNumber.SwellLifeProficiency, Formula181Percent, Formula181, Stats.MasterSkillEffectValue, Mana: 28, Ability: 30),

        // Grand Master
        new(SkillNumber.MeteorStrengthener, () => SkillNames.MeteorStrengthener, CharacterClasses.GrandMaster, 2, 6, SkillNumber.Meteorite, Formula883, Formula883, null, Range: 6, Mana: 13, BaseSkill: SkillNumber.Meteorite),
        new(SkillNumber.IceStormStrengthener, () => SkillNames.IceStormStrengthener, CharacterClasses.GrandMaster, 2, 6, SkillNumber.IceStorm, Formula502, Formula502, null, Range: 6, Mana: 110, Ability: 5, BaseSkill: SkillNumber.IceStorm, Parent: SkillNumber.IceStrengthener),
        new(SkillNumber.NovaStrengthener, () => SkillNames.NovaStrengthener, CharacterClasses.GrandMaster, 2, 7, SkillNumber.Undefined, Formula502, Formula502, Stats.NovaStageDamage, Parent: SkillNumber.HellfireStrengthener),
        new(SkillNumber.IceStormMastery, () => SkillNames.IceStormMastery, CharacterClasses.GrandMaster, 2, 7, SkillNumber.IceStormStrengthener, Formula120Value, Formula120, Stats.MasterSkillEffectValue, Range: 6, Mana: 110, Ability: 5),
        new(SkillNumber.MeteorMastery, () => SkillNames.MeteorMastery, CharacterClasses.GrandMaster, 2, 8, SkillNumber.MeteorStrengthener, Formula120Value, Formula120, Stats.MasterSkillEffectValue, Range: 6, Mana: 14),
        new(SkillNumber.SoulBarrierMastery, () => SkillNames.SoulBarrierMastery, CharacterClasses.GrandMaster, 3, 6, SkillNumber.SoulBarrierProficie, Formula181Percent, Formula181, Stats.MasterSkillEffectValue, Range: 6, Mana: 92, Ability: 28),

        // High Elf
        new(SkillNumber.MultiShotStreng, () => SkillNames.MultiShotStrengthener, CharacterClasses.HighElf, 2, 6, SkillNumber.MultiShot, Formula502, Formula502, null, Range: 6, Mana: 11, Ability: 7, BaseSkill: SkillNumber.MultiShot),
        new(SkillNumber.MultiShotMastery, () => SkillNames.MultiShotMastery, CharacterClasses.HighElf, 2, 7, SkillNumber.MultiShotStreng, Formula120Value, Formula120, Stats.MasterSkillEffectValue, Range: 6, Mana: 12, Ability: 8),
        new(SkillNumber.SummonedMonsterStr3, () => SkillNames.SummonedMonsterStr3, CharacterClasses.HighElf, 2, 7, SkillNumber.Undefined, Formula6020Value, Formula6020, Stats.SummonedMonsterAttackIncrease),

        // Dimension Master
        new(SkillNumber.InnovationStrengthener, () => SkillNames.InnovationStrengthener, CharacterClasses.DimensionMaster, 2, 6, SkillNumber.Innovation, Formula632, Formula632, Stats.MasterSkillEffectValue, Range: 6, Mana: 77, Ability: 17, BaseSkill: SkillNumber.Innovation),
        new(SkillNumber.WeaknessStrengthener, () => SkillNames.WeaknessStrengthener, CharacterClasses.DimensionMaster, 2, 7, SkillNumber.Weakness, Formula632, Formula632, Stats.MasterSkillEffectValue, Range: 6, Mana: 55, Ability: 17, BaseSkill: SkillNumber.Weakness),
        new(SkillNumber.DrainLifeMastery, () => SkillNames.DrainLifeMastery, CharacterClasses.DimensionMaster, 2, 7, SkillNumber.DrainLifeStrengthener, Formula1204, Formula1204, Stats.MasterSkillEffectValue, Range: 6, Mana: 62),
        new(SkillNumber.BerserkerMastery, () => SkillNames.BerserkerMastery, CharacterClasses.DimensionMaster, 3, 6, SkillNumber.BerserkerProficiency, Formula803, Formula803, Stats.MasterSkillEffectValue, Range: 5, Mana: 181, Ability: 90),

        // Duel Master
        new(SkillNumber.FlameStrikeStrengthen, () => SkillNames.FlameStrikeStrengthener, CharacterClasses.DuelMaster, 2, 6, SkillNumber.FlameStrike, Formula502, Formula502, null, Range: 3, Mana: 30, Ability: 37, BaseSkill: SkillNumber.FlameStrike),
        new(SkillNumber.IceMasteryDuelMaster, () => SkillNames.IceMastery, CharacterClasses.DuelMaster, 2, 6, SkillNumber.IceStrengthenerDuelMaster, Formula120Value, Formula120, Stats.MasterSkillEffectValue, Range: 6, Mana: 46),
        new(SkillNumber.FlameStrikeMastery, () => SkillNames.FlameStrikeMastery, CharacterClasses.DuelMaster, 2, 7, SkillNumber.FlameStrikeStrengthen, Formula181Percent, Formula181, Stats.MasterSkillEffectValue, Range: 3, Mana: 33, Ability: 40),
        new(SkillNumber.FireSlashMastery, () => SkillNames.FireSlashMastery, CharacterClasses.DuelMaster, 2, 7, SkillNumber.BloodAttackStrengthen, Formula181Percent, Formula181, Stats.MasterSkillEffectValue, Range: 3, Mana: 17, Ability: 24),
        new(SkillNumber.GiganticStormStr, () => SkillNames.GiganticStormStrengthener, CharacterClasses.DuelMaster, 2, 7, SkillNumber.GiganticStorm, Formula502, Formula502, null, Range: 6, Mana: 132, Ability: 11, BaseSkill: SkillNumber.GiganticStorm),

        // Lord Emperor
        new(SkillNumber.ElectricSparkStreng, () => SkillNames.ElectricSparkStrengthener, CharacterClasses.LordEmperor, 2, 6, SkillNumber.ElectricSpike, Formula632, Formula632, null, Range: 10, Ability: 150, BaseSkill: SkillNumber.ElectricSpike),
        new(SkillNumber.FireScreamMastery, () => SkillNames.FireScreamMastery, CharacterClasses.LordEmperor, 2, 6, SkillNumber.FireScreamStren, Formula1154, Formula1154, Stats.MasterSkillEffectValue, Range: 6, Mana: 49, Ability: 12),
        new(SkillNumber.CriticalDamageIncM, () => SkillNames.CriticalDamageIncreaseMastery, CharacterClasses.LordEmperor, 2, 7, SkillNumber.CritDmgIncPowUp3, Formula120Value, Formula120, Stats.MasterSkillEffectValue, Mana: 110, Ability: 110),
        new(SkillNumber.ChaoticDiseierStr, () => SkillNames.ChaoticDiseierStrengthener, CharacterClasses.LordEmperor, 2, 7, SkillNumber.ChaoticDiseier, Formula502, Formula502, null, Range: 6, Mana: 75, Ability: 22, BaseSkill: SkillNumber.ChaoticDiseier),
        new(SkillNumber.DarkSpiritStr4, () => SkillNames.DarkSpiritStr4, CharacterClasses.LordEmperor, 3, 6, SkillNumber.Undefined, Formula1, Formula1, Stats.RavenAttackSpeed),
        new(SkillNumber.DarkSpiritStr5, () => SkillNames.DarkSpiritStr5, CharacterClasses.LordEmperor, 3, 7, SkillNumber.Undefined, Formula120Value, Formula120, Stats.RavenDoubleDamageChance),
        new(SkillNumber.SpiritLord, () => SkillNames.SpiritLord, CharacterClasses.LordEmperor, 3, 8, SkillNumber.Undefined, FormulaRate6Value, FormulaRate6, Stats.RavenDefenseIgnoreChance, Parent: SkillNumber.DarkSpiritStr5),

        // Fist Master
        new(SkillNumber.DragonRoarMastery, () => SkillNames.DragonRoarMastery, CharacterClasses.FistMaster, 2, 6, SkillNumber.DragonRoarStrengthener, Formula120Value, Formula120, Stats.MasterSkillEffectValue, Range: 3, Mana: 66, Ability: 36),
        new(SkillNumber.ChainDriveMastery, () => SkillNames.ChainDriveMastery, CharacterClasses.FistMaster, 2, 7, SkillNumber.ChainDriveStrengthener, Formula120Value, Formula120, Stats.MasterSkillEffectValue, Range: 4, Mana: 24, Ability: 22),
        new(SkillNumber.DarkSideMastery, () => SkillNames.DarkSideMastery, CharacterClasses.FistMaster, 2, 7, SkillNumber.DarkSideStrengthener, Formula1WhenComplete, Formula1WhenComplete, Stats.MasterSkillEffectValue, MaximumLevel: 10, Mana: 92, RangeBonus: 1),
        new(SkillNumber.DragonSlasherStrengthener, () => SkillNames.DragonSlasherStrengthener, CharacterClasses.FistMaster, 2, 7, SkillNumber.DragonSlasher, Formula120, Formula120, null, Range: 4, Mana: 110, Ability: 110, BaseSkill: SkillNumber.DragonSlasher),
        new(SkillNumber.DragonSlasherMastery, () => SkillNames.DragonSlasherMastery, CharacterClasses.FistMaster, 2, 8, SkillNumber.DragonSlasherStrengthener, FormulaRate6Value, FormulaRate6, Stats.MasterSkillEffectValue, Range: 4, Mana: 121, Ability: 121),
    ];

    /// <summary>
    /// Gets the numbers of the rank 6-9 class nodes which aren't active skills.
    /// </summary>
    internal static IReadOnlyList<SkillNumber> RankSixToNineClassNodeNumbers { get; } = RankSixToNineClassNodes.Select(n => n.Number).ToList();

    /// <summary>
    /// Adds the rank 6-9 class nodes which aren't active skills (<see cref="RankSixToNineClassNodes"/>), with their target
    /// attributes and passive power-ups. Nodes which exist already are left as they are, so it's safe to repeat.
    /// </summary>
    internal void AddRankSixToNineClassNodes()
    {
        this.UseExistingMasterSkillRoots();
        foreach (var node in RankSixToNineClassNodes)
        {
            if (node.Target is { } target && this.GameConfiguration.Attributes.All(a => a.Id != target.Id))
            {
                var persistent = this.Context.CreateNew<AttributeDefinition>(target.Id, target.Designation, target.Description);
                persistent.MaximumValue = target.MaximumValue;
                this.GameConfiguration.Attributes.Add(persistent);
            }

            if (this.GameConfiguration.Skills.Any(s => s.Number == (short)node.Number))
            {
                continue;
            }

            var replaced = this.GameConfiguration.Skills.FirstOrDefault(s => s.Number == (short)node.Replaced);
            var rangeBonus = node.Number == SkillNumber.DarkSideMastery
                ? (short)(IsSeasonNineRealm() ? 1 : 2)
                : node.RangeBonus;
            var range = rangeBonus > 0 && replaced is not null ? (short)(replaced.Range + rangeBonus) : node.Range;
            this.CreateSkill(
                node.Number,
                LocalizedString.FromResource(node.Name),
                node.Classes,
                distance: range,
                abilityConsumption: node.Ability,
                manaConsumption: node.Mana,
                skillType: node.Replaced == SkillNumber.Undefined ? SkillType.PassiveBoost : SkillType.DirectHit);

            // The rank 1-5 strengtheners also require the skill they strengthen (the suites check that by the skill itself).
            var required1 = node.BaseSkill != SkillNumber.Undefined ? node.BaseSkill : node.Replaced != SkillNumber.Undefined ? node.Replaced : node.Parent;
            var required2 = node.BaseSkill != SkillNumber.Undefined ? node.Parent : SkillNumber.Undefined;
            if (required1 == node.Parent)
            {
                required2 = SkillNumber.Undefined;
            }

            this.AddMasterSkillDefinition(node.Number, required1, required2, node.Root, node.Rank, node.Replaced, node.MaximumLevel, node.ValueFormula, node.DisplayFormula, node.Target, AggregateType.AddRaw);
        }

        MasterSkillPassivePowerUps.AddMissing(this.Context, this.GameConfiguration);
    }

    /// <summary>
    /// A rank 6-9 class node.
    /// </summary>
    /// <param name="Number">The skill number.</param>
    /// <param name="Name">The name resource.</param>
    /// <param name="Classes">The classes which learn it.</param>
    /// <param name="Root">The tree (1 left, 2 middle, 3 right).</param>
    /// <param name="Rank">The rank.</param>
    /// <param name="Replaced">The skill whose place it takes in the skill list, or <see cref="SkillNumber.Undefined"/> for a passive.</param>
    /// <param name="ValueFormula">The value formula.</param>
    /// <param name="DisplayFormula">The display value formula.</param>
    /// <param name="Target">The target attribute; <c>null</c> for a strengthener whose value adds skill damage.</param>
    /// <param name="MaximumLevel">The maximum level.</param>
    /// <param name="Range">The range.</param>
    /// <param name="Mana">The mana consumption.</param>
    /// <param name="Ability">The ability (AG) consumption.</param>
    /// <param name="BaseSkill">The base skill a strengthener requires.</param>
    /// <param name="Parent">The parent node in the tree.</param>
    /// <param name="RangeBonus">The range added to the range of the replaced skill.</param>
    private sealed record ClassNode(
        SkillNumber Number,
        Expression<Func<string>> Name,
        CharacterClasses Classes,
        byte Root,
        byte Rank,
        SkillNumber Replaced,
        string ValueFormula,
        string DisplayFormula,
        AttributeDefinition? Target,
        byte MaximumLevel = 20,
        short Range = 0,
        int Mana = 0,
        int Ability = 0,
        SkillNumber BaseSkill = SkillNumber.Undefined,
        SkillNumber Parent = SkillNumber.Undefined,
        short RangeBonus = 0);
}

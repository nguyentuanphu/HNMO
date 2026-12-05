// <copyright file="RankSixToNineClassNodesTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.VersionSeasonSix;

/// <summary>
/// The rank 6-9 class nodes of the suites' master trees which aren't active skills, with the suites' values, ranks, maximum
/// levels and parents (<c>D:\WorkSpace\qa-i135\master-tree-diff.md</c>, sources <c>IGC_MasterSkillTree.xml</c> and
/// <c>IGC_SkillList.xml</c>).
/// </summary>
[TestFixture]
internal class RankSixToNineClassNodesTest
{
    private const byte BladeMaster = 7;
    private const byte GrandMaster = 3;
    private const byte HighElf = 11;
    private const byte DuelMaster = 13;
    private const byte LordEmperor = 17;
    private const byte DimensionMaster = 23;
    private const byte FistMaster = 25;

    /// <summary>The nodes: class, tree, rank, maximum level, master parent, replaced skill, value at levels 1/10/20 (display).</summary>
    private static readonly (SkillNumber Number, byte Class, byte Root, byte Rank, byte MaxLevel, SkillNumber Parent, SkillNumber Replaced, float V1, float V10, float V20)[] Nodes =
    [
        (SkillNumber.DeathStabProficiency, BladeMaster, 2, 6, 20, SkillNumber.DeathStabStrengthener, SkillNumber.DeathStabStrengthener, 1.81f, 10.02f, 13.52f),
        (SkillNumber.StrikeofDestrProf, BladeMaster, 2, 6, 20, SkillNumber.StrikeofDestrStr, SkillNumber.StrikeofDestrStr, 1.81f, 10.02f, 13.52f),
        (SkillNumber.DeathStabMastery, BladeMaster, 2, 7, 20, SkillNumber.DeathStabProficiency, SkillNumber.DeathStabProficiency, 1.81f, 10.02f, 13.52f),
        (SkillNumber.StrikeofDestrMast, BladeMaster, 2, 7, 20, SkillNumber.StrikeofDestrProf, SkillNumber.StrikeofDestrProf, 1.2f, 6.68f, 9.02f),
        (SkillNumber.ComboStrengthener, BladeMaster, 2, 8, 20, SkillNumber.Undefined, SkillNumber.Undefined, 1.81f, 10.02f, 13.52f),
        (SkillNumber.SwellLifeMastery, BladeMaster, 3, 6, 20, SkillNumber.SwellLifeProficiency, SkillNumber.SwellLifeProficiency, 1.81f, 10.02f, 13.52f),
        (SkillNumber.MeteorStrengthener, GrandMaster, 2, 6, 20, SkillNumber.Undefined, SkillNumber.Meteorite, 8.83f, 52.62f, 71.33f),
        (SkillNumber.IceStormStrengthener, GrandMaster, 2, 6, 20, SkillNumber.IceStrengthener, SkillNumber.IceStorm, 5.02f, 32.39f, 44.08f),
        (SkillNumber.NovaStrengthener, GrandMaster, 2, 7, 20, SkillNumber.HellfireStrengthener, SkillNumber.Undefined, 5.02f, 32.39f, 44.08f),
        (SkillNumber.IceStormMastery, GrandMaster, 2, 7, 20, SkillNumber.IceStormStrengthener, SkillNumber.IceStormStrengthener, 1.2f, 6.68f, 9.02f),
        (SkillNumber.MeteorMastery, GrandMaster, 2, 8, 20, SkillNumber.MeteorStrengthener, SkillNumber.MeteorStrengthener, 1.2f, 6.68f, 9.02f),
        (SkillNumber.SoulBarrierMastery, GrandMaster, 3, 6, 20, SkillNumber.SoulBarrierProficie, SkillNumber.SoulBarrierProficie, 1.81f, 10.02f, 13.52f),
        (SkillNumber.MultiShotStreng, HighElf, 2, 6, 20, SkillNumber.Undefined, SkillNumber.MultiShot, 5.02f, 32.39f, 44.08f),
        (SkillNumber.MultiShotMastery, HighElf, 2, 7, 20, SkillNumber.MultiShotStreng, SkillNumber.MultiShotStreng, 1.2f, 6.68f, 9.02f),
        (SkillNumber.SummonedMonsterStr3, HighElf, 2, 7, 20, SkillNumber.Undefined, SkillNumber.Undefined, 60.2f, 333.9f, 450.8f),
        (SkillNumber.InnovationStrengthener, DimensionMaster, 2, 6, 20, SkillNumber.Undefined, SkillNumber.Innovation, 6.32f, 39.17f, 53.2f),
        (SkillNumber.WeaknessStrengthener, DimensionMaster, 2, 7, 20, SkillNumber.Undefined, SkillNumber.Weakness, 6.32f, 39.17f, 53.2f),
        (SkillNumber.DrainLifeMastery, DimensionMaster, 2, 7, 20, SkillNumber.DrainLifeStrengthener, SkillNumber.DrainLifeStrengthener, 12.04f, 66.78f, 90.16f),
        (SkillNumber.BerserkerMastery, DimensionMaster, 3, 6, 20, SkillNumber.BerserkerProficiency, SkillNumber.BerserkerProficiency, 8.03f, 51.82f, 70.53f),
        (SkillNumber.FlameStrikeStrengthen, DuelMaster, 2, 6, 20, SkillNumber.Undefined, SkillNumber.FlameStrike, 5.02f, 32.39f, 44.08f),
        (SkillNumber.IceMasteryDuelMaster, DuelMaster, 2, 6, 20, SkillNumber.IceStrengthenerDuelMaster, SkillNumber.IceStrengthenerDuelMaster, 1.2f, 6.68f, 9.02f),
        (SkillNumber.FlameStrikeMastery, DuelMaster, 2, 7, 20, SkillNumber.FlameStrikeStrengthen, SkillNumber.FlameStrikeStrengthen, 1.81f, 10.02f, 13.52f),
        (SkillNumber.FireSlashMastery, DuelMaster, 2, 7, 20, SkillNumber.BloodAttackStrengthen, SkillNumber.BloodAttackStrengthen, 1.81f, 10.02f, 13.52f),
        (SkillNumber.GiganticStormStr, DuelMaster, 2, 7, 20, SkillNumber.Undefined, SkillNumber.GiganticStorm, 5.02f, 32.39f, 44.08f),
        (SkillNumber.ElectricSparkStreng, LordEmperor, 2, 6, 20, SkillNumber.Undefined, SkillNumber.ElectricSpike, 6.32f, 39.17f, 53.2f),
        (SkillNumber.FireScreamMastery, LordEmperor, 2, 6, 20, SkillNumber.FireScreamStren, SkillNumber.FireScreamStren, 11.54f, 66.28f, 89.66f),
        (SkillNumber.CriticalDamageIncM, LordEmperor, 2, 7, 20, SkillNumber.CritDmgIncPowUp3, SkillNumber.CritDmgIncPowUp3, 1.2f, 6.68f, 9.02f),
        (SkillNumber.ChaoticDiseierStr, LordEmperor, 2, 7, 20, SkillNumber.Undefined, SkillNumber.ChaoticDiseier, 5.02f, 32.39f, 44.08f),
        (SkillNumber.DarkSpiritStr4, LordEmperor, 3, 6, 20, SkillNumber.Undefined, SkillNumber.Undefined, 1f, 10f, 20f),
        (SkillNumber.DarkSpiritStr5, LordEmperor, 3, 7, 20, SkillNumber.Undefined, SkillNumber.Undefined, 1.2f, 6.68f, 9.02f),
        (SkillNumber.SpiritLord, LordEmperor, 3, 8, 20, SkillNumber.DarkSpiritStr5, SkillNumber.Undefined, 1f, 2.64f, 3.34f),
        (SkillNumber.DragonRoarMastery, FistMaster, 2, 6, 20, SkillNumber.DragonRoarStrengthener, SkillNumber.DragonRoarStrengthener, 1.2f, 6.68f, 9.02f),
        (SkillNumber.ChainDriveMastery, FistMaster, 2, 7, 20, SkillNumber.ChainDriveStrengthener, SkillNumber.ChainDriveStrengthener, 1.2f, 6.68f, 9.02f),
        (SkillNumber.DarkSideMastery, FistMaster, 2, 7, 10, SkillNumber.DarkSideStrengthener, SkillNumber.DarkSideStrengthener, 0f, 1f, 0f),
        (SkillNumber.DragonSlasherStrengthener, FistMaster, 2, 7, 20, SkillNumber.Undefined, SkillNumber.DragonSlasher, 1.2f, 6.68f, 9.02f),
        (SkillNumber.DragonSlasherMastery, FistMaster, 2, 8, 20, SkillNumber.DragonSlasherStrengthener, SkillNumber.DragonSlasherStrengthener, 1f, 2.64f, 3.34f),
    ];

    /// <summary>A new database has every node as in the suites.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NewDatabaseHasTheNodesAsync()
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        AssertNodes(gameConfiguration);
    }

    /// <summary>The update adds the nodes to a database which doesn't have them, and is safe to repeat.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpdateAddsTheNodesAsync()
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        foreach (var number in SkillsInitializer.RankSixToNineClassNodeNumbers)
        {
            gameConfiguration.Skills.Remove(gameConfiguration.Skills.First(s => s.Number == (short)number));
        }

        var update = new RankSixToNineClassNodesUpdatePlugIn();
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        AssertNodes(gameConfiguration);
    }

    private static void AssertNodes(GameConfiguration gameConfiguration)
    {
        Assert.That(Nodes, Has.Length.EqualTo(36));
        Assert.That(Nodes.Select(n => n.Number), Is.EquivalentTo(SkillsInitializer.RankSixToNineClassNodeNumbers));
        foreach (var node in Nodes)
        {
            var name = node.Number.ToString();
            var matches = gameConfiguration.Skills.Where(s => s.Number == (short)node.Number).ToList();
            Assert.That(matches, Has.Count.EqualTo(1), name);
            var skill = matches[0];
            var definition = skill.MasterDefinition!;
            Assert.That(definition, Is.Not.Null, name);
            Assert.That(skill.QualifiedCharacters.Select(c => c.Number), Is.EqualTo(new[] { node.Class }), name);
            Assert.That(gameConfiguration.MasterSkillRoots.ToList().IndexOf(definition.Root!) + 1, Is.EqualTo(node.Root), name);
            Assert.That(definition.Rank, Is.EqualTo(node.Rank), name);
            Assert.That(definition.MaximumLevel, Is.EqualTo(node.MaxLevel), name);
            Assert.That(definition.ReplacedSkill?.Number ?? 0, Is.EqualTo((short)node.Replaced), name);
            var masterParents = definition.RequiredMasterSkills.Where(s => s.MasterDefinition is not null).Select(s => (short)s.Number).ToArray();
            Assert.That(masterParents, Is.EqualTo(node.Parent == SkillNumber.Undefined ? Array.Empty<short>() : new[] { (short)node.Parent }), name);
            if (node.Replaced != SkillNumber.Undefined && definition.ReplacedSkill!.MasterDefinition is null)
            {
                // A strengthener of a skill requires that skill, as the rank 1-5 strengtheners do.
                Assert.That(definition.RequiredMasterSkills, Does.Contain(definition.ReplacedSkill), name);
            }

            Assert.That(DisplayAt(skill, 1), Is.EqualTo(node.V1).Within(0.01f), $"{name} level 1");
            Assert.That(DisplayAt(skill, 10), Is.EqualTo(node.V10).Within(0.01f), $"{name} level 10");
            if (node.MaxLevel >= 20)
            {
                Assert.That(DisplayAt(skill, 20), Is.EqualTo(node.V20).Within(0.01f), $"{name} level 20");
            }

            if (node.Replaced == SkillNumber.Undefined)
            {
                Assert.That(skill.SkillType, Is.EqualTo(SkillType.PassiveBoost), name);
                Assert.That(definition.PassivePowerUps, Has.Count.EqualTo(1), name);
            }
            else
            {
                Assert.That(skill.SkillType, Is.EqualTo(definition.ReplacedSkill!.SkillType), name);
            }
        }

        // A value which isn't damage has a target attribute, so it isn't added to the skill damage.
        Assert.That(gameConfiguration.Skills.First(s => s.Number == (short)SkillNumber.DeathStabMastery).MasterDefinition!.TargetAttribute!.Id, Is.EqualTo(Stats.MasterSkillEffectValue.Id));
        Assert.That(gameConfiguration.Skills.First(s => s.Number == (short)SkillNumber.MeteorStrengthener).MasterDefinition!.TargetAttribute, Is.Null);
        Assert.That(gameConfiguration.Skills.First(s => s.Number == (short)SkillNumber.DarkSideMastery).MasterDefinition!.MinimumLevel, Is.EqualTo(10));
        var darkSide = gameConfiguration.Skills.First(s => s.Number == (short)SkillNumber.DarkSideStrengthener);
        Assert.That(gameConfiguration.Skills.First(s => s.Number == (short)SkillNumber.DarkSideMastery).Range, Is.EqualTo(darkSide.Range + 1));
    }

    private static float DisplayAt(Skill skill, int level) => new SkillEntry { Skill = skill, Level = level }.CalculateDisplayValue();
}

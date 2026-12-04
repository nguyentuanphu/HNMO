// <copyright file="MasterTreeSuiteValuesTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.Skills;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.VersionSeasonSix;

/// <summary>
/// Master tree values as in the Season 6 and Season 9 server suites (<c>IGC_SkillList.xml</c> STID and
/// <c>MasterSkillPoint.lua</c>), for a new database and for the update of an existing one.
/// </summary>
[TestFixture]
internal class MasterTreeSuiteValuesTest
{
    /// <summary>The strengtheners and their suite values at levels 1, 10 and 20.</summary>
    private static readonly (SkillNumber Number, float Level1, float Level10, float Level20)[] Strengtheners =
    [
        (SkillNumber.CycloneStrengthener, 6.32f, 39.17f, 53.2f),
        (SkillNumber.SlashStrengthener, 8.83f, 52.62f, 71.33f),
        (SkillNumber.FallingSlashStreng, 8.83f, 52.62f, 71.33f),
        (SkillNumber.LungeStrengthener, 8.83f, 52.62f, 71.33f),
        (SkillNumber.TwistingSlashStreng, 8.83f, 52.62f, 71.33f),
        (SkillNumber.FlameStrengthener, 8.83f, 52.62f, 71.33f),
        (SkillNumber.LightningStrengthener, 8.83f, 52.62f, 71.33f),
        (SkillNumber.BlastStrengthener, 8.83f, 52.62f, 71.33f),
        (SkillNumber.EvilSpiritStreng, 6.32f, 39.17f, 53.2f),
        (SkillNumber.TripleShotStrengthener, 6.32f, 39.17f, 53.2f),
        (SkillNumber.PenetrationStrengthener, 6.32f, 39.17f, 53.2f),
        (SkillNumber.BowStrengthener, 6.32f, 39.17f, 53.2f),
        (SkillNumber.CycloneStrengthenerDuelMaster, 6.32f, 39.17f, 53.2f),
        (SkillNumber.BlastStrengthenerDuelMaster, 6.32f, 39.17f, 53.2f),
        (SkillNumber.EvilSpiritStrengthenerDuelMaster, 6.32f, 39.17f, 53.2f),
        (SkillNumber.FireBurstStreng, 6.32f, 39.17f, 53.2f),
        (SkillNumber.ForceWaveStreng, 8.83f, 52.62f, 71.33f),
    ];

    private static readonly SkillNumber[] DurabilityReductionSkills =
    [
        SkillNumber.DurabilityReduction1,
        SkillNumber.DurabilityReduction2,
        SkillNumber.DurabilityReduction1FistMaster,
        SkillNumber.DurabilityReduction2FistMaster,
    ];

    /// <summary>A new database has the suites' strengthener values.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NewDatabaseHasTheSuitesStrengthenerValuesAsync()
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        AssertStrengthenerValues(gameConfiguration);
    }

    /// <summary>The update changes the old values; a formula the host changed stays.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpdateChangesTheOldStrengthenerValuesAsync()
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        foreach (var (number, oldFormula, _) in StrengthenerDamageFromSuitesUpdatePlugIn.Changes)
        {
            Definition(gameConfiguration, number).ValueFormula = oldFormula;
            Definition(gameConfiguration, number).DisplayValueFormula = oldFormula;
        }

        const string hostFormula = "level * 3";
        Definition(gameConfiguration, SkillNumber.SlashStrengthener).ValueFormula = hostFormula;

        await new StrengthenerDamageFromSuitesUpdatePlugIn().ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(Definition(gameConfiguration, SkillNumber.SlashStrengthener).ValueFormula, Is.EqualTo(hostFormula), "the host's own formula stays");
        Definition(gameConfiguration, SkillNumber.SlashStrengthener).ValueFormula = SkillsInitializer.Formula883;
        AssertStrengthenerValues(gameConfiguration);
    }

    /// <summary>A new database has the suites' flat Durability Reduction (1)/(2) values and no neutral base multiplier.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NewDatabaseHasFlatDurabilityReductionAsync()
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        AssertDurabilityReduction(gameConfiguration);
    }

    /// <summary>The update turns the old multiplier into the flat value and removes the base value 1.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpdateMakesDurabilityReductionFlatAsync()
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        foreach (var number in DurabilityReductionSkills)
        {
            Definition(gameConfiguration, number).ValueFormula = DurabilityReductionFlatUpdatePlugIn.OldFormula;
            Definition(gameConfiguration, number).DisplayValueFormula = DurabilityReductionFlatUpdatePlugIn.OldFormula;
        }

        foreach (var characterClass in gameConfiguration.CharacterClasses)
        {
            characterClass.BaseAttributeValues.Add(context.CreateNew<ConstValueAttribute>(1f, Stats.WeaponAndArmorDurationIncrease.GetPersistent(gameConfiguration), AggregateType.AddRaw));
            characterClass.BaseAttributeValues.Add(context.CreateNew<ConstValueAttribute>(1f, Stats.JewelryAndWingsDurationIncrease.GetPersistent(gameConfiguration), AggregateType.AddRaw));
        }

        await new DurabilityReductionFlatUpdatePlugIn().ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        AssertDurabilityReduction(gameConfiguration);
    }

    private static void AssertDurabilityReduction(GameConfiguration gameConfiguration)
    {
        foreach (var number in DurabilityReductionSkills)
        {
            var skill = gameConfiguration.Skills.First(s => s.Number == (short)number);
            Assert.That(ValueAt(skill, 1), Is.EqualTo(12.04f).Within(0.01f), $"{number} level 1");
            Assert.That(ValueAt(skill, 10), Is.EqualTo(66.78f).Within(0.01f), $"{number} level 10");
            Assert.That(ValueAt(skill, 20), Is.EqualTo(90.16f).Within(0.01f), $"{number} level 20");
            Assert.That(skill.MasterDefinition!.DisplayValueFormula, Is.EqualTo(skill.MasterDefinition.ValueFormula));
        }

        var stats = new[] { Stats.WeaponAndArmorDurationIncrease.Id, Stats.JewelryAndWingsDurationIncrease.Id };
        Assert.That(
            gameConfiguration.CharacterClasses.SelectMany(c => c.BaseAttributeValues).Where(v => v.Definition is { } d && stats.Contains(d.Id)),
            Is.Empty,
            "no neutral base multiplier");
    }

    private static void AssertStrengthenerValues(GameConfiguration gameConfiguration)
    {
        Assert.That(Strengtheners, Has.Length.EqualTo(17));
        foreach (var (number, level1, level10, level20) in Strengtheners)
        {
            var skill = gameConfiguration.Skills.First(s => s.Number == (short)number);
            Assert.That(skill.MasterDefinition!.DisplayValueFormula, Is.EqualTo(skill.MasterDefinition.ValueFormula), number.ToString());
            Assert.That(ValueAt(skill, 1), Is.EqualTo(level1).Within(0.01f), $"{number} level 1");
            Assert.That(ValueAt(skill, 10), Is.EqualTo(level10).Within(0.01f), $"{number} level 10");
            Assert.That(ValueAt(skill, 20), Is.EqualTo(level20).Within(0.01f), $"{number} level 20");
        }
    }

    private static float ValueAt(Skill skill, int level) => new SkillEntry { Skill = skill, Level = level }.CalculateValue();

    private static MasterSkillDefinition Definition(GameConfiguration gameConfiguration, SkillNumber number)
        => gameConfiguration.Skills.First(s => s.Number == (short)number).MasterDefinition!;
}

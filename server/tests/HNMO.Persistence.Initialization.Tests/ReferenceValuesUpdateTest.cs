// <copyright file="ReferenceValuesUpdateTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence.Initialization.CharacterClasses;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using HNMO.Persistence.InMemory;

/// <summary>
/// Tests Rage Fighter dual-wield multipliers, Medusa (561) level/resistances, and Secret of the Dark Stone monster level.
/// </summary>
[TestFixture]
internal class ReferenceValuesUpdateTest
{
    /// <summary>
    /// Verifies that a newly initialized Season 6 database has the corrected values while DK and MG remain at 55%.
    /// </summary>
    [Test]
    public async Task NewDatabaseHasCorrectedReferenceValuesAsync()
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;

        foreach (var number in new[] { CharacterClassNumber.RageFighter, CharacterClassNumber.FistMaster })
        {
            var minRel = GetDoubleWieldMinRelationship(gameConfiguration, number);
            var maxRel = GetDoubleWieldMaxRelationship(gameConfiguration, number);
            Assert.That(minRel.InputOperand, Is.EqualTo(0.60f).Within(0.0001f), number.ToString());
            Assert.That(maxRel, Is.Not.Null, number.ToString());
            Assert.That(maxRel!.InputOperand, Is.EqualTo(0.65f / 0.60f).Within(0.0001f), number.ToString());
        }

        foreach (var number in new[] { CharacterClassNumber.DarkKnight, CharacterClassNumber.BladeKnight, CharacterClassNumber.BladeMaster, CharacterClassNumber.MagicGladiator, CharacterClassNumber.DuelMaster })
        {
            var minRel = GetDoubleWieldMinRelationship(gameConfiguration, number);
            Assert.That(minRel.InputOperand, Is.EqualTo(0.55f).Within(0.0001f), number.ToString());
            Assert.That(GetDoubleWieldMaxRelationship(gameConfiguration, number), Is.Null, number.ToString());
        }

        var medusa = gameConfiguration.Monsters.Single(m => m.Number == 561);
        Assert.That(GetMonsterAttribute(medusa, Stats.Level), Is.EqualTo(175f));
        Assert.That(GetMonsterAttribute(medusa, Stats.IceResistance), Is.EqualTo(254f / 255).Within(0.0001f));
        Assert.That(GetMonsterAttribute(medusa, Stats.PoisonResistance), Is.EqualTo(254f / 255).Within(0.0001f));

        var darkStoneGroup = GetDarkStoneDropGroup(gameConfiguration);
        Assert.That(darkStoneGroup.MinimumMonsterLevel, Is.EqualTo(72));
        Assert.That(darkStoneGroup.MaximumMonsterLevel, Is.EqualTo(108));
    }

    /// <summary>
    /// Verifies that the update plug-in migrates old values on existing databases, is idempotent, and preserves host-modified values.
    /// </summary>
    [Test]
    public async Task UpdateMigratesOldValuesAndPreservesHostCustomizationsAsync()
    {
        var (context, gameConfiguration) = await CreateSeason6ConfigurationAsync().ConfigureAwait(false);
        using var _ = context;

        // Revert to old defaults for RageFighter, Medusa, and Secret of the Dark Stone; customize FistMaster to simulate host edit.
        var rf = CharacterClassNumber.RageFighter;
        GetDoubleWieldMinRelationship(gameConfiguration, rf).InputOperand = 0.55f;
        var rfClass = gameConfiguration.CharacterClasses.Single(c => c.Number == (byte)rf);
        var rfMax = GetDoubleWieldMaxRelationship(gameConfiguration, rf);
        if (rfMax is not null)
        {
            rfClass.AttributeCombinations.Remove(rfMax);
        }

        GetDoubleWieldMinRelationship(gameConfiguration, CharacterClassNumber.FistMaster).InputOperand = 0.52f;

        var medusa = gameConfiguration.Monsters.Single(m => m.Number == 561);
        SetMonsterAttribute(medusa, Stats.Level, 148f);
        SetMonsterAttribute(medusa, Stats.IceResistance, 150f / 255);
        SetMonsterAttribute(medusa, Stats.PoisonResistance, 250f / 255);

        var darkStoneGroup = GetDarkStoneDropGroup(gameConfiguration);
        darkStoneGroup.MinimumMonsterLevel = 78;

        var update = new ReferenceValuesUpdatePlugIn();
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.That(GetDoubleWieldMinRelationship(gameConfiguration, rf).InputOperand, Is.EqualTo(0.60f).Within(0.0001f));
        Assert.That(GetDoubleWieldMaxRelationship(gameConfiguration, rf)?.InputOperand, Is.EqualTo(0.65f / 0.60f).Within(0.0001f));
        Assert.That(GetDoubleWieldMinRelationship(gameConfiguration, CharacterClassNumber.FistMaster).InputOperand, Is.EqualTo(0.52f).Within(0.0001f), "Host-customized operand must stay.");

        Assert.That(GetMonsterAttribute(medusa, Stats.Level), Is.EqualTo(175f));
        Assert.That(GetMonsterAttribute(medusa, Stats.IceResistance), Is.EqualTo(254f / 255).Within(0.0001f));
        Assert.That(GetMonsterAttribute(medusa, Stats.PoisonResistance), Is.EqualTo(254f / 255).Within(0.0001f));
        Assert.That(darkStoneGroup.MinimumMonsterLevel, Is.EqualTo(72));
    }

    private static AttributeRelationship GetDoubleWieldMinRelationship(GameConfiguration gameConfiguration, CharacterClassNumber number)
    {
        var characterClass = gameConfiguration.CharacterClasses.Single(c => c.Number == (byte)number);
        return characterClass.AttributeCombinations.Single(r =>
            r.TargetAttribute == Stats.PhysicalBaseDmgIncrease
            && r.InputAttribute == Stats.HasDoubleWield
            && r.AggregateType == AggregateType.Multiplicate
            && Math.Abs(r.InputOperand - 0.5f) > 0.0001f);
    }

    private static AttributeRelationship? GetDoubleWieldMaxRelationship(GameConfiguration gameConfiguration, CharacterClassNumber number)
    {
        var characterClass = gameConfiguration.CharacterClasses.Single(c => c.Number == (byte)number);
        return characterClass.AttributeCombinations.FirstOrDefault(r =>
            r.TargetAttribute == Stats.MaximumPhysBaseDmg
            && r.InputAttribute == Stats.HasDoubleWield
            && r.AggregateType == AggregateType.Multiplicate);
    }

    private static float GetMonsterAttribute(MonsterDefinition monster, AttributeDefinition attribute)
        => monster.Attributes.Single(a => a.AttributeDefinition == attribute).Value;

    private static void SetMonsterAttribute(MonsterDefinition monster, AttributeDefinition attribute, float value)
        => monster.Attributes.Single(a => a.AttributeDefinition == attribute).Value = value;

    private static DropItemGroup GetDarkStoneDropGroup(GameConfiguration gameConfiguration)
    {
        var quest = gameConfiguration.Monsters
            .SelectMany(m => m.Quests)
            .Single(q =>
                q.Group == 0
                && q.Number == 3
                && q.QualifiedCharacter?.Number == (byte)CharacterClassNumber.BladeKnight);
        return quest.RequiredItems.Single().DropItemGroup!;
    }

    private static async Task<(IContext Context, GameConfiguration GameConfiguration)> CreateSeason6ConfigurationAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        var dataInitialization = new VersionSeasonSix.DataInitialization(contextProvider, new NullLoggerFactory());
        await dataInitialization.CreateInitialDataAsync(1, true).ConfigureAwait(false);

        var context = contextProvider.CreateNewContext();
        var gameConfiguration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        return (context, gameConfiguration);
    }
}

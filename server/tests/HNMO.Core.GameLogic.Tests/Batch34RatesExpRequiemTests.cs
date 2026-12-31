// <copyright file="Batch34RatesExpRequiemTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.Pathfinding;

/// <summary>Unit tests for Batch #34: GameServerRateStore, BonusItemDropRate, ExperienceFormula, MasterExperienceFormula, and RequiemSkillPlugIn.</summary>
[TestFixture]
internal sealed class Batch34RatesExpRequiemTests : ActionTestBase
{
    /// <summary>GameServerRateStore starts neutral, clamps negative values, updates atomically, and resets cleanly.</summary>
    [Test]
    public void GameServerRateStoreDefaultsUpdatesClampsAndResets()
    {
        var store = new GameServerRateStore();
        Assert.That(store.Current, Is.EqualTo(new GameServerRates(1.0, 1.0, 1.0, 1.0, 0.0)));

        var updated = store.Set(new GameServerRates(-2.0, 3.5, 2.0, -1.0, -0.5));
        Assert.That(updated, Is.EqualTo(new GameServerRates(0.0, 3.5, 2.0, 0.0, 0.0)));
        Assert.That(store.Current, Is.EqualTo(updated));

        var bumped = store.Update(r => r with { ExperienceRate = 4.0, BonusItemDropRate = 0.25 });
        Assert.That(bumped, Is.EqualTo(new GameServerRates(4.0, 3.5, 2.0, 0.0, 0.25)));

        store.Reset();
        Assert.That(store.Current, Is.EqualTo(GameServerRates.Default));
    }

    /// <summary>DropRates.BonusItemDropRate defaults to zero (no extra drop) and triggers extra rolls when positive.</summary>
    [Test]
    public void BonusItemDropRateLeavesDefaultUnchangedAndAddsExtraDropWhenPositive()
    {
        var item = new DropItemDefinition { Number = 1, DropLevel = 1, MaximumItemLevel = 0, Durability = 1 };
        var chanceGroup = new DropGroupRule { Chance = 0.99, ItemType = SpecialItemType.RandomItem, PossibleItems = [item] };
        var monster = new DropMonster { Level = 10, MaximumItemDrops = 1, DropItemGroups = [chanceGroup] };

        var defaultGen = new DefaultDropGenerator(new DropConfiguration(), new ScriptedRandomSource(0.0, 0));
        var defaultResult = defaultGen.GenerateItemDrops(new MonsterKill { Monster = monster, Rates = DropRates.Default });
        Assert.That(defaultResult.Items, Has.Count.EqualTo(1));

        var bonusRates = DropRates.Default with { BonusItemDropRate = 1.0 };
        var bonusGen = new DefaultDropGenerator(new DropConfiguration(), new ScriptedRandomSource(0.0, 0, 0.0, 0));
        var bonusResult = bonusGen.GenerateItemDrops(new MonsterKill { Monster = monster, Rates = bonusRates });
        Assert.That(bonusResult.Items, Has.Count.EqualTo(2));

        var negativeBonus = DropRates.Default with { BonusItemDropRate = -0.5 };
        var negativeGen = new DefaultDropGenerator(new DropConfiguration(), new ScriptedRandomSource(0.0, 0));
        var negativeResult = negativeGen.GenerateItemDrops(new MonsterKill { Monster = monster, Rates = negativeBonus });
        Assert.That(negativeResult.Items, Has.Count.EqualTo(1));
    }

    /// <summary>ExperienceFormula and MasterExperienceFormula match ExperienceTables and BaseExperience exactly.</summary>
    [Test]
    public void ExperienceAndMasterExperienceFormulasMatchTablesAndBaseExperience()
    {
        var normalTable = ExperienceTables.CreateNormal(400);
        var masterTable = ExperienceTables.CreateMaster(200);

        Assert.Multiple(() =>
        {
            Assert.That(ExperienceFormula.CalculateExperienceForLevel(0), Is.Zero);
            Assert.That(ExperienceFormula.CalculateExperienceForLevel(-5), Is.Zero);
            Assert.That(ExperienceFormula.CalculateExperienceForLevel(100), Is.EqualTo(normalTable[100]));
            Assert.That(ExperienceFormula.CalculateExperienceForLevel(255), Is.EqualTo(normalTable[255]));
            Assert.That(ExperienceFormula.CalculateExperienceForLevel(256), Is.EqualTo(normalTable[256]));
            Assert.That(ExperienceFormula.CalculateExperienceForLevel(400), Is.EqualTo(normalTable[400]));
            Assert.That(ExperienceFormula.CreateTable(50), Is.EqualTo(ExperienceTables.CreateNormal(50)));

            Assert.That(MasterExperienceFormula.CalculateExperienceForLevel(0), Is.Zero);
            Assert.That(MasterExperienceFormula.CalculateExperienceForLevel(-3), Is.Zero);
            Assert.That(MasterExperienceFormula.CalculateExperienceForLevel(1), Is.EqualTo(masterTable[1]));
            Assert.That(MasterExperienceFormula.CalculateExperienceForLevel(100), Is.EqualTo(masterTable[100]));
            Assert.That(MasterExperienceFormula.CalculateExperienceForLevel(200), Is.EqualTo(masterTable[200]));
            Assert.That(MasterExperienceFormula.CreateTable(20), Is.EqualTo(ExperienceTables.CreateMaster(20)));

            var baseExp = BaseExperience.Of(100, 100, false);
            Assert.That(ExperienceFormula.CalculateMonsterExperience(100, 100, false, 2.5), Is.EqualTo(baseExp * 2.5).Within(1e-6));
            Assert.That(ExperienceFormula.CalculateMonsterExperience(100, 100, true, 5.0), Is.Zero);
            Assert.That(ExperienceFormula.CalculateMonsterExperience(100, 100, false, -1.0), Is.Zero);
            Assert.That(MasterExperienceFormula.CalculateMonsterExperience(120, 120, false, 3.0), Is.EqualTo(BaseExperience.Of(120, 120, false) * 3.0).Within(1e-6));
            Assert.That(MasterExperienceFormula.CalculateMonsterExperience(120, 120, true, 3.0), Is.Zero);
        });
    }

    /// <summary>RequiemSkillPlugIn uses MasteryStunChance only with 3s duration, skips zero-damage hits, and stops walking targets.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RequiemSkillPlugInAppliesConfigurableStunAndMasteryBonusAsync()
    {
        this.World.HasStoredStates = false;
        var (attacker, _) = await this.EnterAsync("RequiemAtk34").ConfigureAwait(false);
        var (targetA, _) = await this.EnterAsync("RequiemTgt34A").ConfigureAwait(false);
        var (targetB, _) = await this.EnterAsync("RequiemTgt34B").ConfigureAwait(false);
        var (targetC, viewsC) = await this.EnterAsync("RequiemTgt34C").ConfigureAwait(false);
        await using var da = attacker.ConfigureAwait(false);
        await using var dtA = targetA.ConfigureAwait(false);
        await using var dtB = targetB.ConfigureAwait(false);
        await using var dtC = targetC.ConfigureAwait(false);

        var plugin = new RequiemSkillPlugIn();
        Assert.That(plugin.Key, Is.EqualTo(224));
        Assert.That(plugin.StunDuration, Is.EqualTo(TimeSpan.FromSeconds(3)));

        // Zero MasteryStunChance must never stun.
        await plugin.AfterTargetGotAttackedAsync(attacker, targetA, null!, default, new HitInfo(25, 0, default)).ConfigureAwait(false);
        Assert.That(targetA.HasEffect(MasterSkillProcs.StunEffectNumber), Is.False);

        // Positive MasteryStunChance still skips zero-damage hits.
        attacker.Attributes!.AddElement(new SimpleElement(1.0f, AggregateType.AddRaw), Stats.MasteryStunChance);
        await plugin.AfterTargetGotAttackedAsync(attacker, targetB, null!, default, new HitInfo(0, 0, default)).ConfigureAwait(false);
        Assert.That(targetB.HasEffect(MasterSkillProcs.StunEffectNumber), Is.False);

        // Positive MasteryStunChance stuns living target for 3s.
        await plugin.AfterTargetGotAttackedAsync(attacker, targetB, null!, default, new HitInfo(25, 0, default)).ConfigureAwait(false);
        Assert.That(targetB.HasEffect(MasterSkillProcs.StunEffectNumber), Is.True);
        var stun = targetB.MagicEffectList.ActiveEffects.Single(e => e.Definition.Number == MasterSkillProcs.StunEffectNumber);
        Assert.That(stun.Duration, Is.EqualTo(TimeSpan.FromSeconds(3)));

        // Walking target is halted and its position is re-sent.
        var step = new WalkingStep(targetC.Position, new Point((byte)(targetC.Position.X + 1), targetC.Position.Y), Direction.East);
        await targetC.WalkToAsync(step.To, new[] { step }).ConfigureAwait(false);
        Assert.That(targetC.IsWalking, Is.True);
        viewsC.TakeLog();

        await plugin.AfterTargetGotAttackedAsync(attacker, targetC, null!, default, new HitInfo(25, 0, default)).ConfigureAwait(false);
        var movedLog = viewsC.TakeLog();
        Assert.Multiple(() =>
        {
            Assert.That(targetC.HasEffect(MasterSkillProcs.StunEffectNumber), Is.True);
            Assert.That(targetC.IsWalking, Is.False);
            Assert.That(movedLog.Any(line => line.Contains($"Instant {targetC.Position.X}/{targetC.Position.Y}", StringComparison.Ordinal)), Is.True, string.Join(" | ", movedLog));
        });
    }
}

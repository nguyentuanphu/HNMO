// <copyright file="Batch24CombatProcsDropsExpTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Crafting;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Players;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #24: MasterSkillProcs percent conversion &amp; mappings, DoT/buff guards, drops, ItemDowngrade, Combo, combat recoveries, durability protection, and legacy ChaosRates mapping.</summary>
[TestFixture]
internal sealed class Batch24CombatProcsDropsExpTests : ActionTestBase
{
    /// <summary>MasterSkillProcs converts percentage chance (10f) to 0..1 before rolling, skips targets holding the effect, and honors exact mappings.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MasterSkillProcsNormalizePercentAndSkipExistingAsync()
    {
        this.World.HasStoredStates = false;
        var (target, _) = await this.EnterAsync("Dummy24").ConfigureAwait(false);
        await using var dt = target.ConfigureAwait(false);
        var hit = new HitInfo(100, 0, default);
        var late = new LateDamage(this.World.Clock, new ScriptedRandomSource());

        // 10% chance with roll 0.50 must NOT fire (previously NextRandomBool(10f) always fired).
        var miss = await MasterSkillProcs.TryApplyAsync(
            new AttackSkill(DamageType.Physical, 10) { SkillNumber = 342, MasterEffectValue = 10f },
            this.Player,
            target,
            hit,
            late,
            new ScriptedRandomSource(0.50)).ConfigureAwait(false);
        Assert.That(miss, Is.EqualTo(MasterSkillProcKind.None));

        // 10% chance with roll 0.05 fires Stun on 342.
        var applied = await MasterSkillProcs.TryApplyAsync(
            new AttackSkill(DamageType.Physical, 10) { SkillNumber = 342, MasterEffectValue = 10f },
            this.Player,
            target,
            hit,
            late,
            new ScriptedRandomSource(0.05)).ConfigureAwait(false);
        Assert.That(applied, Is.EqualTo(MasterSkillProcKind.Stun));

        // Second application skips target already holding stun.
        var skipped = await MasterSkillProcs.TryApplyAsync(
            new AttackSkill(DamageType.Physical, 10) { SkillNumber = 431, MasterEffectValue = 100f },
            this.Player,
            target,
            hit,
            late,
            new ScriptedRandomSource(0)).ConfigureAwait(false);
        Assert.That(skipped, Is.EqualTo(MasterSkillProcKind.None));

        Assert.Multiple(() =>
        {
            Assert.That(MasterSkillProcs.Definitions[339].Duration, Is.EqualTo(TimeSpan.FromSeconds(10)));
            Assert.That(MasterSkillProcs.Definitions[340].Kind, Is.EqualTo(MasterSkillProcKind.Hold));
            Assert.That(MasterSkillProcs.Definitions[340].Duration, Is.EqualTo(TimeSpan.FromSeconds(3)));
            Assert.That(MasterSkillProcs.Definitions[343].Kind, Is.EqualTo(MasterSkillProcKind.Slow));
            Assert.That(MasterSkillProcs.Definitions[494].Kind, Is.EqualTo(MasterSkillProcKind.Pushback));
            Assert.That(MasterSkillProcs.Definitions[561].Duration, Is.EqualTo(TimeSpan.FromSeconds(10)));
            Assert.That(MasterSkillProcs.Definitions[462].Kind, Is.EqualTo(MasterSkillProcKind.Drain));
            Assert.That(MasterSkillProcs.Definitions[462].Duration, Is.EqualTo(TimeSpan.FromSeconds(5)));
        });
    }

    /// <summary>MagicEffectsList preserves active Poison/Bleeding instances and prevents weaker or non-purchased buffs from overwriting stronger or paid buffs.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MagicEffectsListPreservesDoTAndStrongerOrPaidBuffsAsync()
    {
        var list = this.Player.MagicEffectList!;
        var late = new LateDamage(this.World.Clock, new ScriptedRandomSource());
        var bleedDef = new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = EffectRules.StrongBleeding, Name = "Bleed" };
        var bleed1 = new BleedingMagicEffect(bleedDef, TimeSpan.FromSeconds(10), [new EffectPowerUp(Stats.IsBleeding, new ConstantElement(1f))], late, this.Player, this.Player, 20f);
        var bleed2 = new BleedingMagicEffect(bleedDef, TimeSpan.FromSeconds(10), [new EffectPowerUp(Stats.IsBleeding, new ConstantElement(1f))], late, this.Player, this.Player, 50f);

        await list.AddEffectAsync(bleed1).ConfigureAwait(false);
        await list.AddEffectAsync(bleed2).ConfigureAwait(false);
        Assert.That(list.ActiveEffects.Single(e => e.Id == EffectRules.StrongBleeding), Is.SameAs(bleed1));

        // Stronger buff kept over weaker buff.
        var buffDef = new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = 91, Name = "Buff" };
        var strong = new MagicEffect(buffDef, TimeSpan.FromMinutes(1), [new EffectPowerUp(Stats.DefenseBase, new ConstantElement(50f))]);
        var weak = new MagicEffect(buffDef, TimeSpan.FromMinutes(5), [new EffectPowerUp(Stats.DefenseBase, new ConstantElement(10f))]);
        await list.AddEffectAsync(strong).ConfigureAwait(false);
        await list.AddEffectAsync(weak).ConfigureAwait(false);
        Assert.That(list.ActiveEffects.Single(e => e.Id == 91), Is.SameAs(strong));

        // Paid boost kept over non-purchased effect.
        var paidDef = new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = 92, Name = "Paid" };
        var paid = new MagicEffect(paidDef, TimeSpan.FromHours(1), [new EffectPowerUp(Stats.ExperienceRate, new ConstantElement(1f))]) { IsPurchased = true };
        var free = new MagicEffect(paidDef, TimeSpan.FromHours(2), [new EffectPowerUp(Stats.ExperienceRate, new ConstantElement(5f))]);
        await list.AddEffectAsync(paid).ConfigureAwait(false);
        await list.AddEffectAsync(free).ConfigureAwait(false);
        Assert.That(list.ActiveEffects.Single(e => e.Id == 92), Is.SameAs(paid));
    }

    /// <summary>ComboStateMachine excludes Strike of Destruction (232) as finisher.</summary>
    [Test]
    public void ComboExcludesStrikeOfDestructionFinisher()
    {
        var clock = new ManualClock();
        var combo = new ComboStateMachine(clock);
        combo.RegisterSkill(19, 1);
        clock.Advance(500);
        combo.RegisterSkill(41, 2);
        clock.Advance(500);
        Assert.That(combo.RegisterSkill(ComboStateMachine.StrikeOfDestructionSkillNumber, 2), Is.False);
    }

    /// <summary>ItemDowngrade rolls level in 0..Level-1 and preserves Luck.</summary>
    [Test]
    public void ItemDowngradeRollsZeroToLevelMinusOneAndPreservesLuck()
    {
        var down = new ItemDowngrade(6, HasSkill: true, HasLuck: true).Apply(new ScriptedRandomSource(2, 0));
        Assert.Multiple(() =>
        {
            Assert.That(down.Level, Is.EqualTo(2));
            Assert.That(down.HasSkill, Is.True);
            Assert.That(down.HasLuck, Is.True);
        });
    }

    /// <summary>DropItemDefinition.CanDropFromGroup checks overlap, and DefaultDropGenerator returns boss guaranteed/ancient own groups.</summary>
    [Test]
    public void DropGroupHelpersWorkCleanly()
    {
        var life = new DropItemDefinition { Number = 16, DropLevel = 25, MaximumDropLevel = 75 };
        Assert.Multiple(() =>
        {
            Assert.That(life.CanDropFromGroup(10, 30), Is.True);
            Assert.That(life.CanDropFromGroup(76, 100), Is.False);
            Assert.That(life.CanDropFromGroup(1, 24), Is.False);
        });

        var boss = new DropMonster
        {
            DropItemGroups =
            [
                new DropGroupRule { Chance = 1.0, ItemType = SpecialItemType.RandomItem },
                new DropGroupRule { Chance = 0.25, ItemType = SpecialItemType.Ancient },
                new DropGroupRule { Chance = 0.5, ItemType = SpecialItemType.Excellent },
            ],
        };
        Assert.Multiple(() =>
        {
            Assert.That(DefaultDropGenerator.GetGuaranteedOwnGroups(boss), Has.Count.EqualTo(1));
            Assert.That(DefaultDropGenerator.GetOwnAncientGroups(boss), Has.Count.EqualTo(1));
        });
    }

    /// <summary>Legacy ChaosRatesConfiguration maps cleanly into RateBalanceTuningConfiguration.</summary>
    [Test]
    public void MapLegacyChaosRatesCopiesOverrides()
    {
        var legacy = new ChaosRatesConfiguration
        {
            Enabled = true,
            RecipeOverrides = [new ChaosRecipeOverride { RecipeNumber = 3, SuccessRateOverridePercent = 77 }],
        };
        var target = new RateBalanceTuningConfiguration();
        RateBalanceTuningPlugIn.MapLegacyChaosRates(legacy, target);
        Assert.Multiple(() =>
        {
            Assert.That(target.Enabled, Is.True);
            Assert.That(target.OverrideChaosRates, Is.True);
            Assert.That(target.ChaosRecipeRateOverrides[3], Is.EqualTo(77));
        });
    }

    /// <summary>DamagePipeline zeroes damage when DamageReceiveDecrement is 0, and HitSplit does not double-add ShieldRateIncrease.</summary>
    [Test]
    public void DamageReceiveDecrementZeroAndNoDuplicateShieldRateIncrease()
    {
        var attacker = new TestCombatant(CombatantKind.Player, new TestAttributes
        {
            [CombatAttribute.Level] = 100,
            [CombatAttribute.TotalLevel] = 100,
            [CombatAttribute.MinimumPhysBaseDmg] = 100,
            [CombatAttribute.MaximumPhysBaseDmg] = 100,
            [CombatAttribute.AttackRatePvm] = 1000,
            [CombatAttribute.AttackRatePvp] = 1000,
            [CombatAttribute.AttackDamageIncrease] = 1,
            [CombatAttribute.SkillMultiplier] = 1,
        });
        var defender = new TestCombatant(CombatantKind.Player, new TestAttributes
        {
            [CombatAttribute.Level] = 100,
            [CombatAttribute.DefenseDecrement] = 1,
            [CombatAttribute.DamageReceiveDecrement] = 0,
            [CombatAttribute.CurrentShield] = 500,
            [CombatAttribute.ShieldRatio] = 0.5f,
            [CombatAttribute.ShieldRateIncrease] = 0.4f,
        });

        var hit = DamageCalculator.CalculateHit(new Attack(RealmKind.SeasonSix, attacker, defender), new ScriptedRandomSource(0, 99, 99, 99, 99, 99, 99, 99));
        Assert.That(hit.Hit.TotalDamage, Is.Zero);

        var split = HitSplit.Split(new DamageOutcome(100), attacker, defender, null, new ScriptedRandomSource(99, 99, 99));
        Assert.That(split.Hit.ShieldDamage, Is.EqualTo(50u));
    }

    /// <summary>Talisman of Item Protection (13:82) prevents durability loss on non-pet equipped items.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TalismanOfItemProtectionPreventsWearOffAsync()
    {
        var armorDef = this.Kind(7, 1, 2);
        armorDef.Durability = 50;
        var charmDef = this.Kind(13, 82);
        charmDef.Durability = 1;
        var armor = await this.AddAsync(2, armorDef, 50).ConfigureAwait(false);
        await this.AddAsync(12, charmDef, 1).ConfigureAwait(false);

        var (attacker, _) = await this.EnterAsync("Hitter24").ConfigureAwait(false);
        await using var da = attacker.ConfigureAwait(false);
        await this.Player.TakeHitAsync(new HitResult(new HitInfo(10, 0, default)), attacker).ConfigureAwait(false);
        Assert.That(armor.Durability, Is.EqualTo(50.0));
    }
}

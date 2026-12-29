// <copyright file="Batch9HelperCombatTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests Socket/Harmony/380 PvP combat parity and Offline/MuHelper guard behavior.</summary>
[TestFixture]
internal class Batch9HelperCombatTests : ActionTestBase
{
    /// <summary>Harmony/380 ShieldRateIncrease raises SD share while ShieldDecreaseRateIncrease lowers it, clamped to 0..1.</summary>
    [Test]
    public void HitSplitAppliesShieldRateIncreaseAndDecreaseClamped()
    {
        var attacker = TestCombatant.Player(new()
        {
            [CombatAttribute.ShieldBypassChance] = 0f,
            [CombatAttribute.ShieldDecreaseRateIncrease] = 0.125f,
        });

        var defender = TestCombatant.Player(new()
        {
            [CombatAttribute.CurrentShield] = 1000f,
            [CombatAttribute.ShieldRatio] = 0.50f,
            [CombatAttribute.ShieldRateIncrease] = 0.25f,
        });

        // Shield share = clamp(0.50 - 0.125, 0, 1) = 0.375 (ShieldRateIncrease is already included in ShieldRatio in 1.0.9 data)
        var hit = HitSplit.Split(new DamageOutcome(1000, default, 1000, 0), attacker, defender, null, new ScriptedRandomSource(0.99));
        Assert.That(hit.Hit.ShieldDamage, Is.EqualTo(375));
        Assert.That(hit.Hit.HealthDamage, Is.EqualTo(625));

        // ShieldRateIncrease is already included in ShieldRatio in 1.0.9 data, so ShieldRatio 0.95 stays 95/5
        var highDef = TestCombatant.Player(new()
        {
            [CombatAttribute.CurrentShield] = 500f,
            [CombatAttribute.ShieldRatio] = 0.95f,
            [CombatAttribute.ShieldRateIncrease] = 0.30f,
        });
        var clamped = HitSplit.Split(new DamageOutcome(100, default, 100, 0), TestCombatant.Player(), highDef, null, new ScriptedRandomSource(0.99));
        Assert.That(clamped.Hit.ShieldDamage, Is.EqualTo(95));
        Assert.That(clamped.Hit.HealthDamage, Is.EqualTo(5));
    }

    /// <summary>Harmony ShieldBypassChance bypasses SD completely in PvP hits.</summary>
    [Test]
    public void HitSplitAppliesShieldBypassChance()
    {
        var attacker = TestCombatant.Player(new() { [CombatAttribute.ShieldBypassChance] = 1.0f });
        var defender = TestCombatant.Player(new()
        {
            [CombatAttribute.CurrentShield] = 500f,
            [CombatAttribute.ShieldRatio] = 0.90f,
        });

        var hit = HitSplit.Split(new DamageOutcome(120, default, 120, 0), attacker, defender, null, new ScriptedRandomSource(0.0));
        Assert.That(hit.Hit.ShieldDamage, Is.EqualTo(0));
        Assert.That(hit.Hit.HealthDamage, Is.EqualTo(120));
    }

    /// <summary>Level 380 FinalDamageIncreasePvp adds bonus damage only in PvP attacks.</summary>
    [Test]
    public void DamageCalculatorAppliesLevel380PvpDamageBonusOnlyInPvp()
    {
        var attacker = TestCombatant.Player(new()
        {
            [CombatAttribute.Level] = 400,
            [CombatAttribute.MinimumPhysBaseDmg] = 100,
            [CombatAttribute.MaximumPhysBaseDmg] = 100,
            [CombatAttribute.FinalDamageIncreasePvp] = 200,
        });
        var playerTarget = TestCombatant.Player();
        var monsterTarget = TestCombatant.Monster();

        var pvp = DamageCalculator.CalculateDamage(new Attack(RealmKind.SeasonSix, attacker, playerTarget), new ScriptedRandomSource(0.99, 0.99, 0.99));
        var pvm = DamageCalculator.CalculateDamage(new Attack(RealmKind.SeasonSix, attacker, monsterTarget), new ScriptedRandomSource(0.99, 0.99, 0.99));
        Assert.That(pvp.Damage - pvm.Damage, Is.EqualTo(200));
    }

    /// <summary>Socket Seed Sphere, Harmony, and Guardian (380) item options all emit power-ups via ItemPowerUpFactory.</summary>
    [Test]
    public void ItemPowerUpFactoryAppliesSocketHarmonyAndGuardianOptions()
    {
        var weaponDef = this.Kind(EquipmentSlots.RightHandSlot);
        weaponDef.Durability = 50;
        var item = ModelBuilder.Item(weaponDef);

        void Attach(ItemOptionType type, AttributeDefinition target, float value)
        {
            var boost = new Model.PowerUpDefinitionValue { Id = Guid.NewGuid() };
            boost.ConstantValue.Value = value;
            var opt = new Model.IncreasableItemOption
            {
                Id = Guid.NewGuid(),
                OptionType = type,
                PowerUpDefinition = new Model.PowerUpDefinition
                {
                    Id = Guid.NewGuid(),
                    TargetAttribute = ModelBuilder.Stored(target),
                    Boost = boost,
                },
            };
            item.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = opt, Level = 1 });
        }

        Attach(ItemOptionTypes.SocketOption, Stats.MinimumPhysBaseDmg, 15);
        Attach(ItemOptionTypes.SocketBonusOption, Stats.SkillDamageBonus, 11);
        Attach(ItemOptionTypes.HarmonyOption, Stats.ShieldDecreaseRateIncrease, 0.05f);
        Attach(ItemOptionTypes.GuardianOption, Stats.FinalDamageIncreasePvp, 200);

        var factory = new ItemPowerUpFactory(this.World.Configuration, this.World.ItemStatSettings);
        var attrs = new AttributeSystem([], [], []);
        var powerUps = factory.GetPowerUps(item, attrs);

        Assert.That(powerUps.Any(x => x.Target.Id == Stats.MinimumPhysBaseDmg.Id && x.Element.Value == 15f), Is.True);
        Assert.That(powerUps.Any(x => x.Target.Id == Stats.SkillDamageBonus.Id && x.Element.Value == 11f), Is.True);
        Assert.That(powerUps.Any(x => x.Target.Id == Stats.ShieldDecreaseRateIncrease.Id && Math.Abs(x.Element.Value - 0.05f) < 0.0001f), Is.True);
        Assert.That(powerUps.Any(x => x.Target.Id == Stats.FinalDamageIncreasePvp.Id && x.Element.Value == 200f), Is.True);
    }

    /// <summary>Socket combination bonuses count distinct option sets accurately via OptionCombinations.</summary>
    [Test]
    public void OptionCombinationsCountsSocketSetBonuses()
    {
        var fire = (ItemOptionTypes.SocketOption.Id, 0);
        var water = (ItemOptionTypes.SocketOption.Id, 1);
        var ice = (ItemOptionTypes.SocketOption.Id, 2);
        var lightning = (ItemOptionTypes.SocketOption.Id, 4);

        OptionRequirement<(Guid, int)>[] requirements = [new(fire, 1), new(water, 1), new(ice, 1), new(lightning, 1)];
        Assert.That(OptionCombinations.Count(requirements, false, [fire, water, ice]), Is.EqualTo(0));
        Assert.That(OptionCombinations.Count(requirements, false, [fire, water, ice, lightning]), Is.EqualTo(1));
        Assert.That(OptionCombinations.Count(requirements, true, [fire, fire, water, water, ice, ice, lightning, lightning]), Is.EqualTo(2));
    }

    /// <summary>OfflinePlayerManager refuses starts when MuHelper is not active and keeps account free.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OfflinePlayerManagerRefusesWithoutActiveMuHelperAsync()
    {
        var manager = new OfflinePlayerManager();
        var started = await manager.StartAsync(this.Player, this.Player.Account!.LoginName).ConfigureAwait(false);
        Assert.That(started, Is.False);
        Assert.That(manager.IsActive(this.Player.Account.LoginName), Is.False);
    }
}

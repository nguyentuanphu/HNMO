// <copyright file="Batch26CraftingCombatEdgesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using System.Text.Json;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Pentagram;
using HNMO.GameLogic.Pet;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.NPC;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Regression tests for Batch #26 Track 2: crafting rollback, optional stacks, Lucky refining, durability protection, invincibility, and combat/durability attributes.</summary>
[TestFixture]
internal sealed class Batch26CraftingCombatEdgesTests
{
    /// <summary>Pentagram mix restores consumed material items (in addition to removing result and refunding Zen) when DB save fails.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PentagramMixRefusedSaveRestoresConsumedMaterialsAndZenAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonNine, Random = new FixedRandom(0.0) };
        world.Configuration.MaximumInventoryMoney = 100_000;
        var matDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Material", Width = 1, Height = 1, Durability = 1, IsActive = true };
        var resDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 12, Number = 200, Name = "Result Pentagram", Width = 1, Height = 1, Durability = 255, MaximumSockets = 3, IsActive = true };
        world.Configuration.Items.Add(matDef);
        world.Configuration.Items.Add(resDef);

        var recipeJson = JsonSerializer.Deserialize<JsonElement>("""{"requiredGroup":14,"requiredNumber":13,"requiredCount":2,"resultGroup":12,"resultNumber":200,"zen":1000,"rate":100}""");
        var cfg = new SeasonNineSystemsConfiguration
        {
            Enabled = true,
            PentagramEnabled = true,
            PentagramMaterialsEnabled = true,
            PentagramMixes = [recipeJson],
        };

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Inventory!.ItemStorage.Money = 5000;
            var mat1 = player.PersistenceContext.CreateNew<Item>();
            mat1.Definition = matDef;
            mat1.Durability = 1;
            mat1.Level = 3;
            var mat2 = player.PersistenceContext.CreateNew<Item>();
            mat2.Definition = matDef;
            mat2.Durability = 1;
            mat2.Level = 5;
            Assert.That(await player.Inventory.AddItemAsync(12, mat1).ConfigureAwait(false), Is.True);
            Assert.That(await player.Inventory.AddItemAsync(13, mat2).ConfigureAwait(false), Is.True);

            SetPersistenceStore(player, () => ValueTask.FromResult<bool?>(false));
            var result = await PentagramService.Shared.HandleCommandAsync(player, PentagramAction.Mix, 0, 1, 0, cfg).ConfigureAwait(false);

            var restored1 = player.Inventory.GetItem(12);
            var restored2 = player.Inventory.GetItem(13);
            Assert.Multiple(() =>
            {
                Assert.That(result.Ok, Is.False);
                Assert.That(result.Code, Is.EqualTo("save_failed"));
                Assert.That(player.Money, Is.EqualTo(5000), "Zen must be refunded when save fails.");
                Assert.That(restored1?.Definition, Is.SameAs(matDef), "First consumed material must be restored to slot 12.");
                Assert.That(restored1?.Level, Is.EqualTo(3));
                Assert.That(restored2?.Definition, Is.SameAs(matDef), "Second consumed material must be restored to slot 13.");
                Assert.That(restored2?.Level, Is.EqualTo(5));
                Assert.That(player.Inventory.Items.Count(x => x.Definition == resDef), Is.Zero, "Result item must not remain.");
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Optional stackable crafting ingredients (MinimumAmount = 0) consume at least 1 piece per placed stack.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OptionalStackedCraftingIngredientConsumesAtLeastOnePerPlacedStackAsync()
    {
        var world = new PlayerWorld { Random = new FixedRandom(0.0) };
        var requiredDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Core", Width = 1, Height = 1, Durability = 1, IsActive = true };
        var optionalDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 14, Name = "OptionalStack", Width = 1, Height = 1, Durability = 10, IsActive = true };
        var resultDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 16, Name = "Output", Width = 1, Height = 1, Durability = 1, IsActive = true };

        var settings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), SuccessPercent = 100 };
        settings.RequiredItems.Add(new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            MinimumAmount = 1,
            MaximumAmount = 1,
            MinimumItemLevel = 0,
            MaximumItemLevel = 15,
            PossibleItems = { requiredDef },
            SuccessResult = MixResult.Disappear,
        });
        settings.RequiredItems.Add(new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            MinimumAmount = 0,
            MaximumAmount = 0,
            MinimumItemLevel = 0,
            MaximumItemLevel = 15,
            PossibleItems = { optionalDef },
            SuccessResult = MixResult.Disappear,
        });
        settings.ResultItems.Add(new Model.ItemCraftingResultItem { Id = Guid.NewGuid(), ItemDefinition = resultDef });

        var handler = new SimpleItemCraftingHandler(settings);
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            var core = player.PersistenceContext.CreateNew<Item>();
            core.Definition = requiredDef;
            core.Durability = 1;
            var stack1 = player.PersistenceContext.CreateNew<Item>();
            stack1.Definition = optionalDef;
            stack1.Durability = 5;
            var stack2 = player.PersistenceContext.CreateNew<Item>();
            stack2.Definition = optionalDef;
            stack2.Durability = 3;

            await player.TemporaryStorage!.AddItemAsync(core).ConfigureAwait(false);
            await player.TemporaryStorage.AddItemAsync(stack1).ConfigureAwait(false);
            await player.TemporaryStorage.AddItemAsync(stack2).ConfigureAwait(false);

            var (result, _) = await handler.DoMixAsync(player, 0).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(result, Is.EqualTo(CraftingResult.Success));
                Assert.That(stack1.Durability, Is.EqualTo(4), "First optional stack must lose at least 1 piece.");
                Assert.That(stack2.Durability, Is.EqualTo(2), "Second optional stack must lose at least 1 piece.");
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Lucky armor refining applies the recipe success rate only at full durability and drops to 30% when damaged.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LuckyArmorRefiningUsesRecipeRateOnlyAtFullDurabilityAsync()
    {
        var world = new PlayerWorld();
        var luckyDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 8, Number = 67, Name = "Lucky Armor", Width = 2, Height = 3, Durability = 255, IsActive = true };
        var settings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), SuccessPercent = 30, MaximumSuccessPercent = 75 };
        settings.RequiredItems.Add(new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            MinimumAmount = 1,
            MaximumAmount = 1,
            MinimumItemLevel = 0,
            MaximumItemLevel = 15,
            SuccessResult = MixResult.Disappear,
        });
        var handler = new LuckyItemRefiningCrafting(settings);

        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            var armor = player.PersistenceContext.CreateNew<Item>();
            armor.Definition = luckyDef;
            armor.Durability = 254;
            await player.TemporaryStorage!.AddItemAsync(armor).ConfigureAwait(false);

            Assert.That(handler.TryGetRequiredItems(player, out _, out var damagedRate), Is.Null);
            Assert.That(damagedRate, Is.EqualTo(30));

            armor.Durability = luckyDef.Durability;
            Assert.That(handler.TryGetRequiredItems(player, out _, out var fullRate), Is.Null);
            Assert.That(fullRate, Is.EqualTo(75));
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Talisman of Item Protection (13:82) in bag without the active timed attribute does not prevent durability wear.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TalismanOfItemProtectionRequiresActiveTimedAttributeAsync()
    {
        var world = new PlayerWorld();
        var talismanDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 13, Number = 82, Name = "Talisman of Item Protection", Width = 1, Height = 1, Durability = 1, IsActive = true };
        var helmDef = ModelBuilder.Definition(EquipmentSlots.HelmSlot);
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            var helm = ModelBuilder.Item(helmDef);
            helm.ItemSlot = EquipmentSlots.HelmSlot;
            helm.Durability = 10;
            var talisman = ModelBuilder.Item(talismanDef);
            talisman.Durability = 1;
            Assert.That(await player.Inventory!.AddItemAsync(EquipmentSlots.HelmSlot, helm).ConfigureAwait(false), Is.True);
            Assert.That(await player.Inventory.AddItemAsync(12, talisman).ConfigureAwait(false), Is.True);

            var wearOff = typeof(Player).GetMethod("WearOff", BindingFlags.Instance | BindingFlags.NonPublic, [typeof(Item), typeof(double)])!;
            wearOff.Invoke(player, [helm, 1.0]);
            Assert.That(helm.Durability, Is.EqualTo(9.0), "Passive bag presence of 13:82 must not prevent wear.");

            player.Attributes!.AddElement(new SimpleElement(1f, AggregateType.AddRaw), Stats.ItemDurabilityProtection);
            wearOff.Invoke(player, [helm, 1.0]);
            Assert.That(helm.Durability, Is.EqualTo(9.0), "Active timed attribute must prevent wear.");
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Invincibility in TakeHitAsync short-circuits immediately with no reflect, no durability wear, no shield hiatus, and no PK hit.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task InvincibilityShortCircuitsTakeHitAsync()
    {
        var world = new PlayerWorld { Random = new FixedRandom(0.0) };
        var defChar = world.Character(100, 100);
        defChar.Name = "Defender";
        var atkChar = world.Character(101, 100);
        atkChar.Name = "Attacker";
        var (defender, _) = await world.EnterAsync(defChar).ConfigureAwait(false);
        var (attacker, _) = await world.EnterAsync(atkChar).ConfigureAwait(false);
        try
        {
            defender.Attributes!.AddElement(new SimpleElement(1f, AggregateType.AddRaw), Stats.CastInvincibilityChance);
            defender.Attributes.AddElement(new SimpleElement(1f, AggregateType.AddRaw), Stats.DamageReflection);
            defender.Attributes.AddElement(new SimpleElement(5640f, AggregateType.AddRaw), Stats.DurabilityReductionFactor);
            defender.Attributes.AddElement(new SimpleElement(1000f, AggregateType.AddRaw), Stats.MaximumHealth);
            defender.Attributes[Stats.CurrentHealth] = 1000;
            defender.Attributes.AddElement(new SimpleElement(500f, AggregateType.AddRaw), Stats.MaximumShield);
            defender.Attributes.AddElement(new SimpleElement(500f, AggregateType.AddRaw), Stats.CurrentShield);
            attacker.Attributes!.AddElement(new SimpleElement(1000f, AggregateType.AddRaw), Stats.MaximumHealth);
            attacker.Attributes[Stats.CurrentHealth] = 1000;

            var armor = ModelBuilder.Item(ModelBuilder.Definition(EquipmentSlots.ArmorSlot));
            armor.ItemSlot = EquipmentSlots.ArmorSlot;
            armor.Durability = 10;
            await defender.Inventory!.AddItemAsync(EquipmentSlots.ArmorSlot, armor).ConfigureAwait(false);

            await defender.TakeHitAsync(new HitResult(new HitInfo(100, 50, DamageAttributes.Undefined)), attacker).ConfigureAwait(false);
            await Task.Delay(30).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(defender.Attributes[Stats.CurrentHealth], Is.EqualTo(1000), "HP must not decrease.");
                Assert.That(defender.Attributes[Stats.CurrentShield], Is.EqualTo(500), "Shield must not decrease.");
                Assert.That(defender.Attributes[Stats.ShieldRecoveryHiatus], Is.Zero, "Shield recovery hiatus must not start.");
                Assert.That(armor.Durability, Is.EqualTo(10), "Armor must not wear.");
                Assert.That(attacker.Attributes[Stats.CurrentHealth], Is.EqualTo(1000), "No damage must reflect to attacker.");
            });
        }
        finally
        {
            await attacker.DisposeAsync().ConfigureAwait(false);
            await defender.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Summoned monsters receive the owner's HP %, defense, and attack bonuses.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ElfSummonReceivesHealthDefenseAndAttackBonusesAsync()
    {
        var world = new PlayerWorld();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Attributes!.AddElement(new SimpleElement(0.5f, AggregateType.AddRaw), Stats.SummonedMonsterHealthIncrease);
            player.Attributes.AddElement(new SimpleElement(0.25f, AggregateType.AddRaw), Stats.SummonedMonsterDefenseIncrease);
            player.Attributes.AddElement(new SimpleElement(0.40f, AggregateType.AddRaw), Stats.SummonedMonsterAttackIncrease);

            var definition = MonsterAttributeTests.CreateDefinition(
                (Stats.MaximumHealth, 100),
                (Stats.DefenseBase, 50),
                (Stats.MinimumPhysBaseDmg, 10),
                (Stats.MaximumPhysBaseDmg, 20));
            await player.SummonAsync(definition).ConfigureAwait(false);

            var summon = player.Summon!;
            Assert.Multiple(() =>
            {
                Assert.That(summon.Attributes[Stats.MaximumHealth], Is.EqualTo(150f).Within(1e-4));
                Assert.That(summon.CurrentHealth, Is.EqualTo(150));
                Assert.That(summon.Attributes[Stats.DefenseBase], Is.EqualTo(62.5f).Within(1e-4));
                Assert.That(summon.Attributes[Stats.MinimumPhysBaseDmg], Is.EqualTo(14f).Within(1e-4));
                Assert.That(summon.Attributes[Stats.MaximumPhysBaseDmg], Is.EqualTo(28f).Within(1e-4));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>MonsterAttributeHolder reduces DefenseDecrement when InnovationDefDecrement is applied.</summary>
    [Test]
    public void MonsterAttributeHolderAppliesInnovationDefenseDecrement()
    {
        using var attributes = new MonsterAttributeHolder(MonsterAttributeTests.CreateDefinition((Stats.DefenseBase, 100)));
        Assert.That(attributes[Stats.DefenseDecrement], Is.EqualTo(1f));

        attributes.AddElement(new SimpleElement(0.25f, AggregateType.AddRaw), Stats.InnovationDefDecrement);
        Assert.That(attributes[Stats.DefenseDecrement], Is.EqualTo(0.75f).Within(1e-5));
    }

    /// <summary>RavenAttributeSystem multiplies base damage by 1 + Stats.RavenAttackDamageIncrease.</summary>
    [Test]
    public void RavenAttributeSystemAppliesAttackDamageIncrease()
    {
        var owner = new AttributeSystem([], [], []);
        owner.AddElement(new SimpleElement(10, AggregateType.AddRaw), Stats.RavenLevel);
        owner.AddElement(new SimpleElement(400, AggregateType.AddRaw), Stats.TotalLeadership);
        owner.AddElement(new SimpleElement(0.5f, AggregateType.AddRaw), Stats.RavenAttackDamageIncrease);
        var raven = new RavenAttributeSystem(owner);

        Assert.Multiple(() =>
        {
            Assert.That(raven[CombatAttribute.MinimumPhysBaseDmg], Is.EqualTo(570f).Within(1e-4));
            Assert.That(raven[CombatAttribute.MaximumPhysBaseDmg], Is.EqualTo(675f).Within(1e-4));
        });
    }

    /// <summary>ItemWear overloads apply weapon, armor, and pet duration increase bonuses.</summary>
    [Test]
    public void ItemWearAppliesWeaponArmorAndPetDurationIncrease()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ItemWear.GetWeaponLoss(69, 1f, 69f), Is.EqualTo(0.5).Within(1e-6));
            Assert.That(ItemWear.GetArmorLoss(1f, 564f), Is.EqualTo(1.0 / 1128).Within(1e-9));
            Assert.That(ItemWear.ApplyPetDurationIncrease(1.0, 800f), Is.EqualTo(0.5).Within(1e-6));
            Assert.That(ItemWear.ApplyPetDurationIncrease(1.0, 0f), Is.EqualTo(1.0).Within(1e-6));
        });
    }

    /// <summary>SkillEffects applies MaceMasteryStunChance, CrystalSwordIceChance, and SleepStrBonusChance.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MaceStunCrystalSwordIceAndSleepBonusChanceWorkAsync()
    {
        var world = new PlayerWorld { Random = new FixedRandom(0.2), HasStoredStates = false };
        var atkChar = world.Character(100, 100);
        atkChar.Name = "A";
        var tgtChar = world.Character(101, 100);
        tgtChar.Name = "B";
        var (attacker, _) = await world.EnterAsync(atkChar).ConfigureAwait(false);
        var (target, _) = await world.EnterAsync(tgtChar).ConfigureAwait(false);
        try
        {
            attacker.Attributes!.AddElement(new SimpleElement(1f, AggregateType.AddRaw), Stats.IsMaceEquipped);
            attacker.Attributes.AddElement(new SimpleElement(0.5f, AggregateType.AddRaw), Stats.MaceMasteryStunChance);
            attacker.Attributes.AddElement(new SimpleElement(0.5f, AggregateType.AddRaw), Stats.CrystalSwordIceChance);
            attacker.Attributes.AddElement(new SimpleElement(0.25f, AggregateType.AddRaw), Stats.SleepStrBonusChance);

            var effects = new SkillEffects(attacker.Attributes, world.Clock, new FixedRandom(0.2));
            await effects.ApplyAsync(new AttackSkill(DamageType.Physical, 10), attacker, target, new HitInfo(50, 0, DamageAttributes.Undefined)).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(target.HasEffect(MasterSkillProcs.StunEffectNumber), Is.False, "Skill hit should not trigger MaceMasteryStunChance.");
                Assert.That(target.HasEffect(MasterSkillProcs.SlowEffectNumber), Is.True, "Crystal Sword ice should apply.");
            });

            attacker.Attributes.AddElement(new SimpleElement(1000f, AggregateType.AddRaw), Stats.AttackRatePvp);
            attacker.Attributes.AddElement(new SimpleElement(100f, AggregateType.AddRaw), Stats.MinimumPhysBaseDmg);
            attacker.Attributes.AddElement(new SimpleElement(100f, AggregateType.AddRaw), Stats.MaximumPhysBaseDmg);
            attacker.Attributes.AddElement(new SimpleElement(1f, AggregateType.AddRaw), Stats.AttackDamageIncrease);
            target.Attributes!.AddElement(new SimpleElement(10000f, AggregateType.AddRaw), Stats.MaximumHealth);
            target.Attributes[Stats.CurrentHealth] = 10000f;
            target.Attributes.AddElement(new SimpleElement(0.5f, AggregateType.AddRaw), Stats.DamageReceiveDecrement);
            var normalHit = await attacker.AttackAsync(target, null).ConfigureAwait(false);
            Assert.That(normalHit?.Hit.TotalDamage, Is.GreaterThan(0));
            Assert.That(target.HasEffect(MasterSkillProcs.StunEffectNumber), Is.True, "Normal mace hit should apply MaceMasteryStunChance.");

            // Sleep base chance 0.1 + bonus 0.25 = 0.35 > roll 0.2 -> applies.
            var sleepDef = new Model.MagicEffectDefinition
            {
                Id = Guid.NewGuid(),
                Number = 91,
                Name = "Sleep",
                Chance = new Model.PowerUpDefinitionValue { Id = Guid.NewGuid() },
                Duration = new Model.PowerUpDefinitionValue { Id = Guid.NewGuid() },
            };
            sleepDef.Chance.ConstantValue.Value = 0.1f;
            sleepDef.Duration.ConstantValue.Value = 5f;
            var sleepSkill = new AttackSkill(DamageType.Curse, 10)
            {
                Effect = sleepDef,
                AdditionalPowerUps = [new EffectPowerUp(Stats.IsAsleep, new ConstantElement(1f))],
            };
            Assert.That(await effects.ApplyAsync(sleepSkill, attacker, target, new HitInfo(10, 0, DamageAttributes.Undefined)).ConfigureAwait(false), Is.True);
            Assert.That(target.HasEffect(91), Is.True, "Sleep bonus chance should allow roll 0.2 to pass.");
        }
        finally
        {
            await target.DisposeAsync().ConfigureAwait(false);
            await attacker.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static void SetPersistenceStore(Player player, Func<ValueTask<bool?>> storeCallback)
    {
        var persistence = typeof(Player).GetField("_persistence", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player)!;
        var storeProp = typeof(PlayerPersistence).GetProperty("Store", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
        storeProp.SetValue(persistence, storeCallback);
    }

    private sealed class FixedRandom(double value) : IRandomizer
    {
        public bool NextRandomBool() => value <= 0.5;

        public bool NextRandomBool(int percent) => value <= percent / 100.0;

        public bool NextRandomBool(int chance, int basis) => value <= (double)chance / basis;

        public bool NextRandomBool(double chance) => chance != 0.0 && value <= chance;

        public int NextInt(int min, int max) => min;

        public int NextInt(uint min, uint max) => (int)min;

        public uint NextUInt(uint min, uint max) => min;

        public double NextDouble() => value;
    }
}

// <copyright file="Batch6ChaosRatesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Views.NPC;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #6 Track 2: max deduction rule, wing skill &amp; excellent chance, refine stone guard, CraftingBonusPercentage, host Chaos rates, and season stage locks.</summary>
[TestFixture]
internal sealed class Batch6ChaosRatesTests : ActionTestBase
{
    /// <summary>Verifies <see cref="BaseItemCraftingHandler.ApplyMaxDeduction"/> and <see cref="BaseItemCraftingHandler.ApplySignedAdjustments"/> apply only the single largest deduction.</summary>
    [Test]
    public void MaxDeductionTakesLargestNotSum()
    {
        Assert.Multiple(() =>
        {
            Assert.That(BaseItemCraftingHandler.ApplyMaxDeduction(60, 10, 10), Is.EqualTo(50));
            Assert.That(BaseItemCraftingHandler.ApplyMaxDeduction(60, -10, -10), Is.EqualTo(50));
            Assert.That(BaseItemCraftingHandler.ApplyMaxDeduction(60, -10, -25, -5), Is.EqualTo(35));
            Assert.That(BaseItemCraftingHandler.ApplySignedAdjustments(60, 15, -10, -10), Is.EqualTo(65));
            Assert.That(BaseItemCraftingHandler.ApplySignedAdjustments(10, -30, -20), Is.Zero);
            Assert.That(BaseItemCraftingHandler.ApplySignedAdjustments(90, 25, -5), Is.EqualTo(100));
        });
    }

    /// <summary>Verifies third and second wings always grant skill when supported and honor per-result <see cref="ItemCraftingResultItem.ExcellentOptionChance"/> and <see cref="SimpleCraftingSettings.ResultItemExcellentOptionChance"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WingsAlwaysGrantSkillAndHonorExcellentOptionChanceAsync()
    {
        var wingDef = this.Kind();
        (wingDef.Group, wingDef.Number, wingDef.Durability) = (12, 36, 220);
        wingDef.Skill = new Model.Skill { Id = Guid.NewGuid() };
        var special = ModelBuilder.Option(ItemOptionTypes.Wing, Stats.DefenseIgnoreChance, 0.05f, (1, 0.05f));
        wingDef.PossibleItemOptions.Add(ModelBuilder.Options(special));

        var jewelDef = this.Kind();
        (jewelDef.Group, jewelDef.Number, jewelDef.Durability) = (12, 15, 1);

        var settings = new Model.SimpleCraftingSettings
        {
            Id = Guid.NewGuid(),
            SuccessPercent = 100,
            MaximumSuccessPercent = 100,
            ResultItemSkillChance = 0,
            ResultItemMaxExcOptionCount = 1,
            ResultItemSelect = ResultItemSelection.All,
        };
        var req = new Model.ItemCraftingRequiredItem { Id = Guid.NewGuid(), MinimumAmount = 1, MaximumAmount = 1 };
        req.PossibleItems.Add(jewelDef);
        settings.RequiredItems.Add(req);
        var resultEntry = new Model.ItemCraftingResultItem
        {
            Id = Guid.NewGuid(),
            ItemDefinition = wingDef,
            ExcellentOptionChance = 0,
        };
        settings.ResultItems.Add(resultEntry);

        await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);
        await this.AddAsync(20, jewelDef, 1).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(this.Player, 20, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);

        // Third wings with ResultItem.ExcellentOptionChance = 0: skill STILL granted, no special wing option rolled.
        var thirdHandler = new ThirdWingsCrafting(settings);
        var (res3, item3) = await thirdHandler.DoMixAsync(this.Player, 0).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(res3, Is.EqualTo(CraftingResult.Success));
            Assert.That(item3, Is.Not.Null);
            Assert.That(item3!.HasSkill, Is.True);
            Assert.That(item3.ItemOptions, Is.Empty);
        });

        // Second wings with ResultItem.ExcellentOptionChance = 100: skill granted and excellent/wing option added.
        await this.Player.TemporaryStorage!.RemoveItemAsync(item3!).ConfigureAwait(false);
        await this.AddAsync(21, jewelDef, 1).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(this.Player, 21, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        resultEntry.ExcellentOptionChance = 100;
        var secondHandler = new SecondWingsCrafting(settings);
        var (res2, item2) = await secondHandler.DoMixAsync(this.Player, 0).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(res2, Is.EqualTo(CraftingResult.Success));
            Assert.That(item2, Is.Not.Null);
            Assert.That(item2!.HasSkill, Is.True);
            Assert.That(item2.ItemOptions.Any(x => x.ItemOption == special), Is.True);
        });
    }

    /// <summary>Verifies <see cref="RefineStoneCrafting"/> refuses simple weak items below +4 for lower refine stones and accepts them at +4 or higher.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RefineStoneRefusesSimpleWeakItemsBelowPlusFourAsync()
    {
        var lower = this.Kind();
        (lower.Group, lower.Number) = (14, 43);
        var higher = this.Kind();
        (higher.Group, higher.Number) = (14, 44);
        this.World.Configuration.Items.Add(lower);
        this.World.Configuration.Items.Add(higher);

        var weaponSlot = new Model.ItemSlotType();
        weaponSlot.ItemSlots.Add(0);
        var starterSword = this.Kind();
        (starterSword.Group, starterSword.Number, starterSword.DropLevel, starterSword.ItemSlot) = (0, 1, 6, weaponSlot);
        starterSword.BasePowerUpAttributes.Add(new Model.ItemBasePowerUpDefinition
        {
            Id = Guid.NewGuid(),
            TargetAttribute = Stats.MinimumPhysBaseDmgByWeapon,
            BaseValue = 5,
        });

        var settings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), SuccessPercent = 100, MaximumSuccessPercent = 100 };
        settings.RequiredItems.Add(new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            Reference = RefineStoneCrafting.LowerRefineStoneReference,
            MinimumAmount = 1,
            MaximumAmount = 10,
            MaximumItemLevel = 15,
        });
        var handler = new RefineStoneCrafting(settings);

        await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);
        var sword = await this.AddAsync(20, starterSword, 1).ConfigureAwait(false);
        sword.Level = 3;
        await new MoveItemAction().MoveItemAsync(this.Player, 20, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        Assert.That(handler.TryGetRequiredItems(this.Player, out _, out _), Is.EqualTo(CraftingResult.LackingMixItems));

        sword.Level = 4;
        Assert.That(handler.TryGetRequiredItems(this.Player, out var matched, out _), Is.Null);
        Assert.That(matched.Single().Items.Count(), Is.EqualTo(1));
    }

    /// <summary>Verifies <see cref="RateTuning"/> and <see cref="RateBalanceTuningPlugIn"/> apply host Chaos rates, <see cref="Stats.CraftingBonusPercentage"/>, and season stage locks.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HostChaosRatesCraftingBonusAndStageLocksWorkAsync()
    {
        this.Player.Attributes!.AddElement(new SimpleElement(12, AggregateType.AddRaw), Stats.CraftingBonusPercentage);
        Assert.That(RateTuning.Instance.GetEffectiveCraftingRate(this.Player, 3, 50), Is.EqualTo(62));

        var plugin = new RateBalanceTuningPlugIn
        {
            Configuration = new()
            {
                Enabled = true,
                OverrideChaosRates = true,
                ChaosRateBonusPercent = 10,
                ChaosRecipeRateOverrides = new() { [7] = 80 },
                StageLockedCraftingNumbers = [42],
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugin);

        Assert.Multiple(() =>
        {
            Assert.That(plugin.GetEffectiveCraftingRate(this.Player, 3, 50), Is.EqualTo(72));
            Assert.That(plugin.GetEffectiveCraftingRate(this.Player, 7, 50), Is.EqualTo(92));
            Assert.That(plugin.Configuration.StageLockedCraftingNumbers, Does.Contain((byte)42));
            Assert.That(plugin.Configuration.StageLockedCraftingNumbers, Does.Not.Contain((byte)3));
        });

        // Executing a stage-locked recipe via ItemCraftAction refuses before charging Zen or rolling RNG.
        var jewelDef = this.Kind();
        (jewelDef.Group, jewelDef.Number, jewelDef.Durability) = (12, 15, 1);
        var settings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), SuccessPercent = 100, MaximumSuccessPercent = 100, Money = 500 };
        var req = new Model.ItemCraftingRequiredItem { Id = Guid.NewGuid(), MinimumAmount = 1, MaximumAmount = 1 };
        req.PossibleItems.Add(jewelDef);
        settings.RequiredItems.Add(req);
        var crafting = new Model.ItemCrafting
        {
            Id = Guid.NewGuid(),
            Number = 42,
            ItemCraftingHandlerClassName = typeof(SimpleItemCraftingHandler).FullName!,
            SimpleCraftingSettings = settings,
        };

        (await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false)).Definition.ItemCraftings.Add(crafting);
        await this.AddAsync(20, jewelDef, 1).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(this.Player, 20, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        var moneyBefore = this.Player.Money;
        this.Views.TakeLog();
        await new ItemCraftAction().MixItemsAsync(this.Player, 42, 0).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Views.TakeLog(), Has.Some.Contains("locked in the current season stage"));
            Assert.That(this.Player.Money, Is.EqualTo(moneyBefore));
        });
    }
}

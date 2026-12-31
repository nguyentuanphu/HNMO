// <copyright file="Batch55DropsAndMixingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.Crafting;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Views.NPC;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #55 Track B (Items 11–18): drops, randomness, mixing output safety, mix price guards, and ancient jewel rules.</summary>
[TestFixture]
internal sealed class Batch55DropsAndMixingTests : ActionTestBase
{
    /// <summary>Item 11: a drop rate below 1 never removes guaranteed boss, guaranteed quest, or chance quest drops.</summary>
    /// <param name="itemRate">The drop rate below 1.</param>
    [TestCase(0.0)]
    [TestCase(0.25)]
    public void Item11_LowerRateKeepsGuaranteedAndQuestDrops(double itemRate)
    {
        var bossGuaranteed = GroupOf(1, 1.0);
        var questGuaranteed = GroupOf(2, 1.0);
        var questChance = GroupOf(3, 0.5);
        var mapChance = GroupOf(4, 0.5);

        // Guaranteed slots 0 and 1 take bossGuaranteed and questGuaranteed (no draws for selection, 1 draw each for item index 0).
        // Chance slots 2 and 3 select questChance (lot 0.1) and mapChance (lot 0.7).
        // Lower-rate thinning only rolls for non-protected item 4 (0.99 > itemRate -> removed).
        var draws = itemRate > 0.0
            ? new double[] { 0, 0, 0.1, 0, 0.7, 0, 0.99 }
            : [0, 0, 0.1, 0, 0.7, 0];
        var random = new ScriptedRandomSource(draws);
        var kill = new MonsterKill
        {
            Monster = new DropMonster { Level = 50, MaximumItemDrops = 4, DropItemGroups = [bossGuaranteed] },
            MapGroups = [mapChance],
            QuestGroups = [questChance, questGuaranteed],
            Rates = new DropRates { MapItems = itemRate },
        };

        var result = Generator(random).GenerateItemDrops(kill);

        Assert.That(Numbers(result), Is.EqualTo(new[] { 1, 2, 3 }));
    }

    /// <summary>Item 11: above rate 1, guaranteed boss drops roll again while quest drops (guaranteed or chance) still roll only once per kill.</summary>
    [Test]
    public void Item11_HigherRateRepeatsBossGuaranteedButNotQuestDrops()
    {
        var bossGuaranteed = GroupOf(1, 1.0);
        var questGuaranteed = GroupOf(2, 1.0);
        var questChance = GroupOf(3, 0.4);
        var mapChance = GroupOf(4, 0.4);

        // First pass: slot 0 = boss(1), slot 1 = questGuaranteed(2), slot 2 = questChance(3, lot 0.1), slot 3 = mapChance(4, lot 0.6).
        // Repeat pass (itemRate = 2.0): repeatGuaranteed = [boss(1)], repeatByChance = [mapChance(4)].
        // Slot 0 = boss(1), slots 1..3 select mapChance(4, lot 0.1 each).
        var random = new ScriptedRandomSource(
            0, 0, 0.1, 0, 0.6, 0,
            0, 0.1, 0, 0.1, 0, 0.1, 0);
        var kill = new MonsterKill
        {
            Monster = new DropMonster { Level = 50, MaximumItemDrops = 4, DropItemGroups = [bossGuaranteed] },
            MapGroups = [mapChance],
            QuestGroups = [questChance, questGuaranteed],
            Rates = new DropRates { ServerItems = 2.0 },
        };

        var result = Generator(random).GenerateItemDrops(kill);
        var numbers = Numbers(result);

        Assert.Multiple(() =>
        {
            Assert.That(numbers.Count(n => n == 1), Is.EqualTo(2));
            Assert.That(numbers.Count(n => n == 2), Is.EqualTo(1));
            Assert.That(numbers.Count(n => n == 3), Is.EqualTo(1));
            Assert.That(numbers.Count(n => n == 4), Is.EqualTo(4));
        });
    }

    /// <summary>Item 12: dropped item durability matches its final level for own-list, box, and excellent box drops.</summary>
    [Test]
    public void Item12_DroppedItemDurabilityFitsFinalLevel()
    {
        var sword = new DropItemDefinition { Number = 10, Durability = 40, MaximumItemLevel = 15 };
        var ownGroup = new DropGroupRule { Chance = 1.0, PossibleItems = [sword], ItemLevel = 9 };
        var boxGroup = new BoxDropItemGroup { Chance = 1.0, ItemType = SpecialItemType.RandomItem, PossibleItems = [sword], MinimumLevel = 6, MaximumLevel = 6 };
        var excBoxGroup = new BoxDropItemGroup { Chance = 1.0, ItemType = SpecialItemType.Excellent, PossibleItems = [sword], MinimumLevel = 7, MaximumLevel = 7, MaximumExcellentOptions = 0 };

        var ownItem = Generator(new ScriptedRandomSource(0)).GenerateItem(ownGroup)!;
        var boxItem = Generator(new ScriptedRandomSource(0, 0, 6)).GenerateItemDrop([boxGroup]).Items.Single();
        var excBoxItem = Generator(new ScriptedRandomSource(0, 0, 7)).GenerateItemDrop([excBoxGroup]).Items.Single();

        Assert.Multiple(() =>
        {
            Assert.That(ownItem.Level, Is.EqualTo(9));
            Assert.That(ownItem.Durability, Is.EqualTo(ItemDurability.GetMaximumOfOnePiece(ownItem)));
            Assert.That(boxItem.Level, Is.EqualTo(6));
            Assert.That(boxItem.Durability, Is.EqualTo(ItemDurability.GetMaximumOfOnePiece(boxItem)));
            Assert.That(excBoxItem.Level, Is.EqualTo(7));
            Assert.That(excBoxItem.Durability, Is.EqualTo(ItemDurability.GetMaximumOfOnePiece(excBoxItem)));
        });
    }

    /// <summary>Item 13: negative or non-finite gained experience never produces wrapped or positive Zen.</summary>
    /// <param name="experience">The kill experience value.</param>
    /// <param name="expectedMoney">The expected Zen amount.</param>
    [TestCase(-100.0, 0u)]
    [TestCase(-7.0, 0u)]
    [TestCase(-1.0, 0u)]
    [TestCase(double.NaN, 0u)]
    [TestCase(0.0, 7u)]
    [TestCase(450.0, 457u)]
    public void Item13_NegativeExperienceNeverProducesWrappedOrPositiveZen(double experience, uint expectedMoney)
    {
        var kill = new MonsterKill
        {
            Monster = new DropMonster { Level = 50, MaximumItemDrops = 1 },
            MapGroups = [new DropGroupRule { Chance = 1.0, ItemType = SpecialItemType.Money }],
            GainedExperience = experience,
        };

        var result = Generator(new ScriptedRandomSource()).GenerateItemDrops(kill);

        Assert.That(result.Money, Is.EqualTo(expectedMoney));
    }

    /// <summary>Item 14: socketable items always drop with at least 1 socket and option level 1 remains possible.</summary>
    [Test]
    public void Item14_SocketItemAlwaysHasAtLeastOneSocketAndOptionLevelOneRemainsPossible()
    {
        var option = new DropOption(ItemOptionKind.Option, 2, 3, 4);
        var socketItem = new DropItemDefinition
        {
            Number = 20,
            DropLevel = 50,
            Durability = 60,
            MaximumSockets = 5,
            OptionPools = [new([option], 1.0f)],
        };

        for (var socketRoll = 1; socketRoll <= 5; socketRoll++)
        {
            // Draws: candidate 0, option pool double 0.5, option 0, option level roll 2 (=> appended level 1), socket count roll.
            var random = new ScriptedRandomSource(0, 0.5, 0, 2, socketRoll);
            var item = new DefaultDropGenerator(new DropConfiguration { Items = [socketItem], MaximumItemOptionLevelDrop = 3 }, random, random)
                .GenerateItem(new DropGroupRule { Chance = 1.0, ItemType = SpecialItemType.SocketItem, PossibleItems = [socketItem] })!;

            Assert.Multiple(() =>
            {
                Assert.That(item.SocketCount, Is.InRange(1, 5));
                Assert.That(item.Options.Single().Level, Is.EqualTo(1));
            });
        }
    }

    /// <summary>Item 15: a shown rate of N% succeeds in exactly N of 100 draws (0..99).</summary>
    [Test]
    public void Item15_ShownRateSucceedsInExactNOf100Draws()
    {
        for (var percent = 0; percent <= 100; percent++)
        {
            var successes = 0;
            for (var roll = 0; roll < 100; roll++)
            {
                if (new ScriptedRandomSource(roll).NextRandomBool(percent))
                {
                    successes++;
                }
            }

            Assert.That(successes, Is.EqualTo(percent), $"Expected {percent}/100 for {percent}%");
        }

        Assert.Multiple(() =>
        {
            Assert.That(ChaosWeaponRolls.RollLuck(59, new ScriptedRandomSource(14)), Is.True);
            Assert.That(ChaosWeaponRolls.RollLuck(59, new ScriptedRandomSource(15)), Is.False);
            Assert.That(WingRolls.RollThirdWingSpecialOption(new ScriptedRandomSource(0, 3)), Is.EqualTo(ThirdWingOption.IgnoreDefense));
            Assert.That(WingRolls.RollThirdWingSpecialOption(new ScriptedRandomSource(0, 4)), Is.EqualTo(ThirdWingOption.None));
        });
    }

    /// <summary>Item 16: when the crafting window is full, <see cref="SimpleItemCraftingHandler"/> refuses before taking anything, and <see cref="BaseItemCraftingHandler.DoMixAsync"/> moves a finished result to the player's bag instead of losing it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item16_FinishedMixMovesResultToBagWhenWindowIsFullAsync()
    {
        var fillerDef = this.Kind();
        (fillerDef.Group, fillerDef.Number, fillerDef.Width, fillerDef.Height, fillerDef.Durability) = (14, 200, 8, 4, 1);
        var outDef = this.Kind();
        (outDef.Group, outDef.Number, outDef.Width, outDef.Height, outDef.Durability) = (0, 201, 1, 1, 50);

        var (simpleHandler, crafting) = CreateStaysAsIsCrafting(fillerDef, outDef);
        (await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false)).Definition.ItemCraftings.Add(crafting);

        await this.AddAsync(12, fillerDef, 1).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(this.Player, 12, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);

        var refused = await simpleHandler.DoMixAsync(this.Player, 0).ConfigureAwait(false);
        Assert.That(refused.Result, Is.EqualTo(CraftingResult.TooManyItems));

        var handler = new OverflowTestCraftingHandler(outDef);
        var (result, output) = await handler.DoMixAsync(this.Player, 0).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(CraftingResult.Success));
            Assert.That(output, Is.Not.Null);
            Assert.That(this.Player.TemporaryStorage!.Items, Does.Not.Contain(output!));
            Assert.That(this.Player.Inventory!.Items, Does.Contain(output!));
            Assert.That(this.World.Logger.Messages, Has.Some.Contains("placed it in the inventory"));
        });

        this.World.Logger.Errors.Clear();
    }

    /// <summary>Item 16: when both the crafting window and the bag are full, the finished mix result is queued as pending and placed once space opens.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item16_FinishedMixQueuesResultAsPendingWhenWindowAndBagAreFullAsync()
    {
        var windowFillerDef = this.Kind();
        (windowFillerDef.Group, windowFillerDef.Number, windowFillerDef.Width, windowFillerDef.Height, windowFillerDef.Durability) = (14, 202, 8, 4, 1);
        var bagFillerDef = this.Kind();
        (bagFillerDef.Group, bagFillerDef.Number, bagFillerDef.Width, bagFillerDef.Height, bagFillerDef.Durability) = (14, 203, 1, 1, 1);
        var outDef = this.Kind();
        (outDef.Group, outDef.Number, outDef.Width, outDef.Height, outDef.Durability) = (0, 204, 1, 1, 50);

        var (_, crafting) = CreateStaysAsIsCrafting(windowFillerDef, outDef);
        (await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false)).Definition.ItemCraftings.Add(crafting);

        await this.AddAsync(12, windowFillerDef, 1).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(this.Player, 12, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);

        // Fill every main inventory grid slot (12..75) so the bag has zero free space.
        for (byte slot = 12; slot < 76; slot++)
        {
            await this.AddAsync(slot, bagFillerDef, 1).ConfigureAwait(false);
        }

        var handler = new OverflowTestCraftingHandler(outDef);
        var (result, output) = await handler.DoMixAsync(this.Player, 0).ConfigureAwait(false);
        var bag = (Storage)this.Player.Inventory!;

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(CraftingResult.Success));
            Assert.That(output, Is.Not.Null);
            Assert.That(bag.ItemStorage.Items, Does.Contain(output!));
            Assert.That(output!.ItemSlot, Is.EqualTo(StorageLayout.NoSlot));
        });

        await bag.RemoveItemAsync(bag.GetItem(12)!).ConfigureAwait(false);
        var placed = await TemporaryStorageReturner.PlacePendingItemsOnLoginAsync(this.Player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(placed, Is.EqualTo(1));
            Assert.That(output!.ItemSlot, Is.Not.EqualTo(StorageLayout.NoSlot));
            Assert.That(bag.GetItem(output.ItemSlot), Is.SameAs(output));
            Assert.That(this.World.Logger.Messages, Has.Some.Contains("queued it as pending"));
        });

        this.Player.TemporaryStorage!.Clear();
        this.World.Logger.Errors.Clear();
    }

    /// <summary>Item 17: a price per percent of zero or less is refused cleanly with <see cref="ArgumentOutOfRangeException"/>.</summary>
    /// <param name="pricePerPercent">The invalid price per percent.</param>
    [TestCase(0L)]
    [TestCase(-100L)]
    public void Item17_ZeroOrNegativePricePerPercentIsRefusedCleanly(long pricePerPercent)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MixRates.GetPercentageByPrice(10, 90, (1_000_000, pricePerPercent)));
    }

    /// <summary>Item 18: Bless and Soul upgrade ancient items like others, while Harmony refuses them without drawing.</summary>
    [Test]
    public void Item18_BlessAndSoulUpgradeAncientItemsWhileHarmonyRefusesThem()
    {
        var blessRandom = new ScriptedRandomSource(0.9999);
        var soulSuccessRandom = new ScriptedRandomSource(0.5);
        var soulFailRandom = new ScriptedRandomSource(0.9);
        var harmonyRandom = new ScriptedRandomSource();

        Assert.Multiple(() =>
        {
            Assert.That(ItemLevelUpgrade.Bless.Apply(3, isAncient: true, hasLuck: false, blessRandom), Is.EqualTo((ConsumeOutcome.Succeeded, 4)));
            Assert.That(ItemLevelUpgrade.Soul.Apply(4, isAncient: true, hasLuck: true, soulSuccessRandom), Is.EqualTo((ConsumeOutcome.Succeeded, 5)));
            Assert.That(ItemLevelUpgrade.Soul.Apply(4, isAncient: true, hasLuck: false, soulFailRandom), Is.EqualTo((ConsumeOutcome.Failed, 3)));
            Assert.That(HarmonyJewel.Apply(isAllowed: false, itemLevel: 9, requiredStrength: 100, requiredAgility: 100, [new HarmonyCandidate<string>("1", 1, 0)], harmonyRandom), Is.EqualTo((ConsumeOutcome.Rejected, (HarmonyCandidate<string>?)null)));
            Assert.That(harmonyRandom.Draws, Is.Empty);
        });
    }

    private static (SimpleItemCraftingHandler Handler, Model.ItemCrafting Crafting) CreateStaysAsIsCrafting(Model.ItemDefinition ingredientDef, Model.ItemDefinition resultDef)
    {
        var settings = new Model.SimpleCraftingSettings
        {
            Id = Guid.NewGuid(),
            SuccessPercent = 100,
            MaximumSuccessPercent = 100,
            ResultItemSelect = ResultItemSelection.All,
        };
        var req = new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            MinimumAmount = 1,
            MaximumAmount = 1,
            SuccessResult = MixResult.StaysAsIs,
            FailResult = MixResult.StaysAsIs,
        };
        req.PossibleItems.Add(ingredientDef);
        settings.RequiredItems.Add(req);
        settings.ResultItems.Add(new Model.ItemCraftingResultItem { Id = Guid.NewGuid(), ItemDefinition = resultDef });

        var crafting = new Model.ItemCrafting
        {
            Id = Guid.NewGuid(),
            Number = 55,
            ItemCraftingHandlerClassName = typeof(SimpleItemCraftingHandler).FullName!,
            SimpleCraftingSettings = settings,
        };
        return (new SimpleItemCraftingHandler(settings), crafting);
    }

    private static DefaultDropGenerator Generator(IRandomizer random, params DropItemDefinition[] items)
        => new(new DropConfiguration { Items = items }, random);

    private static DropGroupRule GroupOf(int number, double chance, SpecialItemType type = SpecialItemType.None)
        => new() { Chance = chance, ItemType = type, PossibleItems = [new DropItemDefinition { Number = number }] };

    private static int[] Numbers(DropResult result) => result.Items.Select(item => item.Definition.Number).ToArray();

    private sealed class OverflowTestCraftingHandler(Model.ItemDefinition resultDef) : BaseItemCraftingHandler
    {
        public override CraftingResult? TryGetRequiredItems(Player player, out IList<CraftingRequiredItemLink> items, out byte successRateByItems)
        {
            items = [];
            successRateByItems = 100;
            return null;
        }

        protected override int GetPrice(byte successRate, IList<CraftingRequiredItemLink> requiredItems) => 0;

        protected override ValueTask<IReadOnlyList<Item>> CreateOrModifyResultItemsAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot, byte successRate)
            => ValueTask.FromResult<IReadOnlyList<Item>>([CreateItem(player, resultDef)]);
    }
}

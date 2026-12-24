// <copyright file="ItemCreationFaultsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.Interfaces;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests the options and the durability of items which are created by a crafting, a drop or a game master.
/// </summary>
[TestFixture]
public class ItemCreationFaultsTests
{
    /// <summary>
    /// A crafted third wing gets each of its additional options. The crafting took the options from a list
    /// with a single entry before, which failed after the ingredients were gone.
    /// </summary>
    [Test]
    public async Task ThirdWingsGetEachAdditionalOptionAsync()
    {
        var numbers = await CraftOptionNumbersAsync(new ThirdWings(), CreateWing(0b00, 0b11, 0b10)).ConfigureAwait(false);
        Assert.That(numbers, Is.EquivalentTo(new[] { 0b00, 0b10, 0b11 }));
    }

    /// <summary>A jewel stored with no piece gets it back; worn-out equipment and a used pet stay as they are.</summary>
    [Test]
    public void StoredItemWithoutPiecesGetsOneBack()
    {
        var jewel = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Group = 14, Number = 13, Durability = 1 } };
        var stack = new BasicModel.Item { Definition = jewel.Definition, Durability = 7 };
        var brokenSword = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Durability = 20, ItemSlot = new BasicModel.ItemSlotType() } };

        jewel.RestoreMissingPiece();
        stack.RestoreMissingPiece();
        brokenSword.RestoreMissingPiece();

        Assert.Multiple(() =>
        {
            Assert.That(jewel.Durability, Is.EqualTo(1));
            Assert.That(stack.Durability, Is.EqualTo(7));
            Assert.That(brokenSword.Durability, Is.Zero);
        });
    }

    /// <summary>A crafted second wing gets each of its two additional options.</summary>
    [Test]
    public async Task SecondWingsGetEachAdditionalOptionAsync()
    {
        var numbers = await CraftOptionNumbersAsync(new SecondWings(), CreateWing(0b00, 0b10)).ConfigureAwait(false);
        Assert.That(numbers, Is.EquivalentTo(new[] { 0b00, 0b10 }));
    }

    /// <summary>The Cape of Lord has a single additional option.</summary>
    [Test]
    public async Task WingWithOneAdditionalOptionGetsItAsync()
    {
        var numbers = await CraftOptionNumbersAsync(new SecondWings(), CreateWing(0b00)).ConfigureAwait(false);
        Assert.That(numbers, Is.EquivalentTo(new[] { 0b00 }));
    }

    /// <summary>A game master can give a wing with its own kind of excellent options, and it isn't worn.</summary>
    [Test]
    public void GameMasterWingHasWingOptionsAndFullDurability()
    {
        var wing = CreateWing(0b00, 0b10);
        var specification = new ItemSpecification(12, 3, 13, Luck: true, OptionLevel: 4, ExcellentOptions: 0b101);

        Assert.That(GameMasterItemFactory.IsValid(wing, specification), Is.True);
        var item = GameMasterItemFactory.CreateItem(wing, specification);

        Assert.Multiple(() =>
        {
            Assert.That(item.ItemOptions.Where(o => o.ItemOption!.OptionType == ItemOptionTypes.Wing).Select(o => o.ItemOption!.Number), Is.EquivalentTo(new[] { 1, 3 }));
            Assert.That(item.ItemOptions.Count(o => o.ItemOption!.OptionType == ItemOptionTypes.Luck), Is.EqualTo(1));
            Assert.That(item.Durability, Is.EqualTo(item.GetMaximumDurabilityOfOnePiece()));
            Assert.That(item.Durability, Is.GreaterThan(wing.Durability));
        });
    }

    /// <summary>One wrong field of a gift leaves out only this field.</summary>
    [Test]
    public void OnlyTheWrongPartOfASpecificationIsLeftOut()
    {
        var wing = CreateWing(0b00, 0b10);
        var wrong = new ItemSpecification(12, 3, 20, Skill: true, Luck: true, OptionLevel: 4, ExcellentOptions: 0b100001, AncientSet: 1) { GrantedBy = "host" };

        Assert.That(GameMasterItemFactory.IsValid(wing, wrong), Is.False);
        var kept = GameMasterItemFactory.KeepValidParts(wing, wrong);

        Assert.Multiple(() =>
        {
            Assert.That(GameMasterItemFactory.IsValid(wing, kept), Is.True);
            Assert.That(kept, Is.EqualTo(wrong with { Level = 15, Skill = false, ExcellentOptions = 1, AncientSet = 0 }));
        });
    }

    /// <summary>An item of an ancient set without a bonus option gets the set, but no empty option.</summary>
    [Test]
    public void AncientItemWithoutBonusOptionGetsNoEmptyOption()
    {
        var pendant = new BasicModel.ItemDefinition { Group = 13, Number = 28, Durability = 50, MaximumItemLevel = 4 };
        var set = new BasicModel.ItemSetGroup();
        set.Items.Add(new BasicModel.ItemOfItemSet { ItemDefinition = pendant, AncientSetDiscriminator = 1 });
        pendant.PossibleItemSetGroups.Add(set);

        var item = GameMasterItemFactory.CreateItem(pendant, new ItemSpecification(13, 28, AncientSet: 1));

        Assert.Multiple(() =>
        {
            Assert.That(item.ItemOptions, Is.Empty);
            Assert.That(item.ItemSetGroups, Has.Count.EqualTo(1));
        });
    }

    /// <summary>
    /// Such an item with an empty option, made before the correction, can be worn: the option counts for nothing.
    /// </summary>
    [Test]
    public async Task WornItemWithAnEmptyOptionIsAcceptedAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var configuration = new BasicModel.GameConfiguration();
        var bonus = new BasicModel.ItemOptionCombinationBonus { Bonus = new BasicModel.PowerUpDefinition() };
        bonus.Requirements.Add(new BasicModel.CombinationBonusRequirement { OptionType = ItemOptionTypes.Excellent, MinimumCount = 1 });
        configuration.ItemOptionCombinationBonuses.Add(bonus);
        var pendant = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Durability = 50 }, Durability = 50 };
        pendant.ItemOptions.Add(new BasicModel.ItemOptionLink { Level = 1 });

        var factory = new ItemPowerUpFactory(new Microsoft.Extensions.Logging.Abstractions.NullLogger<ItemPowerUpFactory>(), configuration);
        Assert.That(factory.GetSetPowerUps([pendant], player.Attributes!, configuration), Is.Empty);
    }

    /// <summary>A pentagram and an errtel made by a game master have an element, the errtel also an option.</summary>
    /// <param name="number">The item number.</param>
    /// <param name="isErrtel">Whether it's an errtel.</param>
    [TestCase(200, false)]
    [TestCase(221, true)]
    public void PentagramAndErrtelGetAnElement(short number, bool isErrtel)
    {
        var definition = new BasicModel.ItemDefinition { Group = 12, Number = number, Durability = 1 };
        var item = GameMasterItemFactory.CreateItem(definition, new ItemSpecification(12, number));

        Assert.Multiple(() =>
        {
            Assert.That(item.PentagramElement, Is.InRange(1, 5));
            Assert.That(string.IsNullOrEmpty(item.PentagramErrtels), Is.EqualTo(!isErrtel));
        });
    }

    /// <summary>An item of an event box has the full durability of its final level.</summary>
    [Test]
    public void ItemOfABoxDropsWithFullDurability()
    {
        var sword = new BasicModel.ItemDefinition { Group = 0, Number = 1, Durability = 20, MaximumItemLevel = 15, ItemSlot = new BasicModel.ItemSlotType() };
        var group = new BasicModel.ItemDropItemGroup { Chance = 1, MinimumLevel = 9, MaximumLevel = 9 };
        group.PossibleItems.Add(sword);

        var item = new DefaultDropGenerator(new BasicModel.GameConfiguration(), Rand.GetRandomizer()).GenerateItemDrop(group)!;

        Assert.Multiple(() =>
        {
            Assert.That(item.Level, Is.EqualTo(9));
            Assert.That(item.Durability, Is.EqualTo(item.GetMaximumDurabilityOfOnePiece()));
            Assert.That(item.Durability, Is.GreaterThan(sword.Durability));
        });
    }

    private static async Task<List<int>> CraftOptionNumbersAsync(ICraftOption crafting, ItemDefinition definition)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var numbers = new HashSet<int>();
        for (var i = 0; i < 20_000; i++)
        {
            var item = new BasicModel.Item { Definition = definition };
            crafting.AddOption(item, player);
            foreach (var link in item.ItemOptions)
            {
                numbers.Add(link.ItemOption!.Number);
            }
        }

        return numbers.ToList();
    }

    private static BasicModel.ItemDefinition CreateWing(params int[] optionNumbers)
    {
        var wing = new BasicModel.ItemDefinition { Group = 12, Number = 3, Durability = 200, MaximumItemLevel = 15, ItemSlot = new BasicModel.ItemSlotType() };
        wing.PossibleItemOptions.Add(CreateOptions(ItemOptionTypes.Option, optionNumbers));
        wing.PossibleItemOptions.Add(CreateOptions(ItemOptionTypes.Luck, 0));
        wing.PossibleItemOptions.Add(CreateOptions(ItemOptionTypes.Wing, 1, 2, 3));
        return wing;
    }

    private static BasicModel.ItemOptionDefinition CreateOptions(ItemOptionType type, params int[] numbers)
    {
        var definition = new BasicModel.ItemOptionDefinition();
        foreach (var number in numbers)
        {
            var option = new BasicModel.IncreasableItemOption { OptionType = type, Number = number };
            if (type == ItemOptionTypes.Option)
            {
                for (var level = 1; level <= 4; level++)
                {
                    option.LevelDependentOptions.Add(new BasicModel.ItemOptionOfLevel { Level = level });
                }
            }

            definition.PossibleOptions.Add(option);
        }

        return definition;
    }

    private interface ICraftOption
    {
        void AddOption(Item item, Player player);
    }

    private sealed class ThirdWings() : ThirdWingsCrafting(new BasicModel.SimpleCraftingSettings()), ICraftOption
    {
        public void AddOption(Item item, Player player) => this.AddRandomItemOption(item, player, 100);
    }

    private sealed class SecondWings() : SecondWingsCrafting(new BasicModel.SimpleCraftingSettings()), ICraftOption
    {
        public void AddOption(Item item, Player player) => this.AddRandomItemOption(item, player, 100);
    }
}

// <copyright file="MixStacksTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Moq;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.NPC;
using HNMO.Interfaces;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// A mix takes only the pieces which it needs from a stack, and leaves the rest of the stack in the machine.
/// </summary>
[TestFixture]
public class MixStacksTest
{
    /// <summary>The needed pieces are taken from one or more stacks; the rest stays.</summary>
    /// <param name="needed">The needed pieces.</param>
    /// <param name="stacks">The stacks in the machine.</param>
    /// <param name="left">What is left of them.</param>
    /// <returns>The task.</returns>
    [TestCase(1, new[] { 10 }, new[] { 9 })]
    [TestCase(5, new[] { 10 }, new[] { 5 })]
    [TestCase(5, new[] { 5 }, new[] { 0 })]
    [TestCase(5, new[] { 4, 4 }, new[] { 0, 3 })]
    [TestCase(2, new[] { 1, 1 }, new[] { 0, 0 })]
    public async Task OnlyTheNeededPiecesAreTakenAsync(int needed, int[] stacks, int[] left)
    {
        var player = await CreatePlayerAsync().ConfigureAwait(false);
        var jewels = await AddAsync(player, CreateDefinition(14, 16, "Jewel of Life"), stacks).ConfigureAwait(false);
        var settings = CreateSettings(100, CreateRequirement(jewels[0].Definition!, needed, needed));

        var (result, item) = await new SimpleItemCraftingHandler(settings).DoMixAsync(player, 0).ConfigureAwait(false);

        Assert.That(result, Is.EqualTo(CraftingResult.Success));
        Assert.That(player.TemporaryStorage!.Items, Does.Contain(item));
        AssertLeft(player, jewels, left);
    }

    /// <summary>A failed mix takes the same pieces as a successful one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AFailedMixTakesOnlyTheNeededPiecesAsync()
    {
        var player = await CreatePlayerAsync().ConfigureAwait(false);
        var jewels = await AddAsync(player, CreateDefinition(14, 16, "Jewel of Life"), 8).ConfigureAwait(false);
        var settings = CreateSettings(0, CreateRequirement(jewels[0].Definition!, 3, 3));

        var (result, _) = await new SimpleItemCraftingHandler(settings).DoMixAsync(player, 0).ConfigureAwait(false);

        Assert.That(result, Is.EqualTo(CraftingResult.Failed));
        AssertLeft(player, jewels, 5);
    }

    /// <summary>Too few pieces are refused, and also more items than the mix can take.</summary>
    /// <param name="stacks">The stacks in the machine.</param>
    /// <param name="expected">The expected result.</param>
    /// <returns>The task.</returns>
    [TestCase(new[] { 2 }, CraftingResult.LackingMixItems)]
    [TestCase(new[] { 3, 3, 3, 3 }, CraftingResult.TooManyItems)]
    public async Task WrongAmountsAreRefusedAsync(int[] stacks, CraftingResult expected)
    {
        var player = await CreatePlayerAsync().ConfigureAwait(false);
        var jewels = await AddAsync(player, CreateDefinition(14, 16, "Jewel of Life"), stacks).ConfigureAwait(false);
        var settings = CreateSettings(100, CreateRequirement(jewels[0].Definition!, 3, 3));

        var (result, _) = await new SimpleItemCraftingHandler(settings).DoMixAsync(player, 0).ConfigureAwait(false);

        Assert.That(result, Is.EqualTo(expected));
        AssertLeft(player, jewels, stacks);
    }

    /// <summary>The potion mix makes one potion of each jewel item; of a stack it takes one jewel.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ThePotionMixTakesOneJewelOfAStackAsync()
    {
        var player = await CreatePlayerAsync().ConfigureAwait(false);
        var jewels = await AddAsync(player, CreateDefinition(14, 13, "Jewel of Bless"), 10).ConfigureAwait(false);
        var requirement = CreateRequirement(jewels[0].Definition!, 1, 0);
        requirement.Reference = 1;
        var settings = CreateSettings(100, requirement);
        settings.MultipleAllowed = true;

        await new SimpleItemCraftingHandler(settings).DoMixAsync(player, 0).ConfigureAwait(false);

        AssertLeft(player, jewels, 9);
        Assert.That(player.TemporaryStorage!.Items.Count(), Is.EqualTo(2), "the rest of the stack and one potion");
    }

    /// <summary>When the value of the jewels makes the rate, only the pieces up to the highest rate are taken.</summary>
    /// <param name="pieces">The pieces of the stack.</param>
    /// <param name="expectedRate">The expected rate.</param>
    /// <param name="expectedTaken">The expected taken pieces.</param>
    /// <returns>The task.</returns>
    [TestCase(2, 50, 2)]
    [TestCase(4, 100, 4)]
    [TestCase(10, 100, 4)]
    public async Task PiecesAreTakenUpToTheHighestRateAsync(int pieces, int expectedRate, int expectedTaken)
    {
        var player = await CreatePlayerAsync().ConfigureAwait(false);
        var definition = CreateDefinition(12, 15, "Jewel of Chaos");
        definition.PriceDefinition = new BasicModel.ItemPriceDefinition { CraftingReferencePrice = 40_000 };
        await AddAsync(player, definition, pieces).ConfigureAwait(false);
        var settings = CreateSettings(0, CreateRequirement(definition, 1, 0));
        settings.NpcPriceDivisor = 1600; // four jewels make 100 %
        settings.MaximumSuccessPercent = 100;

        var result = new SimpleItemCraftingHandler(settings).TryGetRequiredItems(player, out var links, out var rate);

        Assert.That(result, Is.Null);
        Assert.That(rate, Is.EqualTo(expectedRate).Within(1));
        Assert.That(links.Single().GetTakenPieces().Single().Pieces, Is.EqualTo(expectedTaken));
    }

    /// <summary>A fixed addition per piece takes only the pieces up to the highest rate, and never more than the maximum amount.</summary>
    /// <param name="maximumAmount">The maximum amount of the requirement.</param>
    /// <param name="expectedRate">The expected rate.</param>
    /// <param name="expectedTaken">The expected taken pieces.</param>
    /// <returns>The task.</returns>
    [TestCase(20, 60, 11)]
    [TestCase(5, 54, 5)]
    public async Task AFixedAdditionStopsAtTheHighestRateAsync(int maximumAmount, int expectedRate, int expectedTaken)
    {
        var player = await CreatePlayerAsync().ConfigureAwait(false);
        var talismans = await AddAsync(player, CreateDefinition(14, 53, "Talisman of Luck"), 20).ConfigureAwait(false);
        var requirement = CreateRequirement(talismans[0].Definition!, 1, maximumAmount);
        requirement.AddPercentage = 1;
        var settings = CreateSettings(50, requirement);
        settings.MaximumSuccessPercent = 60;

        new SimpleItemCraftingHandler(settings).TryGetRequiredItems(player, out var links, out var rate);

        Assert.That(rate, Is.EqualTo(expectedRate));
        Assert.That(links.Single().GetTakenPieces().Single().Pieces, Is.EqualTo(expectedTaken));
    }

    /// <summary>A big result finds its place although the rest of a stack lies in the middle of the machine.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ABigResultFindsItsPlaceNextToTheRestAsync()
    {
        var player = await CreatePlayerAsync().ConfigureAwait(false);
        var jewel = CreateItem(player, CreateDefinition(14, 16, "Jewel of Life"), 10);
        Assert.That(await player.TemporaryStorage!.AddItemAsync(11, jewel).ConfigureAwait(false), Is.True);
        var settings = CreateSettings(100, CreateRequirement(jewel.Definition!, 1, 1));
        var big = settings.ResultItems.Single().ItemDefinition!;
        big.Width = 5;
        big.Height = 4;

        var (result, item) = await new SimpleItemCraftingHandler(settings).DoMixAsync(player, 0).ConfigureAwait(false);

        Assert.That(result, Is.EqualTo(CraftingResult.Success));
        Assert.That(player.TemporaryStorage.Items, Is.EquivalentTo(new[] { jewel, item }));
        Assert.That(player.TemporaryStorage.GetItem(jewel.ItemSlot), Is.SameAs(jewel));
        Assert.That(jewel.Durability, Is.EqualTo(9));
    }

    /// <summary>
    /// With a full inventory, a mix which would leave the rest of a stack and a result is refused before anything is taken;
    /// with a second free place, both come back to the inventory when the player leaves.
    /// </summary>
    /// <param name="freePlaces">The free places of the inventory.</param>
    /// <returns>The task.</returns>
    [TestCase(1)]
    [TestCase(2)]
    public async Task NothingIsLostWithAFullInventoryAsync(int freePlaces)
    {
        var player = await CreatePlayerAsync().ConfigureAwait(false);
        var filler = CreateDefinition(14, 501, "Filler");
        while (player.Inventory!.FreeSlots.Skip(freePlaces).Any())
        {
            Assert.That(await player.Inventory.AddItemAsync(CreateItem(player, filler, 1)).ConfigureAwait(false), Is.True);
        }

        var jewels = await AddAsync(player, CreateDefinition(14, 16, "Jewel of Life"), 10).ConfigureAwait(false);
        var settings = CreateSettings(100, CreateRequirement(jewels[0].Definition!, 1, 1));

        var (result, item) = await new SimpleItemCraftingHandler(settings).DoMixAsync(player, 0).ConfigureAwait(false);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Verify(
            v => v!.ShowMessageAsync(PlayerMessage.MixNeedsFreePlaces, MessageType.BlueNormal),
            freePlaces == 1 ? Times.Once() : Times.Never());
        await player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.That(result, Is.EqualTo(freePlaces == 1 ? CraftingResult.TooManyItems : CraftingResult.Success));
        var inventory = player.SelectedCharacter?.Inventory?.Items ?? player.Inventory.Items.ToList();
        Assert.That(inventory, Does.Contain(jewels[0]));
        Assert.That(jewels[0].Durability, Is.EqualTo(freePlaces == 1 ? 10 : 9));
        if (item is not null)
        {
            Assert.That(inventory, Does.Contain(item));
        }
    }

    /// <summary>The Fenrir upgrades accept their jewels as stacks.</summary>
    /// <param name="gold">Whether it's the golden upgrade.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task TheFenrirUpgradeTakesFiveJewelsOfLifeAsync(bool gold)
    {
        var player = await CreatePlayerAsync().ConfigureAwait(false);
        await AddAsync(player, CreateDefinition(13, 37, "Horn of Fenrir"), 1).ConfigureAwait(false);
        await AddAsync(player, CreateDefinition(12, 15, "Jewel of Chaos"), 3).ConfigureAwait(false);
        await AddAsync(player, CreateDefinition(14, 16, "Jewel of Life"), 8).ConfigureAwait(false);
        var sword = CreateItem(player, CreateWeapon(), 20);
        sword.Level = 9;
        sword.ItemOptions.Add(new BasicModel.ItemOptionLink { ItemOption = new BasicModel.IncreasableItemOption { OptionType = ItemOptionTypes.Option }, Level = 1 });
        Assert.That(await player.TemporaryStorage!.AddItemAsync(sword).ConfigureAwait(false), Is.True);
        BaseItemCraftingHandler handler = gold ? new FenrirUpgradeCraftingGold() : new FenrirUpgradeCrafting();

        var result = handler.TryGetRequiredItems(player, out var links, out _);

        Assert.That(result, Is.Null);
        var taken = links.SelectMany(link => link.GetTakenPieces()).ToDictionary(t => t.Item.Definition!.Number, t => t.Pieces);
        Assert.That(taken[15], Is.EqualTo(1));
        Assert.That(taken[16], Is.EqualTo(5));
    }

    /// <summary>The Fenrir upgrade takes Talismans of Luck for one percent each.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheFenrirUpgradeTakesTalismansOfLuckAsync()
    {
        var player = await CreatePlayerAsync().ConfigureAwait(false);
        await AddAsync(player, CreateDefinition(13, 37, "Horn of Fenrir"), 1).ConfigureAwait(false);
        await AddAsync(player, CreateDefinition(12, 15, "Jewel of Chaos"), 1).ConfigureAwait(false);
        await AddAsync(player, CreateDefinition(14, 16, "Jewel of Life"), 5).ConfigureAwait(false);
        var sword = CreateItem(player, CreateWeapon(), 20);
        sword.Level = 9;
        sword.ItemOptions.Add(new BasicModel.ItemOptionLink { ItemOption = new BasicModel.IncreasableItemOption { OptionType = ItemOptionTypes.Option }, Level = 1 });
        Assert.That(await player.TemporaryStorage!.AddItemAsync(sword).ConfigureAwait(false), Is.True);
        var handler = new FenrirUpgradeCrafting();
        Assert.That(handler.TryGetRequiredItems(player, out _, out var without), Is.Null);
        await AddAsync(player, CreateDefinition(14, 53, "Talisman of Luck"), 7).ConfigureAwait(false);

        Assert.That(handler.TryGetRequiredItems(player, out var links, out var rate), Is.Null);

        Assert.That(rate, Is.EqualTo(without + 7));
        Assert.That(links.Last().GetTakenPieces().Single().Pieces, Is.EqualTo(7));
    }

    private static void AssertLeft(Player player, IReadOnlyList<Item> items, params int[] left)
    {
        Assert.That(items.Select(item => player.TemporaryStorage!.Items.Contains(item) ? (int)item.Durability : 0), Is.EqualTo(left));
    }

    private static async ValueTask<Player> CreatePlayerAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.TryAddMoney(10_000_000);
        return player;
    }

    private static BasicModel.SimpleCraftingSettings CreateSettings(byte rate, ItemCraftingRequiredItem requirement)
    {
        var settings = new BasicModel.SimpleCraftingSettings { SuccessPercent = rate };
        settings.RequiredItems.Add(requirement);
        settings.ResultItems.Add(new BasicModel.ItemCraftingResultItem { ItemDefinition = CreateDefinition(14, 500, "Result"), Durability = 1 });
        return settings;
    }

    private static BasicModel.ItemCraftingRequiredItem CreateRequirement(ItemDefinition definition, int minimum, int maximum)
    {
        var requirement = new BasicModel.ItemCraftingRequiredItem { MinimumAmount = (byte)minimum, MaximumAmount = (byte)maximum, MaximumItemLevel = 15 };
        requirement.PossibleItems.Add(definition);
        return requirement;
    }

    private static BasicModel.ItemDefinition CreateDefinition(byte group, short number, string name) =>
        new() { Group = group, Number = number, Name = name, Width = 1, Height = 1, Durability = 50, Value = 100, IsActive = true };

    private static BasicModel.ItemDefinition CreateWeapon()
    {
        var weapon = CreateDefinition(0, 1, "Sword");
        weapon.ItemSlot = new BasicModel.ItemSlotType { ItemSlots = { 0 } };
        weapon.BasePowerUpAttributes.Add(new BasicModel.ItemBasePowerUpDefinition { TargetAttribute = HNMO.GameLogic.Attributes.Stats.AttackSpeedByWeapon });
        return weapon;
    }

    private static Item CreateItem(Player player, ItemDefinition definition, int pieces)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = definition;
        item.Durability = pieces;
        return item;
    }

    private static async ValueTask<List<Item>> AddAsync(Player player, ItemDefinition definition, params int[] stacks)
    {
        var items = new List<Item>();
        foreach (var pieces in stacks)
        {
            var item = CreateItem(player, definition, pieces);
            Assert.That(await player.TemporaryStorage!.AddItemAsync(item).ConfigureAwait(false), Is.True);
            items.Add(item);
        }

        return items;
    }
}

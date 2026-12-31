// <copyright file="NpcBuyBackTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.Interfaces;

/// <summary>
/// Tests for <see cref="NpcBuyBackService"/>.
/// </summary>
[TestFixture]
public class NpcBuyBackTests
{
    /// <summary>
    /// Verifies that selling an item records it and buying it back restores the item with its
    /// level, skill, sockets, and options while deducting Zen once.
    /// </summary>
    [Test]
    public async ValueTask RecordAndBuyBackRestoresItemWithOptionsAndDeductsZenAsync()
    {
        var now = new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);
        var service = new NpcBuyBackService(new NpcBuyBackConfig(), () => now);
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Money = 50_000;
        player.OpenedNpc = CreateMerchant(251);

        var def = CreateSwordDefinition();
        var soldItem = CreateDetailedItem(def, level: 9, durability: 25, hasSkill: true, socketCount: 2);
        service.RecordSale(player, soldItem, sellingPrice: 12_345);

        var entries = service.ListActive(player);
        Assert.That(entries, Has.Count.EqualTo(1));
        Assert.That(entries[0].ItemName, Is.EqualTo("Test Blade"));
        Assert.That(entries[0].Level, Is.EqualTo(9));
        Assert.That(entries[0].HasSkill, Is.True);
        Assert.That(entries[0].IsExcellent, Is.True);
        Assert.That(entries[0].BuyBackZenCost, Is.EqualTo(12_345u));

        var result = await service.BuyBackAsync(player, entries[0].EntryId).ConfigureAwait(false);
        Assert.That(result.Status, Is.EqualTo(NpcBuyBackStatus.Restored));
        Assert.That(player.Money, Is.EqualTo(50_000 - 12_345));
        Assert.That(service.ListActive(player), Is.Empty);

        var restored = player.Inventory!.Items.Single(i => i.Definition == def);
        Assert.That(restored.Level, Is.EqualTo(9));
        Assert.That(restored.HasSkill, Is.True);
        Assert.That(restored.SocketCount, Is.EqualTo(2));
        Assert.That(restored.ItemOptions, Has.Count.EqualTo(1));

        var secondAttempt = await service.BuyBackAsync(player, entries[0].EntryId).ConfigureAwait(false);
        Assert.That(secondAttempt.Status, Is.EqualTo(NpcBuyBackStatus.NotFoundOrExpired));
    }

    /// <summary>
    /// Verifies that insufficient Zen fails cleanly without removing the buy-back entry.
    /// </summary>
    [Test]
    public async ValueTask BuyBackWithInsufficientZenKeepsEntryAsync()
    {
        var now = new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);
        var service = new NpcBuyBackService(new NpcBuyBackConfig(), () => now);
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Money = 100;
        player.OpenedNpc = CreateMerchant(251);

        var soldItem = CreateDetailedItem(CreateSwordDefinition(), level: 3, durability: 10, hasSkill: false, socketCount: 0);
        service.RecordSale(player, soldItem, sellingPrice: 5_000);
        var entryId = service.ListActive(player).Single().EntryId;

        var result = await service.BuyBackAsync(player, entryId).ConfigureAwait(false);
        Assert.That(result.Status, Is.EqualTo(NpcBuyBackStatus.InsufficientZen));
        Assert.That(player.Money, Is.EqualTo(100));
        Assert.That(service.ListActive(player), Has.Count.EqualTo(1));
    }

    /// <summary>
    /// Verifies that a full inventory refuses buy-back without charging Zen or removing the entry.
    /// </summary>
    [Test]
    public async ValueTask BuyBackWhenInventoryFullKeepsEntryAsync()
    {
        var now = new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);
        var service = new NpcBuyBackService(new NpcBuyBackConfig(), () => now);
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Money = 50_000;
        player.OpenedNpc = CreateMerchant(251);

        var hugeDef = CreateSwordDefinition();
        hugeDef.Width = 8;
        hugeDef.Height = 8;
        await player.Inventory!.AddItemAsync(12, CreateDetailedItem(CreateSwordDefinition(), 0, 1, false, 0)).ConfigureAwait(false);

        service.RecordSale(player, CreateDetailedItem(hugeDef, 0, 1, false, 0), sellingPrice: 1_000);
        var entryId = service.ListActive(player).Single().EntryId;

        var result = await service.BuyBackAsync(player, entryId).ConfigureAwait(false);
        Assert.That(result.Status, Is.EqualTo(NpcBuyBackStatus.InventoryFull));
        Assert.That(player.Money, Is.EqualTo(50_000));
        Assert.That(service.ListActive(player), Has.Count.EqualTo(1));
    }

    /// <summary>
    /// Verifies that expired entries are pruned and cannot be bought back.
    /// </summary>
    [Test]
    public async ValueTask ExpiredEntryCannotBeBoughtBackAsync()
    {
        var now = new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);
        var service = new NpcBuyBackService(new NpcBuyBackConfig { RetentionSeconds = 60 }, () => now);
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Money = 50_000;
        player.OpenedNpc = CreateMerchant(251);

        service.RecordSale(player, CreateDetailedItem(CreateSwordDefinition(), 0, 1, false, 0), sellingPrice: 1_000);
        var entryId = service.ListActive(player).Single().EntryId;

        now = now.AddSeconds(61);
        Assert.That(service.ListActive(player), Is.Empty);

        var result = await service.BuyBackAsync(player, entryId).ConfigureAwait(false);
        Assert.That(result.Status, Is.EqualTo(NpcBuyBackStatus.NotFoundOrExpired));
    }

    /// <summary>
    /// Verifies that buy-back requires an open merchant NPC and respects disabled/Classic gating.
    /// </summary>
    [Test]
    public async ValueTask RequiresOpenMerchantAndRespectsDisabledConfigAsync()
    {
        var service = new NpcBuyBackService(new NpcBuyBackConfig { Enabled = false });
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.OpenedNpc = CreateMerchant(251);
        service.RecordSale(player, CreateDetailedItem(CreateSwordDefinition(), 0, 1, false, 0), sellingPrice: 1_000);
        Assert.That(service.ListActive(player), Is.Empty);

        service.Config = new NpcBuyBackConfig { Enabled = true };
        service.RecordSale(player, CreateDetailedItem(CreateSwordDefinition(), 0, 1, false, 0), sellingPrice: 1_000);
        var entryId = service.ListActive(player).Single().EntryId;

        player.OpenedNpc = null;
        var noMerchant = await service.BuyBackAsync(player, entryId).ConfigureAwait(false);
        Assert.That(noMerchant.Status, Is.EqualTo(NpcBuyBackStatus.NoOpenMerchant));

        // Sign-out clears the shared buy-back list for the character.
        var savedChar = player.SelectedCharacter!;
        if (savedChar.Id == Guid.Empty)
        {
            savedChar.Id = Guid.NewGuid();
        }

        NpcBuyBackService.Shared.ClearCharacter(savedChar.Id);
        player.OpenedNpc = CreateMerchant(251);
        NpcBuyBackService.Shared.RecordSale(
            player,
            CreateDetailedItem(CreateSwordDefinition(), 0, 1, false, 0),
            sellingPrice: 1_000);
        Assert.That(NpcBuyBackService.Shared.ListActive(player), Has.Count.EqualTo(1));
        await player.SetSelectedCharacterAsync(null).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(savedChar).ConfigureAwait(false);
        Assert.That(NpcBuyBackService.Shared.ListActive(player), Is.Empty);
    }

    private static NonPlayerCharacter CreateMerchant(short npcNumber)
    {
        var store = new Mock<ItemStorage>();
        store.SetupAllProperties();
        store.Setup(s => s.Items).Returns(new List<Item>());
        return new NonPlayerCharacter(null!, new MonsterDefinition { Number = npcNumber, MerchantStore = store.Object }, null!);
    }

    private static ItemDefinition CreateSwordDefinition() => new()
    {
        Name = "Test Blade",
        Group = 0,
        Number = 5,
        Width = 1,
        Height = 2,
        Durability = 30,
        IsActive = true,
        DropLevel = 10,
    };

    private static Item CreateDetailedItem(ItemDefinition def, byte level, double durability, bool hasSkill, byte socketCount)
    {
        var excOption = new IncreasableItemOption
        {
            OptionType = ItemOptionTypes.Excellent,
            Number = 1,
        };
        var link = new ItemOptionLink
        {
            ItemOption = excOption,
            Level = 1,
            Index = 0,
        };

        var item = new Mock<Item>();
        item.SetupAllProperties();
        item.Setup(i => i.ItemOptions).Returns(new List<ItemOptionLink> { link });
        item.Setup(i => i.ItemSetGroups).Returns(new List<ItemOfItemSet>());
        item.Object.Definition = def;
        item.Object.Level = level;
        item.Object.Durability = durability;
        item.Object.HasSkill = hasSkill;
        item.Object.SocketCount = socketCount;
        return item.Object;
    }
}

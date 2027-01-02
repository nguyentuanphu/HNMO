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
        var service = new NpcBuyBackService(new NpcBuyBackConfig { Enabled = true }, () => now);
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
        Assert.That(restored.Serial, Is.EqualTo(soldItem.Serial));
        Assert.That(restored.PetExperience, Is.EqualTo(soldItem.PetExperience));
        Assert.That(restored.PentagramElement, Is.EqualTo(soldItem.PentagramElement));
        Assert.That(restored.PentagramErrtels, Is.EqualTo(soldItem.PentagramErrtels));
        Assert.That(restored.ExpiresAtUtc, Is.EqualTo(soldItem.ExpiresAtUtc));

        var secondAttempt = await service.BuyBackAsync(player, entries[0].EntryId).ConfigureAwait(false);
        Assert.That(secondAttempt.Status, Is.EqualTo(NpcBuyBackStatus.NotFoundOrExpired));
    }

    /// <summary>
    /// Verifies that every writable property on <see cref="Item"/> is either preserved by buy-back
    /// or explicitly excluded (slot and personal-store pricing).
    /// </summary>
    [Test]
    public async ValueTask AllWritableItemPropertiesArePreservedOrExplicitlyExcludedAsync()
    {
        var excluded = new HashSet<string>(StringComparer.Ordinal)
        {
            nameof(Item.ItemSlot),
            nameof(Item.StorePrice),
            nameof(Item.StorePriceItemDefinition),
            nameof(Item.StorePriceCoinType),
            nameof(Item.ItemOptions),
            nameof(Item.ItemSetGroups),
        };

        var now = new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);
        var expires = new DateTime(2027, 1, 7, 10, 0, 0, DateTimeKind.Utc);
        var serial = Guid.NewGuid();
        var def = CreateSwordDefinition();

        var sold = CreateDetailedItem(def, level: 11, durability: 22.5, hasSkill: true, socketCount: 3);
        sold.PetExperience = 4321;
        sold.Serial = serial;
        sold.PentagramElement = 4;
        sold.PentagramErrtels = "1:2|3:4|||";
        sold.ExpiresAtUtc = expires;

        var service = new NpcBuyBackService(new NpcBuyBackConfig { Enabled = true }, () => now);
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Money = 100_000;
        player.OpenedNpc = CreateMerchant(251);

        service.RecordSale(player, sold, sellingPrice: 2_500);
        var entryId = service.ListActive(player).Single().EntryId;
        var res = await service.BuyBackAsync(player, entryId).ConfigureAwait(false);
        Assert.That(res.Status, Is.EqualTo(NpcBuyBackStatus.Restored));

        var restored = player.Inventory!.Items.Single(i => i.Definition == def);
        var props = typeof(Item)
            .GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public)
            .Where(p => p.CanRead && p.CanWrite && !excluded.Contains(p.Name));

        foreach (var prop in props)
        {
            Assert.That(
                prop.GetValue(restored),
                Is.EqualTo(prop.GetValue(sold)),
                $"Property '{prop.Name}' on Item was not preserved by NPC Buy-Back.");
        }
    }

    /// <summary>
    /// Verifies that a bound gift keeps its exact serial and stays bound to the account after buy-back.
    /// </summary>
    [Test]
    public async ValueTask BoundGiftStaysBoundAndKeepsSerialAfterBuyBackAsync()
    {
        var serial = Guid.NewGuid();
        GiftItemRegistry.ResetForTests();
        GiftItemRegistry.Register(new GiftItemTag(
            Serial: serial,
            IsGift: true,
            IsBound: true,
            GiftId: Guid.NewGuid(),
            Source: "TestGift",
            GrantedBy: "admin",
            Reason: "test",
            CreatedAtUtc: DateTimeOffset.UtcNow));
        try
        {
            var service = new NpcBuyBackService(new NpcBuyBackConfig { Enabled = true });
            var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
            player.Money = 50_000;
            player.OpenedNpc = CreateMerchant(251);

            var def = CreateSwordDefinition();
            var gift = CreateDetailedItem(def, level: 0, durability: 20, hasSkill: false, socketCount: 0);
            gift.Serial = serial;

            service.RecordSale(player, gift, sellingPrice: 500);
            var entryId = service.ListActive(player).Single().EntryId;
            var res = await service.BuyBackAsync(player, entryId).ConfigureAwait(false);
            Assert.That(res.Status, Is.EqualTo(NpcBuyBackStatus.Restored));

            var restored = player.Inventory!.Items.Single(i => i.Definition == def);
            Assert.That(restored.Serial, Is.EqualTo(serial));
            Assert.That(GiftItemRegistry.IsBound(restored.Serial), Is.True);
            Assert.That(restored.IsBoundToOwner(), Is.True);
        }
        finally
        {
            GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// Verifies that insufficient Zen fails cleanly without removing the buy-back entry.
    /// </summary>
    [Test]
    public async ValueTask BuyBackWithInsufficientZenKeepsEntryAsync()
    {
        var now = new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);
        var service = new NpcBuyBackService(new NpcBuyBackConfig { Enabled = true }, () => now);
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
        var service = new NpcBuyBackService(new NpcBuyBackConfig { Enabled = true }, () => now);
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
        var service = new NpcBuyBackService(new NpcBuyBackConfig { Enabled = true, RetentionSeconds = 60 }, () => now);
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

        // Without an active NpcBuyBackFeaturePlugIn, Shared must fail closed (off).
        NpcBuyBackService.Shared.ClearCharacter(savedChar.Id);
        player.OpenedNpc = CreateMerchant(251);
        NpcBuyBackService.Shared.RecordSale(
            player,
            CreateDetailedItem(CreateSwordDefinition(), 0, 1, false, 0),
            sellingPrice: 1_000);
        Assert.That(NpcBuyBackService.Shared.ListActive(player), Is.Empty);
        var disabledRes = await NpcBuyBackService.Shared.BuyBackAsync(player, Guid.NewGuid()).ConfigureAwait(false);
        Assert.That(disabledRes.Status, Is.EqualTo(NpcBuyBackStatus.Disabled));

        // When an isolated service instance records a sale, sign-out clears the character list.
        service.Config = new NpcBuyBackConfig { Enabled = true };
        service.RecordSale(player, CreateDetailedItem(CreateSwordDefinition(), 0, 1, false, 0), sellingPrice: 1_000);
        Assert.That(service.ListActive(player), Has.Count.EqualTo(1));
        await player.SetSelectedCharacterAsync(null).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(savedChar).ConfigureAwait(false);
        Assert.That(NpcBuyBackService.Shared.ListActive(player), Is.Empty);
    }

    /// <summary>
    /// NPC Buy-Back starts OFF by default in all four realms (S6.3, S9, Arena, Classic),
    /// Classic requires BOTH Enabled and ClassicOptIn, and upgrades without an active
    /// <see cref="NpcBuyBackFeaturePlugIn"/> fail closed OFF on every realm.
    /// </summary>
    [Test]
    public void DefaultsStartOffOnAllRealmsAndFailClosedOnUpgrade()
    {
        var defaults = new NpcBuyBackSettings().ToConfig();
        Assert.Multiple(() =>
        {
            Assert.That(defaults.Enabled, Is.False);
            Assert.That(defaults.ClassicOptIn, Is.False);
            Assert.That(defaults.IsActiveForRealm(isClassic: false), Is.False);
            Assert.That(defaults.IsActiveForRealm(isClassic: true), Is.False);
        });

        // On Classic, ClassicOptIn alone must not enable buy-back while Enabled is off.
        var classicOnly = new NpcBuyBackSettings { Enabled = false, ClassicOptIn = true }.ToConfig();
        Assert.Multiple(() =>
        {
            Assert.That(classicOnly.IsActiveForRealm(isClassic: false), Is.False);
            Assert.That(classicOnly.IsActiveForRealm(isClassic: true), Is.False);
        });

        // One switch (Enabled = true) enables S6.3, S9, and Arena; Classic needs both.
        var enabledOnly = new NpcBuyBackSettings { Enabled = true, ClassicOptIn = false }.ToConfig();
        Assert.Multiple(() =>
        {
            Assert.That(enabledOnly.IsActiveForRealm(isClassic: false), Is.True);
            Assert.That(enabledOnly.IsActiveForRealm(isClassic: true), Is.False);
        });

        var upgradeEffective = NpcBuyBackService.Shared.GetEffectiveConfig(gameContext: null);
        Assert.Multiple(() =>
        {
            Assert.That(upgradeEffective.Enabled, Is.False);
            Assert.That(upgradeEffective.IsActiveForRealm(isClassic: false), Is.False);
            Assert.That(upgradeEffective.IsActiveForRealm(isClassic: true), Is.False);
        });
    }

    /// <summary>
    /// Verifies that <see cref="NpcBuyBackService.GetEffectiveConfig"/> reads the active
    /// <see cref="NpcBuyBackFeaturePlugIn"/> settings on the game context even when the base
    /// <see cref="NpcBuyBackService.Config"/> is disabled (matching <c>HnmoNpcBuyBackHandlerPlugIn.SendStateAsync</c>).
    /// </summary>
    [Test]
    public async ValueTask EffectiveConfigReadsActiveFeaturePlugInOverBaseConfigAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var plugin = new NpcBuyBackFeaturePlugIn
        {
            Configuration = new NpcBuyBackSettings
            {
                Enabled = true,
                ClassicOptIn = true,
                MaxRetainedEntries = 7,
                RetentionSeconds = 120,
            },
        };

        player.GameContext.FeaturePlugIns.AddPlugIn(plugin, true);
        var service = new NpcBuyBackService(new NpcBuyBackConfig { Enabled = false, ClassicOptIn = false });
        var effective = service.GetEffectiveConfig(player.GameContext);
        var sharedEffective = NpcBuyBackService.Shared.GetEffectiveConfig(player.GameContext);
        Assert.Multiple(() =>
        {
            Assert.That(effective.Enabled, Is.True);
            Assert.That(effective.ClassicOptIn, Is.True);
            Assert.That(effective.IsActiveForRealm(isClassic: false), Is.True);
            Assert.That(effective.IsActiveForRealm(isClassic: true), Is.True);
            Assert.That(effective.MaxRetainedEntries, Is.EqualTo(7));
            Assert.That(effective.RetentionSeconds, Is.EqualTo(120));
            Assert.That(sharedEffective.Enabled, Is.True);
            Assert.That(sharedEffective.ClassicOptIn, Is.True);
        });

        // Verify dead bound-item guard removal did not break RecordSale for normal items with generated serial.
        player.OpenedNpc = CreateMerchant(251);
        var item = CreateDetailedItem(CreateSwordDefinition(), level: 4, durability: 15, hasSkill: false, socketCount: 0);
        item.Serial = Guid.Empty;
        service.RecordSale(player, item, sellingPrice: 2_000);
        Assert.That(service.ListActive(player), Has.Count.EqualTo(1));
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

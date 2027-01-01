// <copyright file="EventInventoryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.EventInventory;
using HNMO.Interfaces;
using HNMO.Persistence;
using Moq;

/// <summary>
/// Unit tests for the 32-slot Season 9 <see cref="EventInventoryStore"/> and <see cref="EventInventoryFeaturePlugIn"/>.
/// </summary>
[TestFixture]
public class EventInventoryTests
{
    private Func<string> _previousRealm = null!;

    [SetUp]
    public void SetUp()
    {
        this._previousRealm = EventInventoryStore.CurrentRealm;
        EventInventoryStore.CurrentRealm = () => "s9";
    }

    [TearDown]
    public void TearDown()
    {
        EventInventoryStore.CurrentRealm = this._previousRealm;
        GiftItemRegistry.ResetForTests();
    }

    [Test]
    public void DefaultsStartOffAndSeasonNineOnly()
    {
        var defaults = new EventInventorySettings();
        Assert.Multiple(() =>
        {
            Assert.That(defaults.Enabled, Is.False);
            Assert.That(defaults.SeasonNineOnly, Is.True);
        });
    }

    [Test]
    public async ValueTask FeatureFlagGatesNonS9AndDisabledContextsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        Assert.That(EventInventoryStore.IsActiveForPlayer(player), Is.False);

        var plugIn = new EventInventoryFeaturePlugIn
        {
            Configuration = new EventInventorySettings { Enabled = true, SeasonNineOnly = true },
        };
        player.GameContext.FeaturePlugIns.AddPlugIn(plugIn, true);
        Assert.That(EventInventoryStore.IsActiveForPlayer(player), Is.True);

        EventInventoryStore.CurrentRealm = () => "s6";
        Assert.That(EventInventoryStore.IsActiveForPlayer(player), Is.False);

        plugIn.Configuration.SeasonNineOnly = false;
        Assert.That(EventInventoryStore.IsActiveForPlayer(player), Is.True);
    }

    [Test]
    public async ValueTask HoldsUpTo32ItemsAndRejects33rdWithFullAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        EnablePlugin(player);
        var accountId = EnsurePersistentAccountId(player);
        var characterId = player.SelectedCharacter!.Id;
        var def = RegisterSword(player);

        for (var i = 0; i < EventInventoryStore.Capacity; i++)
        {
            var item = CreateItem(def, level: (byte)(i % 6));
            var res = await EventInventoryStore.AddItemAsync(
                player.GameContext.PersistenceContextProvider,
                player.GameContext.Configuration,
                accountId,
                characterId,
                item,
                source: "event",
                gameContext: player.GameContext).ConfigureAwait(false);
            Assert.That(res.Succeeded, Is.True, $"Slot {i} should succeed.");
            Assert.That(res.Slot, Is.EqualTo(i));
        }

        var overflow = await EventInventoryStore.AddItemAsync(
            player.GameContext.PersistenceContextProvider,
            player.GameContext.Configuration,
            accountId,
            characterId,
            CreateItem(def, level: 0),
            source: "event",
            gameContext: player.GameContext).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(overflow.Succeeded, Is.False);
            Assert.That(overflow.Error, Is.EqualTo("full"));
        });

        var list = await EventInventoryStore.ListAsync(
            player.GameContext.PersistenceContextProvider,
            player.GameContext.Configuration,
            accountId,
            characterId).ConfigureAwait(false);
        Assert.That(list, Has.Count.EqualTo(EventInventoryStore.Capacity));
    }

    [Test]
    public async ValueTask RoundTripPreservesSerialAndBoundGiftAndFailsClosedWhenBagFullAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        EnablePlugin(player);
        EnsurePersistentAccountId(player);
        var def = RegisterSword(player);
        var serial = Guid.NewGuid();
        GiftItemRegistry.Register(new GiftItemTag(
            Serial: serial,
            IsGift: true,
            IsBound: true,
            GiftId: Guid.NewGuid(),
            Source: "EventGift",
            GrantedBy: "admin",
            Reason: "test",
            CreatedAtUtc: DateTimeOffset.UtcNow));

        var item = CreateItem(def, level: 7);
        item.Serial = serial;
        item.PetExperience = 321;
        item.PentagramElement = 2;
        item.PentagramErrtels = "1:1||||";
        await player.Inventory!.AddItemAsync(12, item).ConfigureAwait(false);

        // Move bag -> event inventory.
        var toEvent = await EventInventoryStore.MoveFromMainBagAsync(player, mainBagSlot: 12).ConfigureAwait(false);
        Assert.That(toEvent.Succeeded, Is.True);
        Assert.That(toEvent.Slot, Is.EqualTo(0));
        Assert.That(player.Inventory.GetItem(12), Is.Null);

        // Fill bag with a blocker so withdraw MUST fail closed and keep the event inventory entry untouched.
        var blockerDef = new ItemDefinition
        {
            Name = "Blocker",
            Group = 0,
            Number = 99,
            Width = 8,
            Height = 8,
            Durability = 10,
            IsActive = true,
            MaximumItemLevel = 15,
        };
        player.GameContext.Configuration.Items.Add(blockerDef);
        var blocker = CreateItem(blockerDef, level: 0);
        await player.Inventory.AddItemAsync(12, blocker).ConfigureAwait(false);

        var blocked = await EventInventoryStore.MoveToMainBagAsync(player, toEvent.EntryId).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(blocked.Succeeded, Is.False);
            Assert.That(blocked.Error, Is.EqualTo("bagFull"));
        });

        // Clear blocker and withdraw cleanly.
        await player.Inventory.RemoveItemAsync(blocker).ConfigureAwait(false);
        var backToBag = await EventInventoryStore.MoveToMainBagAsync(player, toEvent.EntryId).ConfigureAwait(false);
        Assert.That(backToBag.Succeeded, Is.True);

        var restored = player.Inventory.GetItem((byte)backToBag.Slot!);
        Assert.That(restored, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(restored!.Serial, Is.EqualTo(serial));
            Assert.That(restored.Level, Is.EqualTo(7));
            Assert.That(restored.PetExperience, Is.EqualTo(321));
            Assert.That(restored.PentagramElement, Is.EqualTo(2));
            Assert.That(restored.PentagramErrtels, Is.EqualTo("1:1||||"));
            Assert.That(GiftItemRegistry.IsBound(restored.Serial), Is.True);
        });
    }

    [Test]
    public async ValueTask RejectsTransfersWhileBackupInventoryIsOpenAndRejectsNonBagSlotsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        EnablePlugin(player);
        EnsurePersistentAccountId(player);
        RegisterSword(player);

        var invalidStore = await EventInventoryStore.MoveFromMainBagAsync(player, InventoryConstants.FirstStoreItemSlotIndex).ConfigureAwait(false);
        Assert.That(invalidStore.Error, Is.EqualTo("invalidSlot"));

        var invalidPentagram = await EventInventoryStore.MoveFromMainBagAsync(player, InventoryConstants.PentagramSlot).ConfigureAwait(false);
        Assert.That(invalidPentagram.Error, Is.EqualTo("invalidSlot"));

        player.BackupInventory = new BackupItemStorage(player.Inventory!.ItemStorage);
        var busy = await EventInventoryStore.MoveFromMainBagAsync(player, 12).ConfigureAwait(false);
        Assert.That(busy.Error, Is.EqualTo("busy"));
    }

    [Test]
    public async ValueTask SurvivesCharacterDeleteAndRestoreAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        EnablePlugin(player);
        var accountId = EnsurePersistentAccountId(player);
        var character = player.SelectedCharacter!;
        var characterId = character.Id;
        var def = RegisterSword(player);

        var item = CreateItem(def, level: 4);
        var serial = Guid.NewGuid();
        item.Serial = serial;
        await player.Inventory!.AddItemAsync(12, item).ConfigureAwait(false);

        var moved = await EventInventoryStore.MoveFromMainBagAsync(player, 12).ConfigureAwait(false);
        Assert.That(moved.Succeeded, Is.True);

        // Simulate deleting the character from the account (detaching from active selection) and later restoring the same character id.
        await player.SetSelectedCharacterAsync(null).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);

        var afterRestore = await EventInventoryStore.ListAsync(
            player.GameContext.PersistenceContextProvider,
            player.GameContext.Configuration,
            accountId,
            characterId).ConfigureAwait(false);
        Assert.That(afterRestore, Has.Count.EqualTo(1));
        Assert.That(afterRestore[0].Record.Serial, Is.EqualTo(serial));

        var withdrawn = await EventInventoryStore.MoveToMainBagAsync(player, moved.EntryId).ConfigureAwait(false);
        Assert.That(withdrawn.Succeeded, Is.True);
        Assert.That(player.Inventory.GetItem((byte)withdrawn.Slot!)!.Serial, Is.EqualTo(serial));
    }

    [Test]
    public async ValueTask BackupPayloadRoundTripsEventInventoryRecordAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        EnablePlugin(player);
        var accountId = EnsurePersistentAccountId(player);
        var characterId = player.SelectedCharacter!.Id;
        var def = RegisterSword(player);

        var item = CreateItem(def, level: 9);
        var serial = Guid.NewGuid();
        item.Serial = serial;
        item.PetExperience = 777;
        item.PentagramElement = 3;
        item.PentagramErrtels = "2:3||||";

        var added = await EventInventoryStore.AddItemAsync(
            player.GameContext.PersistenceContextProvider,
            player.GameContext.Configuration,
            accountId,
            characterId,
            item,
            source: "event",
            gameContext: player.GameContext).ConfigureAwait(false);
        Assert.That(added.Succeeded, Is.True);

        // Verify the raw AssetOperation row stored in the database round-trips intact through JSON backup/restore.
        using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        var rows = await context.GetPendingAssetOperationsAsync(accountId).ConfigureAwait(false);
        var row = rows.Single(r => r.Id == added.EntryId);
        Assert.That(row.Kind, Is.EqualTo(EventInventoryStore.Kind));
        Assert.That(row.PendingCount, Is.EqualTo(1));
        Assert.That(row.PendingKey, Is.EqualTo(EventInventoryStore.CharacterKey(characterId)));

        var backupJson = System.Text.Json.JsonSerializer.Serialize(row.Detail);
        var restoredDetail = System.Text.Json.JsonSerializer.Deserialize<string>(backupJson);
        var restoredRecord = System.Text.Json.JsonSerializer.Deserialize<EventInventoryRecord>(restoredDetail!);
        Assert.That(restoredRecord, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(restoredRecord!.CharacterId, Is.EqualTo(characterId));
            Assert.That(restoredRecord.Realm, Is.EqualTo("s9"));
            Assert.That(restoredRecord.Slot, Is.EqualTo(0));
            Assert.That(restoredRecord.Serial, Is.EqualTo(serial));
            Assert.That(restoredRecord.Item.Level, Is.EqualTo(9));
            Assert.That(restoredRecord.Item.PetExperience, Is.EqualTo(777));
            Assert.That(restoredRecord.Item.PentagramElement, Is.EqualTo(3));
            Assert.That(restoredRecord.Item.PentagramErrtels, Is.EqualTo("2:3||||"));
        });
    }

    [Test]
    public async ValueTask ConcurrentAddItemsAllocateDistinctSlotsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        EnablePlugin(player);
        var accountId = EnsurePersistentAccountId(player);
        var characterId = player.SelectedCharacter!.Id;
        var def = RegisterSword(player);

        var t1 = EventInventoryStore.AddItemAsync(
            player.GameContext.PersistenceContextProvider,
            player.GameContext.Configuration,
            accountId,
            characterId,
            CreateItem(def, level: 1),
            source: "event",
            gameContext: player.GameContext).AsTask();
        var t2 = EventInventoryStore.AddItemAsync(
            player.GameContext.PersistenceContextProvider,
            player.GameContext.Configuration,
            accountId,
            characterId,
            CreateItem(def, level: 2),
            source: "event",
            gameContext: player.GameContext).AsTask();

        var results = await Task.WhenAll(t1, t2).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(results[0].Succeeded, Is.True);
            Assert.That(results[1].Succeeded, Is.True);
            Assert.That(results[0].Slot, Is.Not.EqualTo(results[1].Slot));
        });
    }

    [Test]
    public async ValueTask CorruptRowReservesSlotAndRefusedSaveKeepsItemInBagAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        EnablePlugin(player);
        var accountId = EnsurePersistentAccountId(player);
        var characterId = player.SelectedCharacter!.Id;
        var def = RegisterSword(player);

        // 1. Insert an unreadable row: AddItemAsync must fail closed with "corruptEntry" instead of reusing a slot.
        using (var ctx = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration))
        {
            var req = new AssetOperationRequest(
                Guid.NewGuid(),
                accountId,
                EventInventoryStore.Kind,
                "corrupt-hash",
                "test",
                "{not-json",
                [],
                EventInventoryStore.CharacterKey(characterId),
                1);
            await ctx.SaveChangesWithAssetOperationAsync(req).ConfigureAwait(false);
        }

        var blocked = await EventInventoryStore.AddItemAsync(
            player.GameContext.PersistenceContextProvider,
            player.GameContext.Configuration,
            accountId,
            characterId,
            CreateItem(def, level: 1),
            source: "event",
            gameContext: player.GameContext).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(blocked.Succeeded, Is.False);
            Assert.That(blocked.Error, Is.EqualTo("corruptEntry"));
        });

        // 2. When MoveFromMainBagAsync fails (e.g. corruptEntry), the item stays in slot 12 and survives a normal save.
        var bagItem = CreateItem(def, level: 3);
        var serial = Guid.NewGuid();
        bagItem.Serial = serial;
        await player.Inventory!.AddItemAsync(12, bagItem).ConfigureAwait(false);

        var refused = await EventInventoryStore.MoveFromMainBagAsync(player, mainBagSlot: 12).ConfigureAwait(false);
        Assert.That(refused.Succeeded, Is.False);
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);

        var kept = player.Inventory.GetItem(12);
        Assert.That(kept, Is.Not.Null);
        Assert.That(kept!.Serial, Is.EqualTo(serial));
    }

    [Test]
    public async ValueTask UncertainCommitDisablesSavesSoNextNormalSaveCannotLoseItemAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        EnablePlugin(player);
        EnsurePersistentAccountId(player);
        var def = RegisterSword(player);
        var item = CreateItem(def, level: 2);
        item.Serial = Guid.NewGuid();
        await player.Inventory!.AddItemAsync(12, item).ConfigureAwait(false);

        // Subsequent calls (CheckReceiptAsync after the lost commit answer) throw so outcome is uncertain.
        var receiptFailingProvider = new Mock<IPersistenceContextProvider>();
        receiptFailingProvider
            .Setup(p => p.CreateNewPlayerContext(It.IsAny<HNMO.DataModel.Configuration.GameConfiguration>()))
            .Throws(new System.IO.IOException("receipt read failed"));
        receiptFailingProvider
            .Setup(p => p.CreateNewContext(It.IsAny<HNMO.DataModel.Configuration.GameConfiguration>()))
            .Throws(new System.IO.IOException("receipt read failed"));
        typeof(GameContext).GetField("<PersistenceContextProvider>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(player.GameContext, receiptFailingProvider.Object);

        // Wrap player's PersistenceContext so SaveChangesWithAssetOperationAsync throws (lost commit answer).
        var realPersistence = player.PersistenceContext;
        var failingPersistence = new Mock<IPlayerContext>();
        failingPersistence
            .Setup(p => p.GetPendingAssetOperationsAsync(It.IsAny<Guid>(), It.IsAny<System.Threading.CancellationToken>()))
            .ReturnsAsync(Array.Empty<AssetOperation>());
        failingPersistence
            .Setup(p => p.SaveChangesWithAssetOperationAsync(It.IsAny<AssetOperationRequest>(), It.IsAny<System.Threading.CancellationToken>()))
            .ThrowsAsync(new System.IO.IOException("commit answer lost"));
        failingPersistence
            .Setup(p => p.SaveChangesAsync(It.IsAny<System.Threading.CancellationToken>()))
            .Returns(() => realPersistence.SaveChangesAsync());
        typeof(Player).GetField("<PersistenceContext>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(player, failingPersistence.Object);

        var res = await EventInventoryStore.MoveFromMainBagAsync(player, mainBagSlot: 12).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(res.Succeeded, Is.False);
            Assert.That(res.Error, Is.EqualTo("uncertain"));
        });
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.False, "Saves must be disabled after an uncertain commit so the DB is not overwritten.");
        if (player.DisconnectWithoutSaveTask is { } task)
        {
            await task.ConfigureAwait(false);
        }
    }

    [Test]
    public async ValueTask WithdrawAlwaysWorksWhenSwitchIsTurnedOffAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        EnablePlugin(player);
        var accountId = EnsurePersistentAccountId(player);
        var def = RegisterSword(player);
        var item = CreateItem(def, level: 4);
        var serial = Guid.NewGuid();
        item.Serial = serial;
        await player.Inventory!.AddItemAsync(12, item).ConfigureAwait(false);

        // Deposit while enabled.
        var deposited = await EventInventoryStore.MoveFromMainBagAsync(player, mainBagSlot: 12).ConfigureAwait(false);
        Assert.That(deposited.Succeeded, Is.True);
        Assert.That(player.Inventory.GetItem(12), Is.Null);

        // Disable the switch afterwards.
        player.GameContext.FeaturePlugIns.GetPlugIn<EventInventoryFeaturePlugIn>()!.Configuration!.Enabled = false;

        // New deposits must be refused when OFF.
        var item2 = CreateItem(def, level: 1);
        await player.Inventory.AddItemAsync(14, item2).ConfigureAwait(false);
        var refusedDeposit = await EventInventoryStore.MoveFromMainBagAsync(player, mainBagSlot: 14).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(refusedDeposit.Succeeded, Is.False);
            Assert.That(refusedDeposit.Error, Is.EqualTo("disabled"));
        });

        // Withdrawing the already-stored item MUST still work even when OFF.
        var withdrawn = await EventInventoryStore.MoveToMainBagAsync(player, deposited.EntryId).ConfigureAwait(false);
        Assert.That(withdrawn.Succeeded, Is.True);
        Assert.That(player.Inventory.Items.Any(i => i.Serial == serial), Is.True);
        var remaining = await EventInventoryStore.ListAsync(
            player.GameContext.PersistenceContextProvider,
            player.GameContext.Configuration,
            accountId,
            player.SelectedCharacter!.Id).ConfigureAwait(false);
        Assert.That(remaining, Is.Empty);
    }

    private static Guid EnsurePersistentAccountId(Player player)
    {
        var account = player.PersistenceContext.CreateNew<Account>();
        player.Account = account;
        return account.GetId();
    }

    private static void EnablePlugin(Player player)
    {
        player.GameContext.FeaturePlugIns.AddPlugIn(
            new EventInventoryFeaturePlugIn
            {
                Configuration = new EventInventorySettings { Enabled = true, SeasonNineOnly = true },
            },
            true);
    }

    private static ItemDefinition RegisterSword(Player player)
    {
        var mockCfg = Mock.Get(player.GameContext.Configuration);
        if (player.GameContext.Configuration.ItemOptions is null)
        {
            mockCfg.Setup(c => c.ItemOptions).Returns(new List<ItemOptionDefinition>());
        }

        var def = player.PersistenceContext.CreateNew<ItemDefinition>();
        def.Name = "Event Blade";
        def.Group = 0;
        def.Number = 5;
        def.Width = 1;
        def.Height = 2;
        def.Durability = 30;
        def.IsActive = true;
        def.MaximumItemLevel = 15;
        player.GameContext.Configuration.Items.Add(def);
        return def;
    }

    private static Item CreateItem(ItemDefinition def, byte level)
    {
        var mock = new Mock<Item>();
        mock.SetupAllProperties();
        mock.Setup(i => i.ItemOptions).Returns(new List<ItemOptionLink>());
        mock.Setup(i => i.ItemSetGroups).Returns(new List<ItemOfItemSet>());
        mock.Object.Definition = def;
        mock.Object.Level = level;
        mock.Object.Durability = 20;
        return mock.Object;
    }
}

// <copyright file="StorageOverflowRecoveryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;
using Moq;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.PlugIns;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Services;

/// <summary>
/// Verifies non-destructive storage overflow handling across inventory, vault, and merchant NPCs
/// in all 4 realms (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).
/// </summary>
[TestFixture]
public class StorageOverflowRecoveryTests
{
    private static readonly string StateFile = System.IO.Path.Combine(AppContext.BaseDirectory, "save", HNMO.GameLogic.PlugIns.HnmoStateStore.StateFileName);

    private Func<string>? _previousRealmResolver;

    /// <summary>Resets static overflow stores before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousRealmResolver = StorageOverflowHandler.CurrentRealm;
        StorageOverflowNoticeStore.Clear();
        StorageOverflowRecoveryStore.ClearAll();
    }

    /// <summary>Restores static realm resolver and clears overflow stores after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        if (this._previousRealmResolver is not null)
        {
            StorageOverflowHandler.CurrentRealm = this._previousRealmResolver;
        }

        StorageOverflowNoticeStore.Clear();
        StorageOverflowRecoveryStore.ClearAll();
    }

    /// <summary>
    /// Verifies that inventory overflow on character entry moves unfitting items to <see cref="Account.Vault"/>,
    /// preserves all attributes/options/serials, does not duplicate on re-entry, and emits log + admin notice.
    /// </summary>
    /// <param name="realm">Target realm key.</param>
    /// <returns>The task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task InventoryOverflow_MovesToAccountVault_PreservesAttributesAndEntersWorldAsync(string realm)
    {
        StorageOverflowHandler.CurrentRealm = () => realm;

        var smallDef = CreateItemDef(group: 14, number: 13, width: 1, height: 1, name: "Jewel of Bless");
        var largeDef = CreateItemDef(group: 0, number: 20, width: 2, height: 2, name: "Resized Sword");
        var optionDef = new HNMO.Persistence.BasicModel.IncreasableItemOption { Number = 1 };
        var optionType = new HNMO.Persistence.BasicModel.ItemOptionType();
        optionDef.OptionType = optionType;

        var (context, logger) = CreateContextWithTestLogger(smallDef, largeDef, optionDef);
        var player = await CreateTestPlayerAsync(context, "acc_overflow").ConfigureAwait(false);
        var character = PlayerTestHelper.CreateCharacter(context);
        character.Name = "HeroOverflow";

        // Fill all 64 inventory slots (12..75) with 1x1 items.
        for (byte slot = InventoryConstants.EquippableSlotsCount; slot < InventoryConstants.FirstExtensionItemSlotIndex; slot++)
        {
            character.Inventory!.Items.Add(new HNMO.Persistence.BasicModel.Item
            {
                Definition = smallDef,
                ItemSlot = slot,
                Durability = 1,
                Serial = Guid.NewGuid(),
            });
        }

        // Add an extra 2x2 item at slot 12 (simulating an item whose size increased after patch).
        var expectedSerial = Guid.NewGuid();
        var overflowItem = new HNMO.Persistence.BasicModel.Item
        {
            Definition = largeDef,
            ItemSlot = InventoryConstants.EquippableSlotsCount,
            Level = 11,
            Durability = 42,
            HasSkill = true,
            SocketCount = 2,
            Serial = expectedSerial,
            PetExperience = 77,
            PentagramElement = 2,
            PentagramErrtels = "1=2=3:4",
        };
        overflowItem.ItemOptions.Add(new HNMO.Persistence.BasicModel.ItemOptionLink { ItemOption = optionDef, Level = 3, Index = 0 });
        character.Inventory!.Items.Add(overflowItem);

        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.SelectedCharacter, Is.SameAs(character), "Character entry must never be blocked.");
            Assert.That(character.Inventory.Items.Count, Is.EqualTo(64));
            Assert.That(player.Account!.Vault, Is.Not.Null);
            Assert.That(player.Account.Vault!.Items.Count, Is.EqualTo(1));
        });

        var movedItem = player.Account!.Vault!.Items.Single();
        Assert.Multiple(() =>
        {
            Assert.That(movedItem.Definition, Is.SameAs(largeDef));
            Assert.That(movedItem.Serial, Is.EqualTo(expectedSerial));
            Assert.That(movedItem.Level, Is.EqualTo(11));
            Assert.That(movedItem.Durability, Is.EqualTo(42));
            Assert.That(movedItem.HasSkill, Is.True);
            Assert.That(movedItem.SocketCount, Is.EqualTo(2));
            Assert.That(movedItem.PetExperience, Is.EqualTo(77));
            Assert.That(movedItem.PentagramElement, Is.EqualTo(2));
            Assert.That(movedItem.PentagramErrtels, Is.EqualTo("1=2=3:4"));
            Assert.That(movedItem.ItemOptions.Count, Is.EqualTo(1));
        });

        // Re-entering world must not duplicate or fail.
        await player.SetSelectedCharacterAsync(null).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);
        Assert.That(player.Account.Vault.Items.Count, Is.EqualTo(1));

        // Log + Admin notice verification.
        Assert.That(logger.WarningMessages.Any(m => m.Contains("AccountVault", StringComparison.Ordinal) && m.Contains("acc_overflow", StringComparison.Ordinal)), Is.True);
        var notices = StorageOverflowNoticeStore.GetCurrentNotices();
        Assert.That(notices.Count, Is.EqualTo(1));
        Assert.That(notices[0].Realm, Is.EqualTo(realm));
        Assert.That(notices[0].AccountLogin, Is.EqualTo("acc_overflow"));
        Assert.That(notices[0].CharacterName, Is.EqualTo("HeroOverflow"));
        Assert.That(notices[0].Destination, Is.EqualTo("AccountVault"));

        var problems = HostOverviewService.Problems(CreateOverview(notices), []);
        Assert.That(problems.Any(p => p.Link == "#host-storage-overflows" && p.TextEn.Contains("acc_overflow/HeroOverflow", StringComparison.Ordinal)), Is.True);
    }

    /// <summary>
    /// Verifies that when both Inventory and Vault are full, overflow items are moved to
    /// <see cref="StorageOverflowRecoveryStore"/> without data loss and restored when space frees up.
    /// </summary>
    /// <param name="realm">Target realm key.</param>
    /// <returns>The task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task InventoryOverflow_WhenVaultIsFull_MovesToRecoveryStore_AndRestoresWhenSpaceOpensAsync(string realm)
    {
        StorageOverflowHandler.CurrentRealm = () => realm;

        var smallDef = CreateItemDef(group: 14, number: 14, width: 1, height: 1, name: "Jewel of Soul");
        var largeDef = CreateItemDef(group: 0, number: 21, width: 2, height: 2, name: "Resized Axe");
        var (context, logger) = CreateContextWithTestLogger(smallDef, largeDef);
        var player = await CreateTestPlayerAsync(context, "acc_fullvault").ConfigureAwait(false);
        var character = PlayerTestHelper.CreateCharacter(context);
        character.Name = "FullVaultChar";
        player.Account!.Vault = player.PersistenceContext.CreateNew<ItemStorage>();

        // Fill vault (120 slots) completely.
        for (byte slot = 0; slot < InventoryConstants.WarehouseSize; slot++)
        {
            player.Account.Vault.Items.Add(new HNMO.Persistence.BasicModel.Item
            {
                Definition = smallDef,
                ItemSlot = slot,
                Durability = 1,
                Serial = Guid.NewGuid(),
            });
        }

        // Fill inventory (64 slots) completely.
        for (byte slot = InventoryConstants.EquippableSlotsCount; slot < InventoryConstants.FirstExtensionItemSlotIndex; slot++)
        {
            character.Inventory!.Items.Add(new HNMO.Persistence.BasicModel.Item
            {
                Definition = smallDef,
                ItemSlot = slot,
                Durability = 1,
                Serial = Guid.NewGuid(),
            });
        }

        var end = DateTime.UtcNow.AddDays(7);
        var expectedSerial = Guid.NewGuid();
        character.Inventory!.Items.Add(new HNMO.Persistence.BasicModel.Item
        {
            Definition = largeDef,
            ItemSlot = InventoryConstants.EquippableSlotsCount,
            Level = 13,
            Durability = 55,
            HasSkill = true,
            SocketCount = 3,
            Serial = expectedSerial,
            ExpiresAtUtc = end,
        });

        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.SelectedCharacter, Is.SameAs(character));
            Assert.That(character.Inventory.Items.Count, Is.EqualTo(64));
            Assert.That(player.Account.Vault.Items.Count, Is.EqualTo(InventoryConstants.WarehouseSize));
        });

        var recovered = StorageOverflowRecoveryStore.LoadOverflowItems(null, "acc_fullvault", "FullVaultChar", "Inventory");
        Assert.That(recovered.Count, Is.EqualTo(1));
        Assert.That(recovered[0].Serial, Is.EqualTo(expectedSerial));
        Assert.That(recovered[0].Level, Is.EqualTo(13));
        Assert.That(recovered[0].SocketCount, Is.EqualTo(3));
        Assert.That(recovered[0].ExpiresAtUtc, Is.EqualTo(end));

        // Re-entering while still full must not duplicate.
        await player.SetSelectedCharacterAsync(null).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);
        var afterRelog = StorageOverflowRecoveryStore.LoadOverflowItems(null, "acc_fullvault", "FullVaultChar", "Inventory");
        Assert.That(afterRelog.Count, Is.EqualTo(1));

        // Free space in inventory and re-enter: item is restored cleanly.
        character.Inventory.Items.Clear();
        await player.SetSelectedCharacterAsync(null).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(character.Inventory.Items.Count, Is.EqualTo(1));
            Assert.That(character.Inventory.Items.Single().Serial, Is.EqualTo(expectedSerial));
            Assert.That(character.Inventory.Items.Single().Level, Is.EqualTo(13));
            Assert.That(character.Inventory.Items.Single().ExpiresAtUtc, Is.EqualTo(end), "A time-limited item doesn't become a permanent one.");
            Assert.That(StorageOverflowRecoveryStore.LoadOverflowItems(null, "acc_fullvault", "FullVaultChar", "Inventory"), Is.Empty);
            Assert.That(StorageOverflowNoticeStore.GetCurrentNotices().Any(n => n.CharacterName == "FullVaultChar" && n.SourceStorage == "Inventory"), Is.False);
        });
    }

    /// <summary>
    /// Verifies that a time-limited item which ended while it waited for a free place is gone when the character enters the world.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ItemWhichEndedWhileItWaited_IsNotInTheInventoryAfterTheLoginAsync()
    {
        StorageOverflowHandler.CurrentRealm = () => "s6";
        var definition = CreateItemDef(group: 13, number: 80, width: 1, height: 1, name: "Pet for seven days");
        var (context, _) = CreateContextWithTestLogger(definition);
        var player = await CreatePersistedTestPlayerAsync(context, "acc_ended").ConfigureAwait(false);
        var character = CreatePersistedCharacter(context, player, "EndedChar");
        await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);
        StorageOverflowRecoveryStore.SaveOverflowItems(
            null,
            "acc_ended",
            "EndedChar",
            "Inventory",
            [
                new StorageOverflowItemSnapshot(
                    Guid.NewGuid(),
                    definition.Group,
                    definition.Number,
                    Level: 0,
                    Durability: 20,
                    HasSkill: false,
                    SocketCount: 0,
                    Serial: Guid.NewGuid(),
                    PetExperience: 0,
                    PentagramElement: 0,
                    PentagramErrtels: null,
                    StorePrice: null,
                    StorePriceCoinTypeValue: null,
                    StorePriceItemGroup: null,
                    StorePriceItemNumber: null,
                    Options: [],
                    ItemSetGroups: [],
                    SourceStorage: "Inventory",
                    OriginalSlot: 12,
                    MovedAtUtc: DateTime.UtcNow.AddDays(-2),
                    ExpiresAtUtc: DateTime.UtcNow.AddDays(-1)),
            ]);

        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.SelectedCharacter, Is.SameAs(character));
            Assert.That(character.Inventory!.Items, Is.Empty);
            Assert.That(StorageOverflowRecoveryStore.LoadOverflowItems(null, "acc_ended", "EndedChar", "Inventory"), Is.Empty);
        });
    }

    /// <summary>
    /// Verifies that opening an account vault with unfitting items never throws, moves overflow items
    /// to <see cref="StorageOverflowRecoveryStore"/>, preserves attributes/serials, and emits log + admin notice.
    /// </summary>
    /// <param name="realm">Target realm key.</param>
    /// <returns>The task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task VaultOverflow_OnOpen_MovesToRecoveryStoreWithoutBlockingAsync(string realm)
    {
        StorageOverflowHandler.CurrentRealm = () => realm;

        var smallDef = CreateItemDef(group: 14, number: 16, width: 1, height: 1, name: "Jewel of Life");
        var largeDef = CreateItemDef(group: 7, number: 10, width: 2, height: 2, name: "Resized Helm");
        var (context, logger) = CreateContextWithTestLogger(smallDef, largeDef);
        var player = await CreateTestPlayerAsync(context, "acc_vault").ConfigureAwait(false);
        var character = PlayerTestHelper.CreateCharacter(context);
        character.Name = "VaultChar";
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);

        player.Account!.Vault = player.PersistenceContext.CreateNew<ItemStorage>();
        for (byte slot = 0; slot < InventoryConstants.WarehouseSize; slot++)
        {
            player.Account.Vault.Items.Add(new HNMO.Persistence.BasicModel.Item
            {
                Definition = smallDef,
                ItemSlot = slot,
                Durability = 1,
                Serial = Guid.NewGuid(),
            });
        }

        var expectedSerial = Guid.NewGuid();
        player.Account.Vault.Items.Add(new HNMO.Persistence.BasicModel.Item
        {
            Definition = largeDef,
            ItemSlot = 0,
            Level = 9,
            Durability = 30,
            Serial = expectedSerial,
        });

        var vaultStorage = new Storage(InventoryConstants.WarehouseSize, player.Account.Vault, throwOnOverflow: false);
        await StorageOverflowHandler.HandleVaultOverflowAsync(player, vaultStorage).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(vaultStorage.Items.Count(), Is.EqualTo(InventoryConstants.WarehouseSize));
            Assert.That(player.Account.Vault.Items.Count, Is.EqualTo(InventoryConstants.WarehouseSize));
        });

        var saved = StorageOverflowRecoveryStore.LoadOverflowItems(null, "acc_vault", string.Empty, "Vault");
        Assert.That(saved.Count, Is.EqualTo(1));
        Assert.That(saved[0].Serial, Is.EqualTo(expectedSerial));
        Assert.That(saved[0].Level, Is.EqualTo(9));

        var notices = StorageOverflowNoticeStore.GetCurrentNotices();
        Assert.That(notices.Count, Is.EqualTo(1));
        Assert.That(notices[0].Realm, Is.EqualTo(realm));
        Assert.That(notices[0].SourceStorage, Is.EqualTo("Vault"));
        Assert.That(notices[0].Destination, Is.EqualTo("OverflowRecovery"));
        Assert.That(logger.WarningMessages.Any(m => m.Contains("Vault overflow", StringComparison.Ordinal)), Is.True);

        // Free space in vault and re-open: item is restored cleanly and notice is resolved.
        player.Account.Vault.Items.Clear();
        var reopenedVault = new Storage(InventoryConstants.WarehouseSize, player.Account.Vault, throwOnOverflow: false);
        await StorageOverflowHandler.HandleVaultOverflowAsync(player, reopenedVault).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Account.Vault.Items.Count, Is.EqualTo(1));
            Assert.That(player.Account.Vault.Items.Single().Serial, Is.EqualTo(expectedSerial));
            Assert.That(player.Account.Vault.Items.Single().Level, Is.EqualTo(9));
            Assert.That(StorageOverflowRecoveryStore.LoadOverflowItems(null, "acc_vault", string.Empty, "Vault"), Is.Empty);
            Assert.That(StorageOverflowNoticeStore.GetCurrentNotices(), Is.Empty);
        });
    }

    /// <summary>
    /// Verifies that when <see cref="Player.SavesDisabled"/> is set during recovery restore,
    /// recovery snapshots are preserved (zero item loss) and inventory remains unmodified.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SavesDisabled_OnRestore_DoesNotLoseRecoveryItemsAsync()
    {
        StorageOverflowHandler.CurrentRealm = () => "s6";
        var largeDef = CreateItemDef(group: 0, number: 25, width: 2, height: 2, name: "Saved Sword");
        var (context, _) = CreateContextWithTestLogger(largeDef);
        var player = await CreateTestPlayerAsync(context, "acc_nosave_restore").ConfigureAwait(false);
        var character = PlayerTestHelper.CreateCharacter(context);
        character.Name = "NoSaveRestoreChar";
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);

        var expectedSerial = Guid.NewGuid();
        StorageOverflowRecoveryStore.SaveOverflowItems(
            null,
            "acc_nosave_restore",
            "NoSaveRestoreChar",
            "Inventory",
            [
                new StorageOverflowItemSnapshot(
                    Guid.NewGuid(),
                    largeDef.Group,
                    largeDef.Number,
                    Level: 7,
                    Durability: 20,
                    HasSkill: false,
                    SocketCount: 0,
                    Serial: expectedSerial,
                    PetExperience: 0,
                    PentagramElement: 0,
                    PentagramErrtels: null,
                    StorePrice: null,
                    StorePriceCoinTypeValue: null,
                    StorePriceItemGroup: null,
                    StorePriceItemNumber: null,
                    Options: [],
                    ItemSetGroups: [],
                    SourceStorage: "Inventory",
                    OriginalSlot: 12,
                    MovedAtUtc: DateTime.UtcNow),
            ]);

        player.DisableSaves();
        await StorageOverflowHandler.HandleCharacterStorageOverflowAsync(player, player.Inventory!, player.ShopStorage!).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(character.Inventory!.Items, Is.Empty);
            var remaining = StorageOverflowRecoveryStore.LoadOverflowItems(null, "acc_nosave_restore", "NoSaveRestoreChar", "Inventory");
            Assert.That(remaining.Count, Is.EqualTo(1));
            Assert.That(remaining[0].Serial, Is.EqualTo(expectedSerial));
        });
    }

    /// <summary>
    /// Verifies that when <see cref="Player.SavesDisabled"/> is set during overflow handling,
    /// recovery store writes are rolled back so items are never duplicated.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SavesDisabled_OnOverflowMove_RollsBackRecoveryStoreToPreventDuplicationAsync()
    {
        StorageOverflowHandler.CurrentRealm = () => "s9";
        var smallDef = CreateItemDef(group: 14, number: 15, width: 1, height: 1, name: "Jewel of Chaos");
        var largeDef = CreateItemDef(group: 0, number: 26, width: 2, height: 2, name: "NoSave Axe");
        var (context, _) = CreateContextWithTestLogger(smallDef, largeDef);
        var player = await CreateTestPlayerAsync(context, "acc_nosave_move").ConfigureAwait(false);
        var character = PlayerTestHelper.CreateCharacter(context);
        character.Name = "NoSaveMoveChar";
        player.Account!.Vault = player.PersistenceContext.CreateNew<ItemStorage>();

        for (byte slot = 0; slot < InventoryConstants.WarehouseSize; slot++)
        {
            player.Account.Vault.Items.Add(new HNMO.Persistence.BasicModel.Item
            {
                Definition = smallDef,
                ItemSlot = slot,
                Durability = 1,
                Serial = Guid.NewGuid(),
            });
        }

        for (byte slot = InventoryConstants.EquippableSlotsCount; slot < InventoryConstants.FirstExtensionItemSlotIndex; slot++)
        {
            character.Inventory!.Items.Add(new HNMO.Persistence.BasicModel.Item
            {
                Definition = smallDef,
                ItemSlot = slot,
                Durability = 1,
                Serial = Guid.NewGuid(),
            });
        }

        character.Inventory!.Items.Add(new HNMO.Persistence.BasicModel.Item
        {
            Definition = largeDef,
            ItemSlot = InventoryConstants.EquippableSlotsCount,
            Level = 5,
            Durability = 10,
            Serial = Guid.NewGuid(),
        });

        player.DisableSaves();
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.SelectedCharacter, Is.SameAs(character));
            Assert.That(StorageOverflowRecoveryStore.LoadOverflowItems(null, "acc_nosave_move", "NoSaveMoveChar", "Inventory"), Is.Empty);
            Assert.That(StorageOverflowNoticeStore.GetCurrentNotices(), Is.Empty);
        });
    }

    /// <summary>
    /// Verifies across all 4 realms that when saving fails during an Inventory-to-Vault overflow move,
    /// the item is restored back into <see cref="Character.Inventory"/> with its original slot so a later save preserves it.
    /// </summary>
    /// <param name="realm">Target realm key.</param>
    /// <returns>The task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task SavesDisabled_InventoryOverflowToVault_RestoresInMemoryAndSurvivesLaterSaveAcrossRealmsAsync(string realm)
    {
        StorageOverflowHandler.CurrentRealm = () => realm;
        var smallDef = CreateItemDef(group: 14, number: 13, width: 1, height: 1, name: "Jewel of Bless");
        var largeDef = CreateItemDef(group: 0, number: 27, width: 2, height: 2, name: "Resized Blade");
        var (context, _) = CreateContextWithTestLogger(smallDef, largeDef);
        var player = await CreatePersistedTestPlayerAsync(context, $"acc_inv_vault_{realm}").ConfigureAwait(false);
        var character = CreatePersistedCharacter(context, player, $"CharInvVault_{realm}");

        for (byte slot = InventoryConstants.EquippableSlotsCount; slot < InventoryConstants.FirstExtensionItemSlotIndex; slot++)
        {
            var smallItem = player.PersistenceContext.CreateNew<Item>();
            smallItem.Definition = smallDef;
            smallItem.ItemSlot = slot;
            smallItem.Durability = 1;
            smallItem.Serial = Guid.NewGuid();
            character.Inventory!.Items.Add(smallItem);
        }

        var expectedSerial = Guid.NewGuid();
        var overflowItem = player.PersistenceContext.CreateNew<Item>();
        overflowItem.Definition = largeDef;
        overflowItem.ItemSlot = InventoryConstants.EquippableSlotsCount;
        overflowItem.Level = 9;
        overflowItem.Durability = 33;
        overflowItem.Serial = expectedSerial;
        character.Inventory!.Items.Add(overflowItem);
        await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);

        player.DisableSaves();
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.SelectedCharacter, Is.SameAs(character), "Entry must still never be blocked.");
            Assert.That(character.Inventory.Items.Count, Is.EqualTo(65));
            Assert.That(overflowItem.ItemSlot, Is.EqualTo(InventoryConstants.EquippableSlotsCount));
            Assert.That(player.Account!.Vault?.Items ?? [], Is.Empty);
            Assert.That(StorageOverflowNoticeStore.GetCurrentNotices(), Is.Empty);
        });

        // A later save on a fresh persistence context must still have the item in Inventory.
        using var verifyContext = context.PersistenceContextProvider.CreateNewPlayerContext(context.Configuration);
        var reloadedAccount = await verifyContext.GetAccountByLoginNameAsync($"acc_inv_vault_{realm}").ConfigureAwait(false);
        var reloadedChar = reloadedAccount!.Characters.Single(c => c.Name == $"CharInvVault_{realm}");
        Assert.That(reloadedChar.Inventory!.Items.Any(i => i.Serial == expectedSerial && i.ItemSlot == InventoryConstants.EquippableSlotsCount), Is.True);
    }

    /// <summary>
    /// Verifies across all 4 realms that when saving fails during an Inventory-to-Recovery overflow move,
    /// the item is restored back into <see cref="Character.Inventory"/> with its original slot so a later save preserves it.
    /// </summary>
    /// <param name="realm">Target realm key.</param>
    /// <returns>The task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task SavesDisabled_InventoryOverflowToRecovery_RestoresInMemoryAndSurvivesLaterSaveAcrossRealmsAsync(string realm)
    {
        StorageOverflowHandler.CurrentRealm = () => realm;
        var smallDef = CreateItemDef(group: 14, number: 14, width: 1, height: 1, name: "Jewel of Soul");
        var largeDef = CreateItemDef(group: 0, number: 28, width: 2, height: 2, name: "Resized Staff");
        var (context, _) = CreateContextWithTestLogger(smallDef, largeDef);
        var player = await CreatePersistedTestPlayerAsync(context, $"acc_inv_rec_{realm}").ConfigureAwait(false);
        var character = CreatePersistedCharacter(context, player, $"CharInvRec_{realm}");
        player.Account!.Vault = player.PersistenceContext.CreateNew<ItemStorage>();

        for (byte slot = 0; slot < InventoryConstants.WarehouseSize; slot++)
        {
            var vaultItem = player.PersistenceContext.CreateNew<Item>();
            vaultItem.Definition = smallDef;
            vaultItem.ItemSlot = slot;
            vaultItem.Durability = 1;
            vaultItem.Serial = Guid.NewGuid();
            player.Account.Vault.Items.Add(vaultItem);
        }

        for (byte slot = InventoryConstants.EquippableSlotsCount; slot < InventoryConstants.FirstExtensionItemSlotIndex; slot++)
        {
            var invItem = player.PersistenceContext.CreateNew<Item>();
            invItem.Definition = smallDef;
            invItem.ItemSlot = slot;
            invItem.Durability = 1;
            invItem.Serial = Guid.NewGuid();
            character.Inventory!.Items.Add(invItem);
        }

        var expectedSerial = Guid.NewGuid();
        var overflowItem = player.PersistenceContext.CreateNew<Item>();
        overflowItem.Definition = largeDef;
        overflowItem.ItemSlot = InventoryConstants.EquippableSlotsCount;
        overflowItem.Level = 11;
        overflowItem.Durability = 40;
        overflowItem.Serial = expectedSerial;
        character.Inventory!.Items.Add(overflowItem);
        await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);

        player.DisableSaves();
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.SelectedCharacter, Is.SameAs(character), "Entry must still never be blocked.");
            Assert.That(character.Inventory.Items.Count, Is.EqualTo(65));
            Assert.That(overflowItem.ItemSlot, Is.EqualTo(InventoryConstants.EquippableSlotsCount));
            Assert.That(StorageOverflowRecoveryStore.LoadOverflowItems(null, $"acc_inv_rec_{realm}", $"CharInvRec_{realm}", "Inventory"), Is.Empty);
            Assert.That(StorageOverflowNoticeStore.GetCurrentNotices(), Is.Empty);
        });

        using var verifyContext = context.PersistenceContextProvider.CreateNewPlayerContext(context.Configuration);
        var reloadedAccount = await verifyContext.GetAccountByLoginNameAsync($"acc_inv_rec_{realm}").ConfigureAwait(false);
        var reloadedChar = reloadedAccount!.Characters.Single(c => c.Name == $"CharInvRec_{realm}");
        Assert.That(reloadedChar.Inventory!.Items.Any(i => i.Serial == expectedSerial && i.ItemSlot == InventoryConstants.EquippableSlotsCount), Is.True);
    }

    /// <summary>
    /// Verifies across all 4 realms that when saving fails during a Vault overflow move,
    /// the item is restored back into <see cref="Account.Vault"/> with its original slot so a later save preserves it.
    /// </summary>
    /// <param name="realm">Target realm key.</param>
    /// <returns>The task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task SavesDisabled_VaultOverflow_RestoresInMemoryAndSurvivesLaterSaveAcrossRealmsAsync(string realm)
    {
        StorageOverflowHandler.CurrentRealm = () => realm;
        var smallDef = CreateItemDef(group: 14, number: 16, width: 1, height: 1, name: "Jewel of Life");
        var largeDef = CreateItemDef(group: 7, number: 12, width: 2, height: 2, name: "Resized Armor");
        var (context, _) = CreateContextWithTestLogger(smallDef, largeDef);
        var player = await CreatePersistedTestPlayerAsync(context, $"acc_vault_nosave_{realm}").ConfigureAwait(false);
        var character = CreatePersistedCharacter(context, player, $"CharVaultNoSave_{realm}");
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);

        player.Account!.Vault = player.PersistenceContext.CreateNew<ItemStorage>();
        for (byte slot = 0; slot < InventoryConstants.WarehouseSize; slot++)
        {
            var vaultItem = player.PersistenceContext.CreateNew<Item>();
            vaultItem.Definition = smallDef;
            vaultItem.ItemSlot = slot;
            vaultItem.Durability = 1;
            vaultItem.Serial = Guid.NewGuid();
            player.Account.Vault.Items.Add(vaultItem);
        }

        var expectedSerial = Guid.NewGuid();
        var overflowItem = player.PersistenceContext.CreateNew<Item>();
        overflowItem.Definition = largeDef;
        overflowItem.ItemSlot = 0;
        overflowItem.Level = 12;
        overflowItem.Durability = 50;
        overflowItem.Serial = expectedSerial;
        player.Account.Vault.Items.Add(overflowItem);
        await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);

        player.DisableSaves();
        var vaultStorage = new Storage(InventoryConstants.WarehouseSize, player.Account.Vault, throwOnOverflow: false);
        await StorageOverflowHandler.HandleVaultOverflowAsync(player, vaultStorage).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(vaultStorage.Items.Count(), Is.EqualTo(InventoryConstants.WarehouseSize));
            Assert.That(player.Account.Vault.Items.Count, Is.EqualTo(InventoryConstants.WarehouseSize + 1));
            Assert.That(overflowItem.ItemSlot, Is.EqualTo(0));
            Assert.That(StorageOverflowRecoveryStore.LoadOverflowItems(null, $"acc_vault_nosave_{realm}", string.Empty, "Vault"), Is.Empty);
            Assert.That(StorageOverflowNoticeStore.GetCurrentNotices(), Is.Empty);
        });

        using var verifyContext = context.PersistenceContextProvider.CreateNewPlayerContext(context.Configuration);
        var reloadedAccount = await verifyContext.GetAccountByLoginNameAsync($"acc_vault_nosave_{realm}").ConfigureAwait(false);
        Assert.That(reloadedAccount!.Vault!.Items.Any(i => i.Serial == expectedSerial && i.ItemSlot == 0), Is.True);
    }

    /// <summary>
    /// Verifies that when saving fails after a PersonalShop overflow item was relocated into Inventory,
    /// the item is removed from the inventory grid and restored to its original shop slot.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SavesDisabled_PersonalShopOverflowRelocatedToInventory_ClearsInventoryGridAndRestoresSlotAsync()
    {
        StorageOverflowHandler.CurrentRealm = () => "s6";
        var smallDef = CreateItemDef(group: 14, number: 13, width: 1, height: 1, name: "Jewel of Bless");
        var largeDef = CreateItemDef(group: 0, number: 29, width: 2, height: 2, name: "Shop Sword");
        var (context, _) = CreateContextWithTestLogger(smallDef, largeDef);
        var player = await CreatePersistedTestPlayerAsync(context, "acc_shop_nosave").ConfigureAwait(false);
        var character = CreatePersistedCharacter(context, player, "ShopNoSaveChar");

        var firstShopSlot = InventoryConstants.FirstStoreItemSlotIndex;
        for (byte offset = 0; offset < InventoryConstants.StoreSize; offset++)
        {
            var blockerItem = player.PersistenceContext.CreateNew<Item>();
            blockerItem.Definition = smallDef;
            blockerItem.ItemSlot = (byte)(firstShopSlot + offset);
            blockerItem.Durability = 1;
            blockerItem.Serial = Guid.NewGuid();
            character.Inventory!.Items.Add(blockerItem);
        }

        var shopOverflowItem = player.PersistenceContext.CreateNew<Item>();
        shopOverflowItem.Definition = largeDef;
        shopOverflowItem.ItemSlot = firstShopSlot;
        shopOverflowItem.Durability = 20;
        shopOverflowItem.Serial = Guid.NewGuid();
        character.Inventory!.Items.Add(shopOverflowItem);
        await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);

        player.DisableSaves();
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.SelectedCharacter, Is.SameAs(character));
            Assert.That(shopOverflowItem.ItemSlot, Is.EqualTo(firstShopSlot), "Original personal shop slot must be restored.");
            Assert.That(player.Inventory!.Items.Any(i => ReferenceEquals(i, shopOverflowItem)), Is.False, "Inventory grid must not retain the rolled-back shop item.");
            Assert.That(character.Inventory.Items.Any(i => ReferenceEquals(i, shopOverflowItem)), Is.True);
        });
    }

    /// <summary>
    /// Verifies that recovery restore is idempotent: if an item with the same <c>ItemId</c> or non-empty <c>Serial</c>
    /// already exists in Inventory or Vault, the snapshot is skipped and pruned without duplication.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task IdempotentRestore_SkipsAndPrunesSnapshot_WhenItemWithSameIdOrSerialAlreadyExistsAsync()
    {
        StorageOverflowHandler.CurrentRealm = () => "s9";
        var largeDef = CreateItemDef(group: 0, number: 30, width: 2, height: 2, name: "Crash-Safe Sword");
        var (context, _) = CreateContextWithTestLogger(largeDef);
        var player = await CreatePersistedTestPlayerAsync(context, "acc_idempotent").ConfigureAwait(false);
        var character = CreatePersistedCharacter(context, player, "IdempotentChar");

        var existingSerial = Guid.NewGuid();
        var existingItem = player.PersistenceContext.CreateNew<Item>();
        existingItem.Definition = largeDef;
        existingItem.ItemSlot = InventoryConstants.EquippableSlotsCount;
        existingItem.Durability = 35;
        existingItem.Serial = existingSerial;
        character.Inventory!.Items.Add(existingItem);
        await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);

        StorageOverflowRecoveryStore.SaveOverflowItems(
            null,
            "acc_idempotent",
            "IdempotentChar",
            "Inventory",
            [
                new StorageOverflowItemSnapshot(
                    Guid.NewGuid(),
                    largeDef.Group,
                    largeDef.Number,
                    Level: 9,
                    Durability: 35,
                    HasSkill: false,
                    SocketCount: 0,
                    Serial: existingSerial,
                    PetExperience: 0,
                    PentagramElement: 0,
                    PentagramErrtels: null,
                    StorePrice: null,
                    StorePriceCoinTypeValue: null,
                    StorePriceItemGroup: null,
                    StorePriceItemNumber: null,
                    Options: [],
                    ItemSetGroups: [],
                    SourceStorage: "Inventory",
                    OriginalSlot: 12,
                    MovedAtUtc: DateTime.UtcNow),
            ]);

        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(character.Inventory.Items.Count, Is.EqualTo(1), "Duplicate item must not be materialized.");
            Assert.That(StorageOverflowRecoveryStore.LoadOverflowItems(null, "acc_idempotent", "IdempotentChar", "Inventory"), Is.Empty, "Stale duplicate snapshot must be pruned.");
        });
    }

    /// <summary>
    /// Verifies that persistence exceptions from <see cref="IHnmoPlayerStateRowBackend"/> never block
    /// character entry or vault open, and keep in-memory storage items intact.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ThrowingBackend_NeverBlocksCharacterEntryOrVaultOpen_AndPreservesInMemoryItemsAsync()
    {
        StorageOverflowHandler.CurrentRealm = () => "classic";
        var smallDef = CreateItemDef(group: 14, number: 13, width: 1, height: 1, name: "Jewel of Bless");
        var largeDef = CreateItemDef(group: 0, number: 31, width: 2, height: 2, name: "Fault-Tolerant Sword");
        var (context, logger) = CreateContextWithTestLogger(smallDef, largeDef);
        var player = await CreatePersistedTestPlayerAsync(context, "acc_throwing").ConfigureAwait(false);
        var character = CreatePersistedCharacter(context, player, "ThrowingChar");
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);

        player.Account!.Vault = player.PersistenceContext.CreateNew<ItemStorage>();
        for (byte slot = 0; slot < InventoryConstants.WarehouseSize; slot++)
        {
            var vaultItem = player.PersistenceContext.CreateNew<Item>();
            vaultItem.Definition = smallDef;
            vaultItem.ItemSlot = slot;
            vaultItem.Durability = 1;
            vaultItem.Serial = Guid.NewGuid();
            player.Account.Vault.Items.Add(vaultItem);
        }

        for (byte slot = InventoryConstants.EquippableSlotsCount; slot < InventoryConstants.FirstExtensionItemSlotIndex; slot++)
        {
            var invItem = player.PersistenceContext.CreateNew<Item>();
            invItem.Definition = smallDef;
            invItem.ItemSlot = slot;
            invItem.Durability = 1;
            invItem.Serial = Guid.NewGuid();
            character.Inventory!.Items.Add(invItem);
        }

        var invOverflow = player.PersistenceContext.CreateNew<Item>();
        invOverflow.Definition = largeDef;
        invOverflow.ItemSlot = InventoryConstants.EquippableSlotsCount;
        invOverflow.Serial = Guid.NewGuid();
        character.Inventory!.Items.Add(invOverflow);

        var vaultOverflow = player.PersistenceContext.CreateNew<Item>();
        vaultOverflow.Definition = largeDef;
        vaultOverflow.ItemSlot = 0;
        vaultOverflow.Serial = Guid.NewGuid();
        player.Account.Vault.Items.Add(vaultOverflow);

        var throwingBackend = new ThrowingRowBackend();
        await StorageOverflowHandler.HandleCharacterStorageOverflowAsync(player, player.Inventory!, player.ShopStorage!, throwingBackend).ConfigureAwait(false);
        var vaultStorage = new Storage(InventoryConstants.WarehouseSize, player.Account.Vault, throwOnOverflow: false);
        await StorageOverflowHandler.HandleVaultOverflowAsync(player, vaultStorage, throwingBackend).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(character.Inventory.Items.Count, Is.EqualTo(65), "In-memory inventory items must be restored when backend throws.");
            Assert.That(player.Account.Vault.Items.Count, Is.EqualTo(InventoryConstants.WarehouseSize + 1), "In-memory vault items must be restored when backend throws.");
            Assert.That(logger.WarningMessages.Count, Is.GreaterThanOrEqualTo(2));
        });
    }

    /// <summary>
    /// Verifies that <see cref="StorageOverflowNoticeStore"/> persists notices to its configured
    /// <see cref="IHnmoPlayerStateRowBackend"/> and reloads them across restarts.
    /// </summary>
    [Test]
    public void PersistentNoticeStore_SurvivesMemoryClearAndReloadsFromBackend()
    {
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        StorageOverflowNoticeStore.ConfigurePersistentBackend(backend);
        try
        {
            var notice = new StorageOverflowNotice(
                Guid.NewGuid(),
                DateTime.UtcNow,
                "s6",
                "acc_persist",
                "CharPersist",
                "Inventory",
                "AccountVault",
                1,
                "Sword(Slot:12,+9)",
                RequiresManualRecovery: false);

            StorageOverflowNoticeStore.Record(notice);

            // Simulate process restart by reconfiguring backend and reading into a fresh in-memory cache.
            StorageOverflowNoticeStore.ConfigurePersistentBackend(null);
            StorageOverflowNoticeStore.Clear();
            StorageOverflowNoticeStore.ConfigurePersistentBackend(backend);

            var reloaded = StorageOverflowNoticeStore.GetCurrentNotices();
            Assert.That(reloaded.Count, Is.EqualTo(1));
            Assert.That(reloaded[0].AccountLogin, Is.EqualTo("acc_persist"));
            Assert.That(reloaded[0].CharacterName, Is.EqualTo("CharPersist"));
        }
        finally
        {
            StorageOverflowNoticeStore.ConfigurePersistentBackend(null);
        }
    }

    /// <summary>
    /// Verifies that when a corrupt JSON recovery row cannot be quarantined, the next save does not overwrite the damaged row.
    /// </summary>
    [Test]
    public void CorruptJsonRecoveryRow_WhenQuarantineWriteFails_NextSaveDoesNotOverwriteDamagedData()
    {
        var inner = new InMemoryHnmoPlayerStateRowBackend();
        var scopeId = StorageOverflowRecoveryStore.BuildScopeKey("acc_corrupt_fail", "CorruptChar", "Inventory");
        inner.UpsertBatch(
            [new HnmoFeatureRow(StorageOverflowRecoveryStore.FeatureKey, scopeId, "{not-valid-json", DateTime.UtcNow)],
            []);
        var backend = new QuarantineWriteFailingRowBackend(inner);

        var newSnapshot = new StorageOverflowItemSnapshot(
            Guid.NewGuid(),
            Group: 14,
            Number: 13,
            Level: 0,
            Durability: 1,
            HasSkill: false,
            SocketCount: 0,
            Serial: Guid.NewGuid(),
            PetExperience: 0,
            PentagramElement: 0,
            PentagramErrtels: null,
            StorePrice: null,
            StorePriceCoinTypeValue: null,
            StorePriceItemGroup: null,
            StorePriceItemNumber: null,
            Options: [],
            ItemSetGroups: [],
            SourceStorage: "Inventory",
            OriginalSlot: 12,
            MovedAtUtc: DateTime.UtcNow);

        Assert.Throws<InvalidOperationException>(() =>
            StorageOverflowRecoveryStore.SaveOverflowItems(backend, "acc_corrupt_fail", "CorruptChar", "Inventory", [newSnapshot]));

        var storedRows = inner.LoadAll(StorageOverflowRecoveryStore.FeatureKey);
        Assert.Multiple(() =>
        {
            Assert.That(storedRows.Count, Is.EqualTo(1));
            Assert.That(storedRows[0].ScopeId, Is.EqualTo(scopeId));
            Assert.That(storedRows[0].PayloadJson, Is.EqualTo("{not-valid-json"));
            Assert.That(inner.LoadAll(StorageOverflowRecoveryStore.CorruptFeatureKey), Is.Empty);
            Assert.That(StorageOverflowRecoveryStore.QuarantinedPayloads.Values, Does.Not.Contain("{not-valid-json"));
        });
    }

    /// <summary>
    /// Verifies that if the second database read fails while building the transactional recovery removal for inventory,
    /// already-restored inventory items are rolled back instead of remaining duplicated in memory.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RestoreInventoryFromRecovery_SecondDatabaseReadFails_RollsBackRestoredItemsAsync()
    {
        StorageOverflowHandler.CurrentRealm = () => "s9";
        var itemDef = CreateItemDef(group: 0, number: 32, width: 2, height: 2, name: "Rollback Sword");
        var provider = new TransactionalInMemoryPersistenceContextProvider(new InMemoryPersistenceContextProvider());
        var (context, logger) = CreateContextWithProviderAndLogger(provider, itemDef);
        var player = await CreatePersistedTestPlayerAsync(context, "acc_inv_second_read").ConfigureAwait(false);
        var character = CreatePersistedCharacter(context, player, "InvRollbackChar");

        var snapshotId = Guid.NewGuid();
        var itemSerial = Guid.NewGuid();
        var innerBackend = new InMemoryHnmoPlayerStateRowBackend();
        StorageOverflowRecoveryStore.SaveOverflowItems(
            innerBackend,
            "acc_inv_second_read",
            "InvRollbackChar",
            "Inventory",
            [
                new StorageOverflowItemSnapshot(
                    snapshotId,
                    itemDef.Group,
                    itemDef.Number,
                    Level: 5,
                    Durability: 20,
                    HasSkill: false,
                    SocketCount: 0,
                    Serial: itemSerial,
                    PetExperience: 0,
                    PentagramElement: 0,
                    PentagramErrtels: null,
                    StorePrice: null,
                    StorePriceCoinTypeValue: null,
                    StorePriceItemGroup: null,
                    StorePriceItemNumber: null,
                    Options: [],
                    ItemSetGroups: [],
                    SourceStorage: "Inventory",
                    OriginalSlot: 12,
                    MovedAtUtc: DateTime.UtcNow),
            ]);

        var failingBackend = new SecondReadFailingRowBackend(
            innerBackend,
            StorageOverflowRecoveryStore.FeatureKey,
            onSecondRead: () => character.Inventory!.Items.Count);
        UseAsDatabase(failingBackend);
        try
        {
            await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(failingBackend.LoadCount, Is.GreaterThanOrEqualTo(2), "Expected both initial load and BuildRemoveMutation read.");
                Assert.That(failingBackend.ObservedCountAtSecondRead, Is.EqualTo(1), "Item must be restored into inventory before the second database read.");
                Assert.That(character.Inventory!.Items, Is.Empty, "Restored inventory item must be rolled back when the second database read fails.");
                Assert.That(player.Inventory!.Items, Is.Empty, "Player inventory storage must not retain rolled-back items.");
                Assert.That(logger.WarningMessages, Has.Some.Contains("Failed to build or commit transactional"));
            });
        }
        finally
        {
            HnmoPlayerStateRowStoreRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// Verifies that if the second database read fails while building the transactional recovery removal for vault,
    /// already-restored vault items are rolled back instead of remaining duplicated in memory.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RestoreVaultFromRecovery_SecondDatabaseReadFails_RollsBackRestoredItemsAsync()
    {
        StorageOverflowHandler.CurrentRealm = () => "s9";
        var itemDef = CreateItemDef(group: 0, number: 33, width: 2, height: 2, name: "Vault Rollback Sword");
        var provider = new TransactionalInMemoryPersistenceContextProvider(new InMemoryPersistenceContextProvider());
        var (context, logger) = CreateContextWithProviderAndLogger(provider, itemDef);
        var player = await CreatePersistedTestPlayerAsync(context, "acc_vault_second_read").ConfigureAwait(false);
        var character = CreatePersistedCharacter(context, player, "VaultRollbackChar");
        player.Account!.Vault = player.PersistenceContext.CreateNew<ItemStorage>();
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);

        var innerBackend = new InMemoryHnmoPlayerStateRowBackend();
        StorageOverflowRecoveryStore.SaveOverflowItems(
            innerBackend,
            "acc_vault_second_read",
            string.Empty,
            "Vault",
            [
                new StorageOverflowItemSnapshot(
                    Guid.NewGuid(),
                    itemDef.Group,
                    itemDef.Number,
                    Level: 7,
                    Durability: 25,
                    HasSkill: false,
                    SocketCount: 0,
                    Serial: Guid.NewGuid(),
                    PetExperience: 0,
                    PentagramElement: 0,
                    PentagramErrtels: null,
                    StorePrice: null,
                    StorePriceCoinTypeValue: null,
                    StorePriceItemGroup: null,
                    StorePriceItemNumber: null,
                    Options: [],
                    ItemSetGroups: [],
                    SourceStorage: "Vault",
                    OriginalSlot: 0,
                    MovedAtUtc: DateTime.UtcNow),
            ]);

        var vaultStorage = new Storage(InventoryConstants.WarehouseSize, player.Account.Vault, throwOnOverflow: false);
        var failingBackend = new SecondReadFailingRowBackend(
            innerBackend,
            StorageOverflowRecoveryStore.FeatureKey,
            onSecondRead: () => player.Account.Vault.Items.Count);
        UseAsDatabase(failingBackend);
        try
        {
            await StorageOverflowHandler.HandleVaultOverflowAsync(player, vaultStorage).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(failingBackend.LoadCount, Is.GreaterThanOrEqualTo(2), "Expected both initial load and BuildRemoveMutation read.");
                Assert.That(failingBackend.ObservedCountAtSecondRead, Is.EqualTo(1), "Item must be restored into vault before the second database read.");
                Assert.That(player.Account.Vault.Items, Is.Empty, "Restored vault item must be rolled back when the second database read fails.");
                Assert.That(vaultStorage.Items, Is.Empty, "Vault storage must not retain rolled-back items.");
                Assert.That(logger.WarningMessages, Has.Some.Contains("Failed to build or commit transactional"));
            });
        }
        finally
        {
            HnmoPlayerStateRowStoreRegistry.ResetForTests();
        }
    }

    /// <summary>
    /// Verifies that a corrupt JSON recovery row is quarantined instead of being silently overwritten.
    /// </summary>
    [Test]
    public void CorruptJsonRecoveryRow_IsQuarantinedInsteadOfOverwritten()
    {
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        var scopeId = StorageOverflowRecoveryStore.BuildScopeKey("acc_corrupt", "CorruptChar", "Inventory");
        backend.UpsertBatch(
            [new HnmoFeatureRow(StorageOverflowRecoveryStore.FeatureKey, scopeId, "{not-valid-json", DateTime.UtcNow)],
            []);

        var loaded = StorageOverflowRecoveryStore.LoadOverflowItems(backend, "acc_corrupt", "CorruptChar", "Inventory");
        Assert.Multiple(() =>
        {
            Assert.That(loaded, Is.Empty);
            Assert.That(backend.LoadAll(StorageOverflowRecoveryStore.CorruptFeatureKey).Count, Is.EqualTo(1));
            Assert.That(backend.LoadAll(StorageOverflowRecoveryStore.CorruptFeatureKey)[0].PayloadJson, Is.EqualTo("{not-valid-json"));
            Assert.That(StorageOverflowRecoveryStore.QuarantinedPayloads.Values, Does.Contain("{not-valid-json"));
        });
    }

    /// <summary>
    /// Verifies that a merchant NPC whose <see cref="MonsterDefinition.MerchantStore"/> contains
    /// items that no longer fit into the NPC grid does not throw on load and emits an admin notice.
    /// </summary>
    /// <param name="realm">Target realm key.</param>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public void MerchantNpcOverflow_DoesNotBreakMapLoad_AndEmitsAdminNotice(string realm)
    {
        StorageOverflowHandler.CurrentRealm = () => realm;

        var smallDef = CreateItemDef(group: 14, number: 1, width: 1, height: 1, name: "Apple");
        var largeDef = CreateItemDef(group: 2, number: 5, width: 2, height: 2, name: "Resized Mace");
        var store = new HNMO.Persistence.BasicModel.ItemStorage();
        var warehouseSize = InventoryConstants.RowSize * InventoryConstants.WarehouseRows;
        for (byte slot = 0; slot < warehouseSize; slot++)
        {
            store.Items.Add(new HNMO.Persistence.BasicModel.Item { Definition = smallDef, ItemSlot = slot, Durability = 1 });
        }

        store.Items.Add(new HNMO.Persistence.BasicModel.Item { Definition = largeDef, ItemSlot = 0, Level = 3, Durability = 10 });

        var monsterDef = new MonsterDefinition
        {
            Number = 250,
            Designation = "Wandering Merchant",
            MerchantStore = store,
        };
        var mapDef = new HNMO.Persistence.BasicModel.GameMapDefinition
        {
            Number = 0,
            Name = "Lorencia",
            TerrainData = new byte[ushort.MaxValue + 3],
        };
        var gameMap = new GameMap(mapDef, TimeSpan.FromMinutes(1), 8);
        var spawnArea = new MonsterSpawnArea { MonsterDefinition = monsterDef };

        var merchant = new MerchantNpc(spawnArea, monsterDef, gameMap);

        Assert.Multiple(() =>
        {
            Assert.That(merchant.MerchantStorage.Items.Count(), Is.EqualTo(warehouseSize));
            Assert.That(merchant.MerchantStorage.OverflowItems.Count, Is.EqualTo(1));
        });

        var notices = StorageOverflowNoticeStore.GetCurrentNotices();
        Assert.That(notices.Count, Is.EqualTo(1));
        Assert.That(notices[0].Realm, Is.EqualTo(realm));
        Assert.That(notices[0].SourceStorage, Is.EqualTo("MerchantStore"));
        Assert.That(notices[0].Destination, Is.EqualTo("SkippedFromNpcGrid"));
        Assert.That(notices[0].CharacterName, Is.EqualTo("Wandering Merchant"));
    }

    // The state file is shared by the whole test run: a writer still running from an earlier test (such as the activity log)
    // may ask for it between the reset and the factory and gets an empty store then. Registering ours last replaces that one.
    private static void UseAsDatabase(IHnmoPlayerStateRowBackend backend)
    {
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        HnmoPlayerStateRowStoreRegistry.ConfigurePostgresFactory(_ => backend);
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(StateFile, backend);
    }

    private static ItemDefinition CreateItemDef(byte group, short number, byte width, byte height, string name)
    {
        return new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Group = group,
            Number = number,
            Width = width,
            Height = height,
            Name = name,
            IsActive = true,
            Durability = 100,
        };
    }

    private static (GameContext Context, RecordingLogger Logger) CreateContextWithTestLogger(
        params object[] configEntries)
        => CreateContextWithProviderAndLogger(new InMemoryPersistenceContextProvider(), configEntries);

    private static (GameContext Context, RecordingLogger Logger) CreateContextWithProviderAndLogger(
        IPersistenceContextProvider persistenceProvider,
        params object[] configEntries)
    {
        var gameConfig = PlayerTestHelper.CreateGameConfiguration();
        Mock.Get(gameConfig).Setup(c => c.ItemOptions).Returns(new List<ItemOptionDefinition>());
        Mock.Get(gameConfig).Setup(c => c.ItemSetGroups).Returns(new List<ItemSetGroup>());
        var itemOptions = new HNMO.Persistence.BasicModel.ItemOptionDefinition();
        foreach (var entry in configEntries)
        {
            switch (entry)
            {
                case ItemDefinition itemDef:
                    gameConfig.Items.Add(itemDef);
                    break;
                case IncreasableItemOption option:
                    itemOptions.PossibleOptions.Add(option);
                    break;
            }
        }

        if (itemOptions.PossibleOptions.Count > 0)
        {
            gameConfig.ItemOptions.Add(itemOptions);
        }

        var logger = new RecordingLogger();
        var loggerFactory = new RecordingLoggerFactory(logger);
        var mapInitializer = new MapInitializer(gameConfig, new Microsoft.Extensions.Logging.Abstractions.NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var context = new GameContext(
            gameConfig,
            persistenceProvider,
            mapInitializer,
            loggerFactory,
            new PlugIns.PlugInManager(null, loggerFactory, null, null),
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = context.PlugInManager;
        mapInitializer.PathFinderPool = context.PathFinderPool;
        return (context, logger);
    }

    private static async ValueTask<Player> CreateTestPlayerAsync(IGameContext context, string loginName)
    {
        var player = new LocalTestPlayer(context) { Account = new HNMO.Persistence.BasicModel.Account { LoginName = loginName } };
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        return player;
    }

    private static async ValueTask<Player> CreatePersistedTestPlayerAsync(GameContext context, string loginName)
    {
        var player = new LocalTestPlayer(context);
        var account = player.PersistenceContext.CreateNew<Account>();
        account.LoginName = loginName;
        player.Account = account;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        return player;
    }

    private static Character CreatePersistedCharacter(GameContext context, Player player, string name)
    {
        var template = PlayerTestHelper.CreateCharacter(context);
        var character = player.PersistenceContext.CreateNew<Character>();
        character.Name = name;
        character.CharacterClass = template.CharacterClass;
        character.CurrentMap = template.CurrentMap;
        character.Inventory = player.PersistenceContext.CreateNew<ItemStorage>();
        player.Account!.Characters.Add(character);
        return character;
    }

    private static HostOverview CreateOverview(IReadOnlyList<StorageOverflowNotice> notices)
    {
        return new HostOverview(
            DatabaseUp: true,
            ConnectServerUp: true,
            Seasons: [],
            PlayersOnline: 0,
            Uptime: TimeSpan.Zero,
            Addresses: HostAddresses.From(new HostSettings(), null),
            Licence: new LicenseStatusInfo(50, "ok", "machine", "license.hnmo", true, true, "Test"),
            FolderSeat: FolderSeat.Status,
            Version: "1.0.8",
            LastBackup: null,
            Problems: [],
            StorageOverflows: notices);
    }

    private sealed class QuarantineWriteFailingRowBackend(IHnmoPlayerStateRowBackend inner) : IHnmoPlayerStateRowBackend
    {
        public void EnsureSchema() => inner.EnsureSchema();

        public IReadOnlyList<HnmoFeatureRow> LoadAll(string feature) => inner.LoadAll(feature);

        public void UpsertBatch(IReadOnlyList<HnmoFeatureRow> upserts, IReadOnlyList<(string Feature, string ScopeId)> deletes)
        {
            if (upserts.Any(u => string.Equals(u.Feature, StorageOverflowRecoveryStore.CorruptFeatureKey, StringComparison.Ordinal)))
            {
                throw new InvalidOperationException("Simulated quarantine write failure.");
            }

            inner.UpsertBatch(upserts, deletes);
        }

        public int ArchiveExpired(DateTime cutoffUtc, string? feature = null) => inner.ArchiveExpired(cutoffUtc, feature);

        public int CountRows(string? feature = null) => inner.CountRows(feature);

        public int CountArchivedRows(string? feature = null) => inner.CountArchivedRows(feature);
    }

    private sealed class SecondReadFailingRowBackend(
        IHnmoPlayerStateRowBackend inner,
        string targetFeature,
        Func<int>? onSecondRead = null) : IHnmoPlayerStateRowBackend
    {
        private int _loadCount;

        public int LoadCount => System.Threading.Volatile.Read(ref this._loadCount);

        public int ObservedCountAtSecondRead { get; private set; }

        public void EnsureSchema() => inner.EnsureSchema();

        public IReadOnlyList<HnmoFeatureRow> LoadAll(string feature)
        {
            if (string.Equals(feature, targetFeature, StringComparison.Ordinal) && System.Threading.Interlocked.Increment(ref this._loadCount) == 2)
            {
                if (onSecondRead is not null)
                {
                    this.ObservedCountAtSecondRead = onSecondRead();
                }

                throw new InvalidOperationException("Simulated second database read failure.");
            }

            return inner.LoadAll(feature);
        }

        public void UpsertBatch(IReadOnlyList<HnmoFeatureRow> upserts, IReadOnlyList<(string Feature, string ScopeId)> deletes)
            => inner.UpsertBatch(upserts, deletes);

        public int ArchiveExpired(DateTime cutoffUtc, string? feature = null) => inner.ArchiveExpired(cutoffUtc, feature);

        public int CountRows(string? feature = null) => inner.CountRows(feature);

        public int CountArchivedRows(string? feature = null) => inner.CountArchivedRows(feature);
    }

    private sealed class TransactionalInMemoryPersistenceContextProvider(IPersistenceContextProvider inner) : IPersistenceContextProvider
    {
        public IRepositoryProvider RepositoryProvider => inner.RepositoryProvider;

        public IContext CreateNewContext() => inner.CreateNewContext();

        public IContext CreateNewContext(GameConfiguration gameConfiguration) => inner.CreateNewContext(gameConfiguration);

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration)
            => TransactionalPlayerContextProxy.Wrap(inner.CreateNewPlayerContext(gameConfiguration));

        public IContext CreateNewTradeContext() => inner.CreateNewTradeContext();

        public IContext CreateNewTypedContext(Type editType, bool useCache, GameConfiguration? gameConfiguration = null)
            => inner.CreateNewTypedContext(editType, useCache, gameConfiguration);

        public IFriendServerContext CreateNewFriendServerContext() => inner.CreateNewFriendServerContext();

        public IGuildServerContext CreateNewGuildContext() => inner.CreateNewGuildContext();

        public IConfigurationContext CreateNewConfigurationContext() => inner.CreateNewConfigurationContext();
    }

    /// <summary>
    /// Delegating <see cref="IPlayerContext"/> proxy that enables transactional feature-state writes in tests.
    /// </summary>
    public class TransactionalPlayerContextProxy : DispatchProxy
    {
        private IPlayerContext _inner = null!;

        /// <summary>Wraps an <see cref="IPlayerContext"/> so <see cref="IPlayerContext.SupportsTransactionalFeatureStateWrites"/> returns <c>true</c>.</summary>
        /// <param name="inner">The underlying player context.</param>
        /// <returns>The wrapped proxy.</returns>
        public static IPlayerContext Wrap(IPlayerContext inner)
        {
            var proxy = Create<IPlayerContext, TransactionalPlayerContextProxy>();
            ((TransactionalPlayerContextProxy)(object)proxy)._inner = inner;
            return proxy;
        }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == $"get_{nameof(IPlayerContext.SupportsTransactionalFeatureStateWrites)}")
            {
                return true;
            }

            try
            {
                return targetMethod!.Invoke(this._inner, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }
    }

    private sealed class ThrowingRowBackend : IHnmoPlayerStateRowBackend
    {
        public void EnsureSchema() => throw new InvalidOperationException("Simulated backend failure.");

        public IReadOnlyList<HnmoFeatureRow> LoadAll(string feature) => throw new InvalidOperationException("Simulated backend load failure.");

        public void UpsertBatch(IReadOnlyList<HnmoFeatureRow> upserts, IReadOnlyList<(string Feature, string ScopeId)> deletes) => throw new InvalidOperationException("Simulated backend write failure.");

        public int ArchiveExpired(DateTime cutoffUtc, string? feature = null) => 0;

        public int CountRows(string? feature = null) => 0;

        public int CountArchivedRows(string? feature = null) => 0;
    }

    private sealed class LocalTestPlayer(IGameContext gameContext) : Player(gameContext)
    {
        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer()
        {
            return new MockViewPlugInContainer();
        }
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> WarningMessages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
            {
                this.WarningMessages.Add(formatter(state, exception));
            }
        }
    }

    private sealed class RecordingLoggerFactory(RecordingLogger logger) : ILoggerFactory
    {
        public void AddProvider(ILoggerProvider provider)
        {
        }

        public ILogger CreateLogger(string categoryName) => logger;

        public void Dispose()
        {
        }
    }
}

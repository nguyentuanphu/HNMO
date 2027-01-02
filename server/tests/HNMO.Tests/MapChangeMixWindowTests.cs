// <copyright file="MapChangeMixWindowTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Linq;
using System.Threading.Tasks;
using HNMO.DataModel;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using NUnit.Framework;

/// <summary>
/// Regression tests verifying that closing/leaving an open mix window with a full bag never loses
/// items in <see cref="Player.TemporaryStorage"/> and clears <see cref="Player.BackupInventory"/> safely.
/// </summary>
[TestFixture]
public class MapChangeMixWindowTests
{
    [Test]
    public async Task CloseMixWindow_WithFullBag_DoesNotLoseTemporaryStorageItemAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var accountMock = new Moq.Mock<HNMO.DataModel.Entities.Account>();
        accountMock.SetupAllProperties();
        accountMock.Setup(a => a.Attributes).Returns(new System.Collections.Generic.List<HNMO.AttributeSystem.StatAttribute>());
        accountMock.Setup(a => a.UnlockedCharacterClasses).Returns(new System.Collections.Generic.List<HNMO.DataModel.Configuration.CharacterClass>());
        accountMock.Object.LoginName = "mixfull";
        accountMock.Object.Vault = new HNMO.Persistence.BasicModel.ItemStorage();
        player.Account = accountMock.Object;

        // Fill bag completely (8x8 = 64 slots) with a single large item, and fill vault completely (8x15 = 120 slots).
        var bagFiller = new HNMO.Persistence.BasicModel.Item
        {
            Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 0, Number = 1, Width = 8, Height = 8, Durability = 1 },
            Durability = 1,
        };
        Assert.That(await player.Inventory!.AddItemAsync((byte)(InventoryConstants.FirstEquippableItemSlotIndex + 12), bagFiller).ConfigureAwait(false), Is.True);

        var vaultFiller = new HNMO.Persistence.BasicModel.Item
        {
            Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 0, Number = 1, Width = 8, Height = 15, Durability = 1, IsStorable = true },
            Durability = 1,
            ItemSlot = 0,
        };
        player.Account.Vault.Items.Add(vaultFiller);

        // Place a jewel in TemporaryStorage (simulating an item still inside the Chaos Machine).
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false), Is.True);
        var mixJewel = new HNMO.Persistence.BasicModel.Item
        {
            Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1, IsStorable = true },
            Durability = 1,
        };
        Assert.That(player.TemporaryStorage, Is.Not.Null);
        Assert.That(await player.TemporaryStorage!.AddItemAsync(0, mixJewel).ConfigureAwait(false), Is.True);
        player.BackupInventory = new BackupItemStorage(player.Inventory!.ItemStorage);

        // Close dialog -> BackupInventory must be cleared, and the jewel must NOT be lost (stays in TemporaryStorage until room exists).
        await TemporaryStorageReturner.EndDialogAsync(player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.BackupInventory, Is.Null);
            Assert.That(player.TemporaryStorage.Items.Any(i => i == mixJewel), Is.True, "Item must stay in TemporaryStorage when both bag and vault are full.");
            Assert.That(player.IsEveryItemStored, Is.False, "Player must still report unstored items while mix item remains.");
        });

        // Once space opens in the bag, calling ReturnAfterDialogAsync returns the jewel safely.
        await player.Inventory.RemoveItemAsync(bagFiller).ConfigureAwait(false);
        await TemporaryStorageReturner.ReturnAfterDialogAsync(player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.TemporaryStorage.Items.Any(), Is.False);
            Assert.That(player.Inventory.Items.Any(i => i == mixJewel), Is.True);
        });
    }

    [Test]
    public async Task WarpTo_WithOpenMixWindowAndFullBag_PreservesTemporaryStorageItemUntilSpaceOpensAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var accountMock = new Moq.Mock<HNMO.DataModel.Entities.Account>();
        accountMock.SetupAllProperties();
        accountMock.Setup(a => a.Attributes).Returns(new System.Collections.Generic.List<HNMO.AttributeSystem.StatAttribute>());
        accountMock.Setup(a => a.UnlockedCharacterClasses).Returns(new System.Collections.Generic.List<HNMO.DataModel.Configuration.CharacterClass>());
        accountMock.Object.LoginName = "mixwarpfull";
        accountMock.Object.Vault = new HNMO.Persistence.BasicModel.ItemStorage();
        player.Account = accountMock.Object;

        var bagFiller = new HNMO.Persistence.BasicModel.Item
        {
            Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 0, Number = 1, Width = 8, Height = 8, Durability = 1 },
            Durability = 1,
        };
        Assert.That(await player.Inventory!.AddItemAsync((byte)(InventoryConstants.FirstEquippableItemSlotIndex + 12), bagFiller).ConfigureAwait(false), Is.True);

        var vaultFiller = new HNMO.Persistence.BasicModel.Item
        {
            Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 0, Number = 1, Width = 8, Height = 15, Durability = 1, IsStorable = true },
            Durability = 1,
            ItemSlot = 0,
        };
        player.Account.Vault.Items.Add(vaultFiller);

        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false), Is.True);
        var mixJewel = new HNMO.Persistence.BasicModel.Item
        {
            Definition = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1, IsStorable = true },
            Durability = 1,
        };
        Assert.That(await player.TemporaryStorage!.AddItemAsync(0, mixJewel).ConfigureAwait(false), Is.True);
        player.BackupInventory = new BackupItemStorage(player.Inventory!.ItemStorage);

        var targetMap = new HNMO.Persistence.BasicModel.GameMapDefinition { Number = 0, Name = "Lorencia", IsActive = true };
        var targetGate = new HNMO.Persistence.BasicModel.ExitGate { Map = targetMap, X1 = 125, Y1 = 125, X2 = 125, Y2 = 125 };
        var warpInfo = new HNMO.Persistence.BasicModel.WarpInfo { Name = "Lorencia", Costs = 0, LevelRequirement = 0, Gate = targetGate };

        // Real /move path: WarpAction -> player.WarpToAsync -> CloseWindowsAsync -> CloseNpcWindowAsync.
        await new WarpAction().WarpToAsync(player, warpInfo).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.BackupInventory, Is.Null, "BackupInventory must be cleared after CloseWindowsAsync.");
            Assert.That(player.TemporaryStorage.Items.Any(i => i == mixJewel), Is.True, "Item must stay in TemporaryStorage during /move when bag is full.");
            Assert.That(player.IsEveryItemStored, Is.False, "Player must report unstored items while mix item remains.");
        });

        // Simulate next chance / post-restart return once a bag slot opens.
        await player.Inventory.RemoveItemAsync(bagFiller).ConfigureAwait(false);
        await TemporaryStorageReturner.ReturnAfterDialogAsync(player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.TemporaryStorage.Items.Any(), Is.False);
            Assert.That(player.Inventory.Items.Any(i => i == mixJewel), Is.True);
        });
    }
}

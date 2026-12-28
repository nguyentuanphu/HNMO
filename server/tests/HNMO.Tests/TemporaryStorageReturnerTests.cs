// <copyright file="TemporaryStorageReturnerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using Moq;
using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// Unit tests for <see cref="TemporaryStorageReturner"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class TemporaryStorageReturnerTests
{
    /// <summary>Clears any Arena test override.</summary>
    [TearDown]
    public void TearDown()
    {
        ArenaRules.ActiveForTests.Value = null;
    }

    /// <summary>Verifies <see cref="TemporaryStorageReturner.EndDialogAsync"/> clears backup and returns items when not trading.</summary>
    [Test]
    public async Task EndDialogAsync_ReturnsItemsAndClearsBackupAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.BackupInventory = new BackupItemStorage(player.Inventory!.ItemStorage);
        var jewel = CreateItem(player, 14, 13, 1, 1, isStorable: true);
        await player.TemporaryStorage!.AddItemAsync(0, jewel).ConfigureAwait(false);

        await TemporaryStorageReturner.EndDialogAsync(player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.BackupInventory, Is.Null);
            Assert.That(player.TemporaryStorage.Items, Is.Empty);
            Assert.That(player.Inventory.Items, Has.Member(jewel));
        });
    }

    /// <summary>Verifies <see cref="TemporaryStorageReturner.EndDialogAsync"/> does nothing while trading.</summary>
    [Test]
    public async Task EndDialogAsync_DuringTrade_DoesNothingAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var partner = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.TradingPartner = partner;
        var backup = new BackupItemStorage(player.Inventory!.ItemStorage);
        player.BackupInventory = backup;
        var jewel = CreateItem(player, 14, 13, 1, 1, isStorable: true);
        await player.TemporaryStorage!.AddItemAsync(0, jewel).ConfigureAwait(false);

        await TemporaryStorageReturner.EndDialogAsync(player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.BackupInventory, Is.SameAs(backup));
            Assert.That(player.TemporaryStorage.Items, Has.Member(jewel));
        });
    }

    /// <summary>Verifies full inventory overflows storable items to vault with localized message, and keeps non-storable items in temporary storage.</summary>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task ReturnAfterDialogAsync_FullInventory_OverflowsStorableToVaultAndKeepsBoundAsync(string culture)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Culture = CultureInfo.GetCultureInfo(culture);
        player.Vault = new Storage(InventoryConstants.WarehouseSize, player.PersistenceContext.CreateNew<ItemStorage>());
        // Fill every inventory bag slot.
        var invSize = InventoryConstants.GetInventorySize(player.SelectedCharacter!.InventoryExtensions);
        for (byte slot = InventoryConstants.EquippableSlotsCount; slot < invSize; slot++)
        {
            var filler = CreateItem(player, 14, 13, 1, 1, isStorable: true);
            Assert.That(await player.Inventory!.AddItemAsync(slot, filler).ConfigureAwait(false), Is.True);
        }

        var storableOverflow = CreateItem(player, 14, 14, 2, 2, isStorable: true);
        var boundItem = CreateItem(player, 14, 16, 1, 1, isStorable: false, isBoundToChar: true);
        await player.TemporaryStorage!.AddItemAsync(0, storableOverflow).ConfigureAwait(false);
        await player.TemporaryStorage.AddItemAsync(4, boundItem).ConfigureAwait(false);

        await TemporaryStorageReturner.ReturnAfterDialogAsync(player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Vault.Items, Has.Member(storableOverflow));
            Assert.That(player.TemporaryStorage.Items.Count(), Is.EqualTo(1));
            Assert.That(player.TemporaryStorage.Items, Has.Member(boundItem));
        });
    }

    /// <summary>Verifies Arena disables vault overflow so items stay in temporary storage when inventory is full.</summary>
    [Test]
    public async Task PlaceOneByOneAsync_InArena_DoesNotMoveToVaultAsync()
    {
        ArenaRules.ActiveForTests.Value = true;
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var invSize = InventoryConstants.GetInventorySize(player.SelectedCharacter!.InventoryExtensions);
        for (byte slot = InventoryConstants.EquippableSlotsCount; slot < invSize; slot++)
        {
            await player.Inventory!.AddItemAsync(slot, CreateItem(player, 14, 13, 1, 1, isStorable: true)).ConfigureAwait(false);
        }

        var temp = new Storage(InventoryConstants.TemporaryStorageSize, player.PersistenceContext.CreateNew<ItemStorage>());
        var storable = CreateItem(player, 14, 14, 1, 1, isStorable: true);
        await temp.AddItemAsync(0, storable).ConfigureAwait(false);

        var (allPlaced, movedToVault) = await TemporaryStorageReturner.PlaceOneByOneAsync(player, temp, player.Inventory!).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(allPlaced, Is.False);
            Assert.That(movedToVault, Is.Zero);
            Assert.That(temp.Items, Has.Member(storable));
        });
    }

    private static Item CreateItem(Player player, byte group, short number, byte width, byte height, bool isStorable, bool isBoundToChar = false)
    {
        var def = player.PersistenceContext.CreateNew<ItemDefinition>();
        def.Group = group;
        def.Number = number;
        def.Width = width;
        def.Height = height;
        def.Durability = 1;
        def.IsStorable = isStorable;
        def.IsBoundToCharacter = isBoundToChar;
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = def;
        item.Durability = 1;
        return item;
    }
}

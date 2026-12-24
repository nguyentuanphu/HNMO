// <copyright file="CraftingDialogBackupInventoryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Moq;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Trade;

/// <summary>
/// Tests for the backup of the inventory which is taken when a crafting NPC (Chaos Goblin, Pet
/// Trainer, ...) is opened, and restored when the player disconnects before the mix.
/// </summary>
[TestFixture]
public class CraftingDialogBackupInventoryTests
{
    private const int GainedMoney = 1000;

    /// <summary>
    /// Verifies that what the player gains after closing the crafting dialog without a mix is kept
    /// on a disconnect, rather than rolled back to when the dialog was opened.
    /// </summary>
    [Test]
    public async ValueTask GainsAfterClosingTheCraftingDialogSurviveADisconnectAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventory = InventoryOf(player).ItemStorage;
        await new TalkNpcAction().TalkToNpcAsync(player, CreateCraftingNpc()).ConfigureAwait(false);
        await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);

        var loot = CreateItem();
        Assert.That(await InventoryOf(player).AddItemAsync(loot).ConfigureAwait(false), Is.True);
        inventory.Money = GainedMoney;

        await player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(inventory.Items, Does.Contain(loot));
            Assert.That(inventory.Money, Is.EqualTo(GainedMoney));
        });
    }

    /// <summary>
    /// Verifies that an item left in the machine when its dialog was closed is returned to the
    /// inventory on a disconnect.
    /// </summary>
    [Test]
    public async ValueTask ItemLeftInTheMachineIsReturnedOnADisconnectAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventory = InventoryOf(player).ItemStorage;
        var ingredient = CreateItem();
        Assert.That(await InventoryOf(player).AddItemAsync(ingredient).ConfigureAwait(false), Is.True);
        await new TalkNpcAction().TalkToNpcAsync(player, CreateCraftingNpc()).ConfigureAwait(false);
        await PutIntoTheMachineAsync(player, ingredient).ConfigureAwait(false);
        await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);

        await player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.That(inventory.Items.Count(item => ReferenceEquals(item, ingredient)), Is.EqualTo(1));
    }

    /// <summary>
    /// Verifies that a disconnect while the crafting dialog is still open restores the backup, which
    /// puts the item in the machine back into its inventory slot.
    /// </summary>
    [Test]
    public async ValueTask DisconnectWhileTheCraftingDialogIsOpenRestoresTheBackupAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventory = InventoryOf(player).ItemStorage;
        var ingredient = CreateItem();
        Assert.That(await InventoryOf(player).AddItemAsync(ingredient).ConfigureAwait(false), Is.True);
        var ingredientSlot = ingredient.ItemSlot;
        await new TalkNpcAction().TalkToNpcAsync(player, CreateCraftingNpc()).ConfigureAwait(false);
        await PutIntoTheMachineAsync(player, ingredient).ConfigureAwait(false);
        Assert.That(player.BackupInventory, Is.Not.Null);

        await player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(inventory.Items.Count(item => ReferenceEquals(item, ingredient)), Is.EqualTo(1));
            Assert.That(ingredient.ItemSlot, Is.EqualTo(ingredientSlot));
            Assert.That(player.BackupInventory, Is.Null);
        });
    }

    /// <summary>
    /// Verifies that an item left in the machine is back in the inventory right after the dialog is closed, instead of
    /// staying hidden in the temporary storage until the next login.
    /// </summary>
    [Test]
    public async ValueTask ItemLeftInTheMachineIsReturnedWhenTheDialogIsClosedAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var ingredient = CreateItem();
        Assert.That(await InventoryOf(player).AddItemAsync(ingredient).ConfigureAwait(false), Is.True);
        await new TalkNpcAction().TalkToNpcAsync(player, CreateCraftingNpc()).ConfigureAwait(false);
        await PutIntoTheMachineAsync(player, ingredient).ConfigureAwait(false);

        await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(InventoryOf(player).ItemStorage.Items.Count(item => ReferenceEquals(item, ingredient)), Is.EqualTo(1));
            Assert.That(TemporaryStorageOf(player).Items, Is.Empty);
        });
    }

    /// <summary>
    /// Verifies that an item left in the machine goes to the vault when the dialog is closed while the inventory has
    /// no space for it.
    /// </summary>
    /// <param name="isStorable">Whether the item may be stored in the vault.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask ItemLeftInTheMachineGoesToTheVaultWhenTheInventoryIsFullAsync(bool isStorable)
    {
        var (player, vault, ingredient) = await CloseTheMachineWithAFullInventoryAsync(isStorable, false).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(InventoryOf(player).ItemStorage.Items, Does.Not.Contain(ingredient));
            Assert.That(vault.Items.Count(item => ReferenceEquals(item, ingredient)), Is.EqualTo(isStorable ? 1 : 0));
            Assert.That(TemporaryStorageOf(player).Items.Count(item => ReferenceEquals(item, ingredient)), Is.EqualTo(isStorable ? 0 : 1));
        });
    }

    /// <summary>
    /// Verifies that an item for which neither the inventory nor the vault has space stays in the machine, and that
    /// it's returned later: also when the dialog was opened again, so that a newer backup exists which doesn't know it.
    /// </summary>
    [Test]
    public async ValueTask ItemWithoutAnySpaceIsKeptAndReturnedLaterAsync()
    {
        var (player, vault, ingredient) = await CloseTheMachineWithAFullInventoryAsync(true, true).ConfigureAwait(false);
        Assert.That(vault.Items, Does.Not.Contain(ingredient));
        Assert.That(TemporaryStorageOf(player).Items, Does.Contain(ingredient));
        var inventory = InventoryOf(player);
        await inventory.RemoveItemAsync(inventory.Items.Last()).ConfigureAwait(false);
        await new TalkNpcAction().TalkToNpcAsync(player, CreateCraftingNpc()).ConfigureAwait(false);
        Assert.That(player.BackupInventory, Is.Not.Null);

        await player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.That(inventory.ItemStorage.Items.Count(item => ReferenceEquals(item, ingredient)), Is.EqualTo(1));
        Assert.That(player.TemporaryStorage, Is.Null);
    }

    /// <summary>
    /// Verifies that an item without any space isn't lost when the player declines a trade request.
    /// </summary>
    [Test]
    public async ValueTask ItemWithoutAnySpaceIsKeptWhenATradeIsDeclinedAsync()
    {
        var (player, _, ingredient) = await CloseTheMachineWithAFullInventoryAsync(true, true).ConfigureAwait(false);
        var requester = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await RequestTradeAsync(requester, player).ConfigureAwait(false);

        await new TradeAcceptAction().HandleTradeAcceptAsync(player, false).ConfigureAwait(false);

        Assert.That(player.TradeSession, Is.Null);
        Assert.That(TemporaryStorageOf(player).Items, Is.EqualTo(new[] { ingredient }));
    }

    /// <summary>
    /// Verifies that a trade doesn't open while the machine holds an item without any space, because the item would be
    /// offered in the trade; and that the item isn't lost.
    /// </summary>
    [Test]
    public async ValueTask ItemWithoutAnySpaceIsNotOfferedInATradeAsync()
    {
        var (player, _, ingredient) = await CloseTheMachineWithAFullInventoryAsync(true, true).ConfigureAwait(false);
        var itemCount = InventoryOf(player).ItemStorage.Items.Count;
        var requester = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await RequestTradeAsync(requester, player).ConfigureAwait(false);

        await new TradeAcceptAction().HandleTradeAcceptAsync(player, true).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
            Assert.That(requester.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
            Assert.That(player.TradeSession, Is.Null);
            Assert.That(TemporaryStorageOf(player).Items, Is.EqualTo(new[] { ingredient }));
            Assert.That(InventoryOf(player).ItemStorage.Items, Has.Count.EqualTo(itemCount));
        });
    }

    /// <summary>
    /// Verifies that the backup of a dialog which was left without closing it isn't restored: what the player sold
    /// since then doesn't come back, and what it got isn't removed.
    /// </summary>
    [Test]
    public async ValueTask OutdatedBackupIsNotRestoredAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventory = InventoryOf(player);
        var sold = CreateItem();
        Assert.That(await inventory.AddItemAsync(sold).ConfigureAwait(false), Is.True);
        await new TalkNpcAction().TalkToNpcAsync(player, CreateCraftingNpc()).ConfigureAwait(false);
        await inventory.RemoveItemAsync(sold).ConfigureAwait(false);
        var loot = CreateItem();
        Assert.That(await inventory.AddItemAsync(loot).ConfigureAwait(false), Is.True);
        Assert.That(player.BackupInventory, Is.Not.Null);

        await player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(inventory.ItemStorage.Items, Does.Not.Contain(sold));
            Assert.That(inventory.ItemStorage.Items, Does.Contain(loot));
            Assert.That(player.BackupInventory, Is.Null);
        });
    }

    /// <summary>
    /// Verifies that the backup is still restored while a trade is in progress.
    /// </summary>
    [Test]
    public async ValueTask BackupIsRestoredWhenATradeIsInProgressAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var inventory = InventoryOf(player);
        inventory.ItemStorage.Money = GainedMoney;
        player.BackupInventory = new BackupItemStorage(inventory.ItemStorage);
        player.TradingPartner = new Mock<ITrader>().Object;
        inventory.ItemStorage.Money = 0;

        await player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.That(inventory.ItemStorage.Money, Is.EqualTo(GainedMoney));
    }

    private static async ValueTask RequestTradeAsync(Player requester, Player player)
    {
        var session = new TradeSession(requester, player);
        foreach (var (trader, partner) in new[] { (requester, player), (player, requester) })
        {
            Assert.That(await trader.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false), Is.True);
            trader.TradeSession = session;
            trader.TradingPartner = partner;
        }
    }

    private static async ValueTask<(Player Player, ItemStorage Vault, Item Ingredient)> CloseTheMachineWithAFullInventoryAsync(bool isStorable, bool fillVault)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var vaultMock = new Mock<ItemStorage>();
        vaultMock.SetupAllProperties();
        vaultMock.Setup(v => v.Items).Returns(new List<Item>());
        var vault = vaultMock.Object;
        Mock.Get(player.Account!).SetupProperty(account => account.Vault, vault);
        var ingredient = CreateItem();
        ingredient.Definition!.IsStorable = isStorable;
        Assert.That(await InventoryOf(player).AddItemAsync(ingredient).ConfigureAwait(false), Is.True);
        await new TalkNpcAction().TalkToNpcAsync(player, CreateCraftingNpc()).ConfigureAwait(false);
        await PutIntoTheMachineAsync(player, ingredient).ConfigureAwait(false);
        await FillAsync(InventoryOf(player)).ConfigureAwait(false);
        if (fillVault)
        {
            await FillAsync(new Storage(InventoryConstants.WarehouseSize, vault)).ConfigureAwait(false);
        }

        await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);
        return (player, vault, ingredient);
    }

    private static async ValueTask FillAsync(IStorage storage)
    {
        while (await storage.AddItemAsync(CreateItem()).ConfigureAwait(false))
        {
            // Adds items until there is no space left.
        }
    }

    private static async ValueTask PutIntoTheMachineAsync(Player player, Item item)
    {
        await InventoryOf(player).RemoveItemAsync(item).ConfigureAwait(false);
        Assert.That(await TemporaryStorageOf(player).AddItemAsync(0, item).ConfigureAwait(false), Is.True);
    }

    private static IInventoryStorage InventoryOf(Player player)
    {
        return player.Inventory ?? throw new AssertionException("The player has no inventory.");
    }

    private static IStorage TemporaryStorageOf(Player player)
    {
        return player.TemporaryStorage ?? throw new AssertionException("The player has no temporary storage.");
    }

    private static NonPlayerCharacter CreateCraftingNpc()
    {
        var definition = new Mock<MonsterDefinition>();
        definition.SetupAllProperties();
        definition.Setup(d => d.ItemCraftings).Returns(new List<ItemCrafting> { new() });
        definition.Object.NpcWindow = NpcWindow.ChaosMachine;
        return new NonPlayerCharacter(null!, definition.Object, null!);
    }

    private static Item CreateItem()
    {
        var item = new Mock<Item>();
        item.SetupAllProperties();
        item.Setup(i => i.ItemOptions).Returns(new List<ItemOptionLink>());
        item.Setup(i => i.ItemSetGroups).Returns(new List<ItemOfItemSet>());
        item.Object.Definition = new ItemDefinition { Width = 1, Height = 1, Durability = 1 };
        item.Object.Durability = 1;
        return item.Object;
    }
}

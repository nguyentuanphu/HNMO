// <copyright file="ItemSafetyPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using Moq;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemStacks;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// The Zen and the pieces of items in a real PostgreSQL database are the same before and after windows, drops, pickups,
/// stack splits and personal store sales. Everything is read back with a context of its own.
/// Needs <c>HNMO_TEST_POSTGRES</c> (see <see cref="PlayerPostgreSqlTestBase"/>).
/// </summary>
[TestFixture]
[NonParallelizable]
internal class ItemSafetyPostgreSqlTests : PlayerPostgreSqlTestBase
{
    private const byte BagSlot = 20;
    private const byte OtherBagSlot = 21;
    private const byte PotionGroup = 14;
    private const int Deposit = 90_000;
    private const int Pieces = 3;
    private static readonly byte StoreSlot = InventoryConstants.FirstStoreItemSlotIndex;

    private ItemDefinition Potion => this.Configuration.Items.First(d => d.Group == PotionGroup && d.Number == 1);

    /// <summary>A map change ends the window of a crafting NPC: what the player does afterwards is what is saved.</summary>
    /// <param name="login">The account.</param>
    /// <param name="isRespawn">If set to <c>true</c>, the player respawns; otherwise, it warps.</param>
    /// <returns>A task.</returns>
    [TestCase("test0", false)]
    [TestCase("test1", true)]
    public async Task MoneyStaysTheSameAfterAMapChangeAsync(string login, bool isRespawn)
    {
        var player = await this.EnterMapAsync(login).ConfigureAwait(false);
        await new TalkNpcAction().TalkToNpcAsync(player, CreateNpc(NpcWindow.ChaosMachine)).ConfigureAwait(false);
        Assert.That(player.BackupInventory, Is.Not.Null, "the window is open");

        await ChangeMapAsync(player, isRespawn).ConfigureAwait(false);

        Assert.That(player.BackupInventory, Is.Null);
        Assert.That(player.OpenedNpc, Is.Null);
        await new TalkNpcAction().TalkToNpcAsync(player, CreateNpc(NpcWindow.VaultStorage)).ConfigureAwait(false);
        var money = player.Money; // the first steps of the tutorial may have added some
        Assert.That(player.TryDepositVaultMoney(Deposit), Is.True);
        await player.RemoveFromGameAsync().ConfigureAwait(false);

        var (inventory, vault) = await this.ReadAsync(player).ConfigureAwait(false);
        Assert.That(inventory.Money, Is.EqualTo(money - Deposit), "the bag");
        Assert.That(vault!.Money, Is.EqualTo(Deposit), "the vault");
    }

    /// <summary>An item which lies in the window of a crafting NPC goes back into the bag when the player changes the map.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnItemInTheWindowGoesBackAtAMapChangeAsync()
    {
        var player = await this.EnterMapAsync("test2").ConfigureAwait(false);
        var item = await this.AddPotionsAsync(player, BagSlot, Pieces).ConfigureAwait(false);
        await new TalkNpcAction().TalkToNpcAsync(player, CreateNpc(NpcWindow.ChaosMachine)).ConfigureAwait(false);
        await player.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
        Assert.That(await player.TemporaryStorage!.AddItemAsync(0, item).ConfigureAwait(false), Is.True);

        await ChangeMapAsync(player, false).ConfigureAwait(false);

        Assert.That(player.Inventory.Items, Does.Contain(item));
        Assert.That(player.TemporaryStorage.Items, Is.Empty);
        await player.RemoveFromGameAsync().ConfigureAwait(false);
        await this.AssertPiecesAsync(player, Pieces).ConfigureAwait(false);
    }

    /// <summary>A map change during a trade cancels it for both players.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ATradeIsCancelledByAMapChangeAsync()
    {
        var player = await this.EnterMapAsync("test3").ConfigureAwait(false);
        var partner = await this.LoadAsync("test4").ConfigureAwait(false);
        Assert.That(await new TradeRequestAction().RequestTradeAsync(player, partner).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
        await new TradeMoneyAction().TradeMoneyAsync(player, Deposit).ConfigureAwait(false);

        await ChangeMapAsync(player, false).ConfigureAwait(false);

        foreach (var trader in new[] { player, partner })
        {
            Assert.That(trader.BackupInventory, Is.Null);
            Assert.That(trader.TradingPartner, Is.Null);
            Assert.That(trader.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
            await trader.RemoveFromGameAsync().ConfigureAwait(false);
            Assert.That((await this.ReadAsync(trader).ConfigureAwait(false)).Inventory.Money, Is.EqualTo(StartMoney));
        }
    }

    /// <summary>A dropped stack which is picked up partly onto another stack keeps the number of pieces.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task PiecesStayTheSameAfterDropAndPickupAsync()
    {
        var player = await this.EnterMapAsync("test5").ConfigureAwait(false);
        var kept = await this.AddPotionsAsync(player, BagSlot, 2).ConfigureAwait(false);
        await this.AddPotionsAsync(player, OtherBagSlot, Pieces).ConfigureAwait(false);
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        var drop = await DropAsync(player, OtherBagSlot).ConfigureAwait(false);

        var (success, _) = await drop.TryPickUpByAsync(player).ConfigureAwait(false);

        Assert.That(success, Is.True);
        Assert.That(kept.Durability, Is.EqualTo(Pieces));
        await player.RemoveFromGameAsync().ConfigureAwait(false);
        await this.AssertPiecesAsync(player, 2 + Pieces).ConfigureAwait(false);
    }

    /// <summary>The rest of a drop, which one player took a part of, is picked up by another player with its real number of pieces.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task PiecesStayTheSameWhenTwoPlayersShareADropAsync()
    {
        var first = await this.EnterMapAsync("test6").ConfigureAwait(false);
        var second = await this.LoadAsync("test7").ConfigureAwait(false);
        await this.AddPotionsAsync(first, BagSlot, Pieces).ConfigureAwait(false);
        Assert.That(await first.SaveProgressAsync().ConfigureAwait(false), Is.True);
        var item = first.Inventory!.GetItem(BagSlot)!;
        await first.Inventory.RemoveItemAsync(item).ConfigureAwait(false);
        Assert.That(await first.SaveProgressAsync().ConfigureAwait(false), Is.True);
        first.PersistenceContext.Detach(item);
        var drop = new DroppedItem(item, first.Position, first.CurrentMap!, first, null, true);
        await first.CurrentMap!.AddAsync(drop).ConfigureAwait(false);
        await this.AddPotionsAsync(first, BagSlot, 2).ConfigureAwait(false);
        while (first.Inventory.CheckInvSpace(item) is { } freeSlot)
        {
            await this.AddPotionsAsync(first, freeSlot, Pieces).ConfigureAwait(false);
        }

        var before = first.Inventory.Items.Sum(i => (int)i.Durability);
        Assert.That((await drop.TryPickUpByAsync(first).ConfigureAwait(false)).Success, Is.False, "the bag is full");
        Assert.That((await drop.TryPickUpByAsync(second).ConfigureAwait(false)).Success, Is.True);

        await first.RemoveFromGameAsync().ConfigureAwait(false);
        await second.RemoveFromGameAsync().ConfigureAwait(false);
        await this.AssertPiecesAsync(first, before + 1).ConfigureAwait(false);
        await this.AssertPiecesAsync(second, Pieces - 1).ConfigureAwait(false);
    }

    /// <summary>A drop which expires while it is picked up belongs to exactly one side, and the player can still save.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ADropIsEitherPickedUpOrExpiresAsync()
    {
        var player = await this.EnterMapAsync("test8").ConfigureAwait(false);
        var pickedUp = 0;
        for (var i = 0; i < 80; i++)
        {
            var item = await this.AddPotionsAsync(player, BagSlot, Pieces).ConfigureAwait(false);
            var drop = await DropAsync(player, BagSlot).ConfigureAwait(false);
            using var start = new Barrier(2);
            var pickup = Task.Run(async () =>
            {
                start.SignalAndWait();
                return (await drop.TryPickUpByAsync(player).ConfigureAwait(false)).Success;
            });
            var expiry = Task.Run(async () =>
            {
                start.SignalAndWait();
                Thread.SpinWait((i % 20) * 200);
                await drop.ExpireAsync().ConfigureAwait(false);
            });
            await expiry.ConfigureAwait(false);
            var success = await pickup.ConfigureAwait(false);
            await Task.Delay(40).ConfigureAwait(false);

            Assert.That(await this.CountRowsAsync("Item", $"\"Id\" = '{item.GetId()}'").ConfigureAwait(false), Is.EqualTo(success ? 1 : 0), $"round {i}, picked up: {success}");
            Assert.That(player.Inventory!.Items.Contains(item), Is.EqualTo(success));
            if (success)
            {
                pickedUp++;
                item.Durability = 1;
                Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
                await player.Inventory.RemoveItemAsync(item).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
                Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
            }
        }

        TestContext.Out.WriteLine($"picked up {pickedUp} of 80");
    }

    /// <summary>A split which can't be saved leaves the stack as it was.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ASplitWhichCannotBeSavedChangesNothingAsync()
    {
        var player = await this.EnterMapAsync("test9").ConfigureAwait(false);
        var stack = await this.AddPotionsAsync(player, BagSlot, Pieces).ConfigureAwait(false);
        await this.BreakSavesAsync(player).ConfigureAwait(false);
        using var plugIn = new ItemStackPlugIn();

        var (success, _) = await plugIn.SplitAsync(player, false, BagSlot, 2).ConfigureAwait(false);

        Assert.That(success, Is.False);
        Assert.That(stack.Durability, Is.EqualTo(Pieces));
        Assert.That(player.Inventory!.Items, Has.None.Matches<Item>(i => !ReferenceEquals(i, stack) && i.ItemSlot != OtherBagSlot));
    }

    /// <summary>A player who can't be saved neither sells nor buys in a personal store.</summary>
    /// <param name="isSellerBroken">If set to <c>true</c>, the seller can't be saved; otherwise, the buyer.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task APlayerWhoCannotBeSavedDoesNotTradeInAStoreAsync(bool isSellerBroken)
    {
        var seller = await this.EnterMapAsync("test0").ConfigureAwait(false);
        var buyer = await this.EnterMapAsync("test1").ConfigureAwait(false);
        var item = seller.PersistenceContext.CreateNew<Item>();
        item.Definition = this.Potion;
        item.Durability = 2;
        item.SetStorePrice(new ShopPrice(1000));
        Assert.That(await seller.ShopStorage!.AddItemAsync(StoreSlot, item).ConfigureAwait(false), Is.True);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        seller.ShopStorage.StoreOpen = true;
        await seller.AddObserverAsync(buyer).ConfigureAwait(false);
        await this.BreakSavesAsync(isSellerBroken ? seller : buyer).ConfigureAwait(false);

        await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);

        Assert.That(seller.ShopStorage.GetItem(StoreSlot), Is.SameAs(item), "the item stays in the store");
        Assert.That(buyer.Inventory!.Items, Does.Not.Contain(item));
        Assert.That(buyer.Money, Is.EqualTo(StartMoney));
        Mock.Get(buyer.ViewPlugIns.GetPlugIn<IPlayerShopBuyRequestResultPlugIn>()!).Verify(v => v.ShowResultAsync(seller, ItemBuyResult.Undefined, null), Times.Once);
    }

    /// <summary>
    /// The pieces stay the same when a seller sells the part of a stack which was just split off and the server stops right
    /// after the sale, without another save.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task PiecesStayTheSameWhenTheServerStopsAfterAStoreSaleAsync()
    {
        var seller = await this.EnterMapAsync("test3").ConfigureAwait(false);
        var buyer = await this.EnterMapAsync("test4").ConfigureAwait(false);
        var stack = await this.AddPotionsAsync(seller, BagSlot, Pieces).ConfigureAwait(false);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        var part = seller.PersistenceContext.CreateNew<Item>();
        part.Definition = this.Potion;
        part.Durability = 2;
        part.SetStorePrice(new ShopPrice(1000));
        stack.Durability -= 2;
        Assert.That(await seller.ShopStorage!.AddItemAsync(StoreSlot, part).ConfigureAwait(false), Is.True);
        seller.ShopStorage.StoreOpen = true;
        await seller.AddObserverAsync(buyer).ConfigureAwait(false);

        await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);

        await this.AssertPiecesAsync(seller, Pieces - 2).ConfigureAwait(false);
        await this.AssertPiecesAsync(buyer, 2).ConfigureAwait(false);
    }

    /// <summary>A player who can't be saved drops nothing: no item lies on the ground, and the database keeps all pieces for the next login.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APlayerWhoCannotBeSavedDropsNothingAsync()
    {
        var player = await this.EnterMapAsync("test2").ConfigureAwait(false);
        await this.AddPotionsAsync(player, BagSlot, Pieces).ConfigureAwait(false);
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        player.DisableSavesForTests();

        await new DropItemAction().DropItemAsync(player, BagSlot, player.Position).ConfigureAwait(false);

        Assert.That(player.CurrentMap!.GetDropsInRange(player.Position, 10).OfType<DroppedItem>(), Is.Empty);
        await this.AssertPiecesAsync(player, Pieces).ConfigureAwait(false);
    }

    /// <summary>Opening one box of a stack uses up one box, the others stay in the bag and in the database.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task OpeningABoxOfAStackTakesOnePieceAsync()
    {
        var player = await this.EnterMapAsync("test3").ConfigureAwait(false);
        RegisterBoxes(player);
        var limitBefore = HNMO.DataModel.ItemExtensions.StackLimit;
        HNMO.DataModel.ItemExtensions.StackLimit = _ => 10;
        ItemDropItemGroup? content = null;
        try
        {
            var box = await this.AddPotionsAsync(player, BagSlot, Pieces).ConfigureAwait(false);
            content = AddContent(box, 0);

            await new DropItemAction().DropItemAsync(player, BagSlot, player.Position).ConfigureAwait(false);

            Assert.That(player.Inventory!.GetItem(BagSlot), Is.SameAs(box));
            Assert.That(box.Durability, Is.EqualTo(Pieces - 1));
            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
            await this.AssertPiecesAsync(player, Pieces - 1).ConfigureAwait(false);

            await new DropItemAction().DropItemAsync(player, BagSlot, player.Position).ConfigureAwait(false);
            await new DropItemAction().DropItemAsync(player, BagSlot, player.Position).ConfigureAwait(false);

            Assert.That(player.Inventory.GetItem(BagSlot), Is.Null);
            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
            await this.AssertPiecesAsync(player, 0).ConfigureAwait(false);
        }
        finally
        {
            HNMO.DataModel.ItemExtensions.StackLimit = limitBefore;
            this.RemoveContent(content);
        }
    }

    /// <summary>An item which is a box only at another level falls to the ground, and it can be picked up again.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AnItemWithoutContentAtItsLevelIsDroppedAsync()
    {
        var player = await this.EnterMapAsync("test4").ConfigureAwait(false);
        RegisterBoxes(player);
        var item = await this.AddPotionsAsync(player, BagSlot, Pieces).ConfigureAwait(false);
        var content = AddContent(item, 5);
        try
        {
            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);

            var drop = await DropAsync(player, BagSlot).ConfigureAwait(false);
            var (success, _) = await drop.TryPickUpByAsync(player).ConfigureAwait(false);

            Assert.That(success, Is.True);
            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
            await this.AssertPiecesAsync(player, Pieces).ConfigureAwait(false);
        }
        finally
        {
            this.RemoveContent(content);
        }
    }

    private static void RegisterBoxes(Player player)
    {
        if (!player.GameContext.PlugInManager.GetActivePlugInsOf<IItemDropPlugIn>().OfType<ItemBoxDroppedPlugIn>().Any())
        {
            player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IItemDropPlugIn>(new ItemBoxDroppedPlugIn());
        }
    }

    // The item is a box at this level only. The content isn't stored, it's only known to this configuration.
    private static ItemDropItemGroup AddContent(Item box, byte level)
    {
        var content = new HNMO.Persistence.EntityFramework.Model.ItemDropItemGroup();
        content.SourceItemLevel = level;
        content.Chance = 1;
        box.Definition!.DropItems.Add(content);
        return content;
    }

    private void RemoveContent(ItemDropItemGroup? content)
    {
        if (content is not null)
        {
            this.Potion.DropItems.Remove(content);
        }
    }

    private static NonPlayerCharacter CreateNpc(NpcWindow window)
    {
        var definition = new Mock<MonsterDefinition>();
        definition.SetupAllProperties();
        definition.Setup(d => d.ItemCraftings).Returns(window == NpcWindow.ChaosMachine ? new List<ItemCrafting> { new() } : new List<ItemCrafting>());
        definition.Object.NpcWindow = window;
        return new NonPlayerCharacter(null!, definition.Object, null!);
    }

    private static async Task ChangeMapAsync(Player player, bool isRespawn)
    {
        var gate = player.SelectedCharacter!.CurrentMap!.ExitGates.First(g => g.IsSpawnGate);
        if (isRespawn)
        {
            await player.RespawnAtAsync(gate).ConfigureAwait(false);
        }
        else
        {
            await player.WarpToAsync(gate).ConfigureAwait(false);
        }

        if (player.CurrentMap is null)
        {
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }

        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    private static async Task<DroppedItem> DropAsync(Player player, byte slot)
    {
        var item = player.Inventory!.GetItem(slot)!;
        await new DropItemAction().DropItemAsync(player, slot, player.Position).ConfigureAwait(false);
        var drop = Enumerable.Range(0, ushort.MaxValue).Select(i => player.CurrentMap!.GetDrop((ushort)i)).OfType<DroppedItem>().First(d => ReferenceEquals(d.Item, item));
        return drop;
    }

    private async Task<Player> EnterMapAsync(string login)
    {
        var player = await this.LoadAsync(login).ConfigureAwait(false);
        if (player.CurrentMap is null)
        {
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }

        return player;
    }

    private async Task<Item> AddPotionsAsync(Player player, byte slot, int pieces)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = this.Potion;
        item.Durability = pieces;
        Assert.That(await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        return item;
    }

    // The row of an item of the player is gone, so each save of the player is refused by the database.
    private async Task BreakSavesAsync(Player player)
    {
        var lost = await this.AddPotionsAsync(player, OtherBagSlot, 1).ConfigureAwait(false);
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        await ExecuteAsync(this.DatabaseConnection, $"DELETE FROM data.\"Item\" WHERE \"Id\" = '{lost.GetId()}'").ConfigureAwait(false);
        lost.Durability = 2;
        Assert.That(async () => await player.SaveProgressAsync().ConfigureAwait(false), Throws.InstanceOf<PersistenceConflictException>());
    }

    private async Task<(ItemStorage Inventory, ItemStorage? Vault)> ReadAsync(Player player)
    {
        using var context = this.ContextProvider.CreateNewPlayerContext(this.Configuration);
        var account = (await context.GetAccountByLoginNameAsync(player.Account!.LoginName).ConfigureAwait(false))!;
        return (account.Characters.OrderBy(c => c.Name, StringComparer.Ordinal).First().Inventory!, account.Vault);
    }

    private async Task AssertPiecesAsync(Player player, int expected)
    {
        var (inventory, _) = await this.ReadAsync(player).ConfigureAwait(false);
        Assert.That(inventory.Items.Sum(i => (int)i.Durability), Is.EqualTo(expected));
    }
}

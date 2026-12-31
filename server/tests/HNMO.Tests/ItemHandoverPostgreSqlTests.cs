// <copyright file="ItemHandoverPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Diagnostics;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.Trade;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;

/// <summary>
/// Items which change their owner in a trade or a personal store, against a real PostgreSQL database: items and changes
/// which their owner didn't save yet are written with the handover, and when it isn't written, both players go on with
/// what they had and can still save.
/// Needs <c>HNMO_TEST_POSTGRES</c> (see <see cref="PlayerPostgreSqlTestBase"/>).
/// </summary>
[TestFixture]
[NonParallelizable]
internal class ItemHandoverPostgreSqlTests : PlayerPostgreSqlTestBase
{
    private const byte JewelGroup = 14;
    private const short JewelOfBless = 13;
    private const byte BagSlot = 20;
    private const int Price = 30_000;
    private static readonly byte StoreSlot = InventoryConstants.FirstStoreItemSlotIndex;

    /// <summary>Lets the database accept receipts again.</summary>
    /// <returns>A task.</returns>
    [TearDown]
    public async Task AcceptReceiptsAsync()
    {
        if (this.HasDatabase)
        {
            await ExecuteAsync(this.DatabaseConnection, "DROP TRIGGER IF EXISTS refuse_receipt ON data.\"AssetOperation\"").ConfigureAwait(false);
        }
    }

    /// <summary>An item which its owner never saved (with an option) is written by the trade.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ATradedItemWhichWasNeverSavedIsWrittenAsync()
    {
        var (giver, taker) = await this.OpenTradeAsync("test0", "test1").ConfigureAwait(false);
        var item = this.CreateItemWithOption(giver);
        Assert.That(await giver.TemporaryStorage!.AddItemAsync(0, item).ConfigureAwait(false), Is.True);
        await OfferMoneyAsync(taker, Price).ConfigureAwait(false);

        await FinishTradeAsync(giver, taker).ConfigureAwait(false);

        Assert.That(taker.Inventory!.Items, Does.Contain(item), "the taker has the item");
        await this.AssertSavedAsync(taker, StartMoney - Price, item).ConfigureAwait(false);
        await this.AssertSavedAsync(giver, StartMoney + Price).ConfigureAwait(false);
        await AssertBothCanSaveAsync(giver, taker).ConfigureAwait(false);
        await this.AssertSavedAsync(taker, StartMoney - Price, item).ConfigureAwait(false);
        await this.AssertSavedAsync(giver, StartMoney + Price).ConfigureAwait(false);
    }

    /// <summary>A change of an item which its owner didn't save yet is written by the trade.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AChangeWhichWasNotSavedYetIsWrittenByTheTradeAsync()
    {
        var giver = await this.LoadAsync("test2").ConfigureAwait(false);
        var taker = await this.LoadAsync("test3").ConfigureAwait(false);
        var item = this.CreateItemWithOption(giver);
        Assert.That(await giver.Inventory!.AddItemAsync(BagSlot, item).ConfigureAwait(false), Is.True);
        await OpenTradeAsync(giver, taker).ConfigureAwait(false);
        item.Durability = 7;
        item.ItemOptions.Single().Level = 3;
        await OfferItemAsync(giver, item).ConfigureAwait(false);

        await FinishTradeAsync(giver, taker).ConfigureAwait(false);

        var saved = await this.AssertSavedAsync(taker, StartMoney, item).ConfigureAwait(false);
        Assert.That(saved!.Durability, Is.EqualTo(7));
        Assert.That(saved.ItemOptions.Single().Level, Is.EqualTo(3));
        await AssertBothCanSaveAsync(giver, taker).ConfigureAwait(false);
    }

    /// <summary>
    /// The database refuses the trade: memory and database go back to what both had, and both can still save, also the
    /// item which was never saved before.
    /// </summary>
    /// <param name="errorCode">The error code of the database: a rejected change, or any other error.</param>
    /// <param name="giverLogin">The account which gives the item.</param>
    /// <param name="takerLogin">The account which gives the money.</param>
    /// <returns>A task.</returns>
    [TestCase("23514", "test4", "test5")]
    [TestCase("P0001", "test6", "test7")]
    public async Task ATradeWhichIsNotWrittenGoesBackCompletelyAsync(string errorCode, string giverLogin, string takerLogin)
    {
        var (giver, taker) = await this.OpenTradeAsync(giverLogin, takerLogin).ConfigureAwait(false);
        var item = this.CreateItemWithOption(giver);
        Assert.That(await giver.Inventory!.AddItemAsync(BagSlot, item).ConfigureAwait(false), Is.True);
        giver.BackupInventory = new BackupItemStorage(giver.Inventory.ItemStorage);
        await OfferItemAsync(giver, item).ConfigureAwait(false);
        await OfferMoneyAsync(taker, Price).ConfigureAwait(false);
        await this.RefuseReceiptsAsync(errorCode).ConfigureAwait(false);

        await FinishTradeAsync(giver, taker).ConfigureAwait(false);

        Assert.That(giver.Inventory.GetItem(BagSlot), Is.SameAs(item), "the item is back in its slot");
        Assert.That(taker.Inventory!.Items, Does.Not.Contain(item));
        Assert.That(giver.Money, Is.EqualTo(StartMoney));
        Assert.That(taker.Money, Is.EqualTo(StartMoney));
        await this.AssertSavedAsync(giver, StartMoney).ConfigureAwait(false);
        await this.AssertSavedAsync(taker, StartMoney).ConfigureAwait(false);

        await AssertBothCanSaveAsync(giver, taker).ConfigureAwait(false);
        await this.AssertSavedAsync(giver, StartMoney, item).ConfigureAwait(false);
        await this.AssertSavedAsync(taker, StartMoney).ConfigureAwait(false);
    }

    /// <summary>The database refuses a trade in which both give an item: each gets the own item back, and both can still save.</summary>
    /// <param name="isSavedBefore">If set to <c>true</c>, the items were saved before the trade.</param>
    /// <returns>A task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ATradeOfTwoItemsWhichIsNotWrittenGoesBackCompletelyAsync(bool isSavedBefore)
    {
        var (first, second) = await this.OpenTradeAsync("test4", "test5").ConfigureAwait(false);
        var items = new Dictionary<Player, Item>();
        foreach (var player in new[] { first, second })
        {
            var item = this.CreateItemWithOption(player);
            Assert.That(await player.Inventory!.AddItemAsync(BagSlot, item).ConfigureAwait(false), Is.True);
            player.BackupInventory = new BackupItemStorage(player.Inventory.ItemStorage);
            items.Add(player, item);
        }

        if (isSavedBefore)
        {
            await AssertBothCanSaveAsync(first, second).ConfigureAwait(false);
        }

        await OfferItemAsync(first, items[first]).ConfigureAwait(false);
        await OfferItemAsync(second, items[second]).ConfigureAwait(false);
        await this.RefuseReceiptsAsync("23514").ConfigureAwait(false);

        await FinishTradeAsync(first, second).ConfigureAwait(false);

        foreach (var (player, item) in items)
        {
            Assert.That(player.Inventory!.Items, Is.EqualTo(new[] { item }), "the own item is back");
            AssertTracked(player, item, items.Values.Single(i => !ReferenceEquals(i, item)), isSavedBefore);
        }

        await AssertBothCanSaveAsync(first, second).ConfigureAwait(false);
        await this.AssertSavedAsync(first, StartMoney, items[first]).ConfigureAwait(false);
        await this.AssertSavedAsync(second, StartMoney, items[second]).ConfigureAwait(false);
    }

    /// <summary>
    /// A cancelled trade, and one which a player leaves, write what both really have: the offer is back, and money and
    /// items which came or went in the meantime are kept as they are.
    /// </summary>
    /// <param name="isLeaving">If set to <c>true</c>, the giver leaves the game instead of cancelling.</param>
    /// <returns>A task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ACancelledTradeWritesTheOfferAndWhatChangedMeanwhileAsync(bool isLeaving)
    {
        var giver = await this.LoadAsync("test0").ConfigureAwait(false);
        var taker = await this.LoadAsync("test1").ConfigureAwait(false);
        var offered = this.CreateItemWithOption(giver);
        var usedUp = await this.AddJewelAsync(giver).ConfigureAwait(false);
        Assert.That(await giver.Inventory!.AddItemAsync(BagSlot + 1, offered).ConfigureAwait(false), Is.True);
        var offeredSlot = offered.ItemSlot;
        var giverName = giver.Name;
        await OpenTradeAsync(giver, taker).ConfigureAwait(false);
        await OfferItemAsync(giver, offered).ConfigureAwait(false);
        await OfferMoneyAsync(giver, Price).ConfigureAwait(false);
        await OfferMoneyAsync(taker, Price).ConfigureAwait(false);

        await giver.Inventory.RemoveItemAsync(usedUp).ConfigureAwait(false);
        await giver.PersistenceContext.DeleteAsync(usedUp).ConfigureAwait(false);
        Assert.That(giver.TryAddMoney(500), Is.True);
        Assert.That(giver.TryRemoveMoney(200), Is.True);
        var reward = await this.AddJewelAsync(taker).ConfigureAwait(false);

        if (isLeaving)
        {
            await giver.DisconnectAsync().ConfigureAwait(false);
        }
        else
        {
            await new TradeCancelAction().CancelTradeAsync(giver).ConfigureAwait(false);
            Assert.That(await giver.SaveProgressAsync().ConfigureAwait(false), Is.True);
        }

        Assert.That(await taker.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(offered.ItemSlot, Is.EqualTo(offeredSlot));
        await this.AssertSavedAsync(taker, StartMoney, reward).ConfigureAwait(false);
        await this.AssertSavedAsync(giver, StartMoney + 300, offered, giverName).ConfigureAwait(false);
    }

    /// <summary>The trade is written, but the answer of the database gets lost: the trade counts as finished on both sides.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ATradeWhoseAnswerIsLostIsFinishedAsync()
    {
        var (giver, taker) = await this.OpenTradeAsync("test8", "test9").ConfigureAwait(false);
        var item = this.CreateItemWithOption(giver);
        Assert.That(await giver.TemporaryStorage!.AddItemAsync(0, item).ConfigureAwait(false), Is.True);
        await OfferMoneyAsync(taker, Price).ConfigureAwait(false);

        using (var lostAnswer = new LostCommitAnswer())
        {
            await FinishTradeAsync(giver, taker).ConfigureAwait(false);
            Assert.That(lostAnswer.IsDone, Is.True, "the answer of the commit got lost");
        }

        Assert.That(taker.Inventory!.Items, Does.Contain(item));
        Assert.That(giver.Inventory!.Items, Does.Not.Contain(item));
        Assert.That(giver.Money, Is.EqualTo(StartMoney + Price));
        Assert.That(taker.Money, Is.EqualTo(StartMoney - Price));
        await AssertBothCanSaveAsync(giver, taker).ConfigureAwait(false);
        await this.AssertSavedAsync(taker, StartMoney - Price, item).ConfigureAwait(false);
        await this.AssertSavedAsync(giver, StartMoney + Price).ConfigureAwait(false);
    }

    /// <summary>An item of a personal store which the seller never saved is written by the sale.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ASoldItemWhichWasNeverSavedIsWrittenAsync()
    {
        var (seller, buyer, item) = await this.OpenStoreAsync("test0", "test1", new ShopPrice(Price)).ConfigureAwait(false);

        await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);

        Assert.That(buyer.Inventory!.Items, Does.Contain(item), "the buyer has the item");
        await this.AssertSavedAsync(buyer, StartMoney - Price, item).ConfigureAwait(false);
        await this.AssertSavedAsync(seller, StartMoney + Price).ConfigureAwait(false);
        await AssertBothCanSaveAsync(seller, buyer).ConfigureAwait(false);
        await this.AssertSavedAsync(buyer, StartMoney - Price, item).ConfigureAwait(false);
    }

    /// <summary>The database refuses the sale: the item goes back into the store and both can still save.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ASaleWhichIsNotWrittenGoesBackCompletelyAsync()
    {
        var (seller, buyer, item) = await this.OpenStoreAsync("test2", "test3", new ShopPrice(Price)).ConfigureAwait(false);
        await this.RefuseReceiptsAsync("23514").ConfigureAwait(false);

        await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);

        Mock.Get(buyer.ViewPlugIns.GetPlugIn<IPlayerShopBuyRequestResultPlugIn>()!).Verify(v => v.ShowResultAsync(seller, ItemBuyResult.Undefined, null), Times.Once, "the sale was tried and refused");
        Assert.That(seller.ShopStorage!.GetItem(StoreSlot), Is.SameAs(item));
        Assert.That(buyer.Inventory!.Items, Does.Not.Contain(item));
        Assert.That(seller.Money, Is.EqualTo(StartMoney));
        Assert.That(buyer.Money, Is.EqualTo(StartMoney));
        await AssertBothCanSaveAsync(seller, buyer).ConfigureAwait(false);
        await this.AssertSavedAsync(seller, StartMoney, item).ConfigureAwait(false);
        await this.AssertSavedAsync(buyer, StartMoney).ConfigureAwait(false);
    }

    /// <summary>The sale is written, but the answer of the database gets lost: the sale counts as finished on both sides.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ASaleWhoseAnswerIsLostIsFinishedAsync()
    {
        var (seller, buyer, item) = await this.OpenStoreAsync("test4", "test5", new ShopPrice(Price)).ConfigureAwait(false);

        using (var lostAnswer = new LostCommitAnswer())
        {
            await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);
            Assert.That(lostAnswer.IsDone, Is.True, "the answer of the commit got lost");
        }

        Assert.That(buyer.Inventory!.Items, Does.Contain(item));
        Assert.That(seller.ShopStorage!.GetItem(StoreSlot), Is.Null);
        await AssertBothCanSaveAsync(seller, buyer).ConfigureAwait(false);
        await this.AssertSavedAsync(buyer, StartMoney - Price, item).ConfigureAwait(false);
        await this.AssertSavedAsync(seller, StartMoney + Price).ConfigureAwait(false);
    }

    /// <summary>The sold item and the jewels which pay it were never saved: the sale writes both.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ASalePaidWithJewelsWhichWereNeverSavedIsWrittenAsync()
    {
        var (seller, buyer, item) = await this.OpenStoreAsync("test6", "test7", new ShopPrice(1, this.Bless)).ConfigureAwait(false);
        var jewel = await this.AddJewelAsync(buyer).ConfigureAwait(false);

        await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);

        Assert.That(buyer.Inventory!.Items, Does.Contain(item));
        Assert.That(seller.Inventory!.Items, Does.Contain(jewel));
        await this.AssertSavedAsync(buyer, StartMoney, item).ConfigureAwait(false);
        await this.AssertSavedAsync(seller, StartMoney, jewel).ConfigureAwait(false);
        await AssertBothCanSaveAsync(seller, buyer).ConfigureAwait(false);
        await this.AssertSavedAsync(buyer, StartMoney, item).ConfigureAwait(false);
        await this.AssertSavedAsync(seller, StartMoney, jewel).ConfigureAwait(false);
    }

    /// <summary>The database refuses a sale which is paid with jewels: the item and the jewels go back, and both can still save.</summary>
    /// <param name="isSavedBefore">If set to <c>true</c>, the item and the jewels were saved before the sale.</param>
    /// <returns>A task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ASalePaidWithJewelsWhichIsNotWrittenGoesBackCompletelyAsync(bool isSavedBefore)
    {
        var (seller, buyer, item) = await this.OpenStoreAsync("test8", "test9", new ShopPrice(1, this.Bless)).ConfigureAwait(false);
        var jewel = await this.AddJewelAsync(buyer).ConfigureAwait(false);
        if (isSavedBefore)
        {
            await AssertBothCanSaveAsync(seller, buyer).ConfigureAwait(false);
        }

        await this.RefuseReceiptsAsync("23514").ConfigureAwait(false);
        await ExecuteAsync(this.DatabaseConnection, $"""
            CREATE OR REPLACE FUNCTION data.refuse_item() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'refused by the test' USING ERRCODE = '23514'; END $$;
            CREATE TRIGGER refuse_item BEFORE INSERT OR UPDATE ON data."Item" FOR EACH ROW EXECUTE FUNCTION data.refuse_item();
            """).ConfigureAwait(false);
        try
        {
            await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);
        }
        finally
        {
            await ExecuteAsync(this.DatabaseConnection, "DROP TRIGGER refuse_item ON data.\"Item\"").ConfigureAwait(false);
        }

        Mock.Get(buyer.ViewPlugIns.GetPlugIn<IPlayerShopBuyRequestResultPlugIn>()!).Verify(v => v.ShowResultAsync(seller, ItemBuyResult.Undefined, null), Times.Once, "the sale was tried and refused");
        Assert.That(seller.ShopStorage!.GetItem(StoreSlot), Is.SameAs(item));
        Assert.That(item.GetStorePrice()?.Kind, Is.EqualTo(ShopPriceKind.Item), "with its price");
        Assert.That(buyer.Inventory!.GetItem(BagSlot), Is.SameAs(jewel));
        AssertTracked(seller, item, jewel, isSavedBefore);
        AssertTracked(buyer, jewel, item, isSavedBefore);
        await AssertBothCanSaveAsync(seller, buyer).ConfigureAwait(false);
        await this.AssertSavedAsync(seller, StartMoney, item).ConfigureAwait(false);
        await this.AssertSavedAsync(buyer, StartMoney, jewel).ConfigureAwait(false);
    }

    private static async Task OpenTradeAsync(Player giver, Player taker)
    {
        Assert.That(await new TradeRequestAction().RequestTradeAsync(giver, taker).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(taker, true).ConfigureAwait(false);
        Assert.That(giver.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        Assert.That(taker.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
    }

    private static async Task OfferItemAsync(Player giver, Item item)
    {
        await giver.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
        Assert.That(await giver.TemporaryStorage!.AddItemAsync(0, item).ConfigureAwait(false), Is.True);
    }

    private static ValueTask OfferMoneyAsync(Player player, uint amount) => new TradeMoneyAction().TradeMoneyAsync(player, amount);

    private static async Task FinishTradeAsync(Player giver, Player taker)
    {
        var action = new TradeButtonAction();
        await action.TradeButtonChangedAsync(giver, TradeButtonState.Checked).ConfigureAwait(false);
        await action.TradeButtonChangedAsync(taker, TradeButtonState.Checked).ConfigureAwait(false);
        Assert.That(giver.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        Assert.That(taker.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    private static async Task AssertBothCanSaveAsync(Player first, Player second)
    {
        Assert.That(await first.SaveProgressAsync().ConfigureAwait(false), Is.True, "the first player can save");
        Assert.That(await second.SaveProgressAsync().ConfigureAwait(false), Is.True, "the second player can save");
    }

    // The context of the player tracks the own item, as a new or an existing row, and not the one of the other player.
    private static void AssertTracked(Player player, Item ownItem, Item foreignItem, bool isSavedBefore)
    {
        var entries = ((EntityFrameworkContextBase)player.PersistenceContext).Context.ChangeTracker.Entries().ToList();
        Assert.That(entries.Any(e => ReferenceEquals(e.Entity, foreignItem)), Is.False, $"{player.Name} doesn't track the item of the other player");
        var state = entries.Single(e => ReferenceEquals(e.Entity, ownItem)).State;
        Assert.That(state == EntityState.Added, Is.EqualTo(!isSavedBefore), $"the state of the item of {player.Name}: {state}");
    }

    private ItemDefinition Bless => this.Configuration.Items.First(d => d.Group == JewelGroup && d.Number == JewelOfBless);

    private async Task<Item> AddJewelAsync(Player player)
    {
        var jewel = player.PersistenceContext.CreateNew<Item>();
        jewel.Definition = this.Bless;
        jewel.Durability = 1;
        Assert.That(await player.Inventory!.AddItemAsync(BagSlot, jewel).ConfigureAwait(false), Is.True);
        return jewel;
    }

    private Task RefuseReceiptsAsync(string errorCode) => ExecuteAsync(this.DatabaseConnection, $"""
        CREATE OR REPLACE FUNCTION data.refuse_receipt() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'refused by the test' USING ERRCODE = '{errorCode}'; END $$;
        CREATE TRIGGER refuse_receipt BEFORE INSERT ON data."AssetOperation" FOR EACH ROW EXECUTE FUNCTION data.refuse_receipt();
        """);

    // Reads with a context of its own: the money of the character, and that it owns exactly the expected item (or none).
    private async Task<Item?> AssertSavedAsync(Player player, int expectedMoney, Item? expectedItem = null, string? characterName = null)
    {
        using var context = this.ContextProvider.CreateNewPlayerContext(this.Configuration);
        var inventory = (await context.GetAccountByLoginNameAsync(player.Account!.LoginName).ConfigureAwait(false))!.Characters.Single(c => c.Name == (characterName ?? player.Name)).Inventory!;
        Assert.That(inventory.Money, Is.EqualTo(expectedMoney), $"the saved money of {player.Name}");
        Assert.That(inventory.Items.Select(i => i.GetId()), expectedItem is null ? Is.Empty : Is.EqualTo(new[] { expectedItem.GetId() }), $"the saved items of {player.Name}");
        var saved = inventory.Items.SingleOrDefault();
        if (expectedItem is not null)
        {
            Assert.That(saved!.Definition?.GetId(), Is.EqualTo(expectedItem.Definition!.GetId()));
            Assert.That(saved.ItemSlot, Is.EqualTo(expectedItem.ItemSlot));
            Assert.That(saved.ItemOptions.Select(o => o.GetId()), Is.EqualTo(expectedItem.ItemOptions.Select(o => o.GetId())), "with its option");
        }

        return saved;
    }

    private async Task<(Player Giver, Player Taker)> OpenTradeAsync(string giverLogin, string takerLogin)
    {
        var giver = await this.LoadAsync(giverLogin).ConfigureAwait(false);
        var taker = await this.LoadAsync(takerLogin).ConfigureAwait(false);
        await OpenTradeAsync(giver, taker).ConfigureAwait(false);
        return (giver, taker);
    }

    // The seller has an open store with an item which was never saved; the buyer sees the store.
    private async Task<(Player Seller, Player Buyer, Item Item)> OpenStoreAsync(string sellerLogin, string buyerLogin, ShopPrice price)
    {
        var seller = await this.LoadAsync(sellerLogin).ConfigureAwait(false);
        var buyer = await this.LoadAsync(buyerLogin).ConfigureAwait(false);
        if (price.Kind == ShopPriceKind.Item)
        {
            foreach (var player in new[] { seller, buyer })
            {
                var configuration = new PlayerShopCurrenciesConfiguration();
                configuration.PriceItems.Add(price.PriceItem!);
                if (player.GameContext.FeaturePlugIns.GetPlugIn<PlayerShopCurrenciesFeaturePlugIn>() is { } plugIn)
                {
                    plugIn.Configuration = configuration;
                }
                else
                {
                    player.GameContext.FeaturePlugIns.AddPlugIn(new PlayerShopCurrenciesFeaturePlugIn { Configuration = configuration }, true);
                }

                Assert.That(ShopPrices.IsAllowed(player.GameContext, price), Is.True);
            }
        }

        var item = this.CreateItemWithOption(seller);
        item.SetStorePrice(price);
        Assert.That(await seller.ShopStorage!.AddItemAsync(StoreSlot, item).ConfigureAwait(false), Is.True);
        seller.ShopStorage.StoreOpen = true;
        await seller.AddObserverAsync(buyer).ConfigureAwait(false);
        return (seller, buyer, item);
    }

    /// <summary>Loses the answer of the next commit: the transaction is committed, but its caller gets an exception.</summary>
    private sealed class LostCommitAnswer : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly List<IDisposable> _subscriptions = [];
        private int _isDone;
        private int _hasReceipt;

        public LostCommitAnswer() => this._subscriptions.Add(DiagnosticListener.AllListeners.Subscribe(this));

        public bool IsDone => Volatile.Read(ref this._isDone) != 0;

        public void Dispose() => this._subscriptions.ForEach(s => s.Dispose());

        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void OnNext(DiagnosticListener value)
        {
            if (value.Name == DbLoggerCategory.Name)
            {
                this._subscriptions.Add(value.Subscribe(this));
            }
        }

        public void OnNext(KeyValuePair<string, object?> value)
        {
            // Only the commit which writes the receipt: both sides are saved before a sale, too.
            if (value.Value is CommandEventData data && data.Command.CommandText.Contains("INSERT INTO data.\"AssetOperation\"", StringComparison.Ordinal))
            {
                Volatile.Write(ref this._hasReceipt, 1);
            }

            if (value.Key == RelationalEventId.TransactionCommitted.Name && Volatile.Read(ref this._hasReceipt) != 0 && Interlocked.Exchange(ref this._isDone, 1) == 0)
            {
                throw new TimeoutException("The answer of the commit got lost.");
            }
        }
    }
}

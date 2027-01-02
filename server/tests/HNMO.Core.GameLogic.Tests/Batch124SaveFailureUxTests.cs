// <copyright file="Batch124SaveFailureUxTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Messenger;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.GameLogic.Views.Trade;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Verifies Batch 124 atomic letter fee persistence and bilingual save-failure UX messages
/// for trade, personal store purchase, and friend request actions.
/// </summary>
[TestFixture]
internal sealed class Batch124SaveFailureUxTests : ActionTestBase
{
    private const int HighMaxMoney = 2_000_000_000;
    private const int LetterPrice = 200;
    private const int InitialSenderZen = 1_000;
    private const int TraderAZen = 10_000;
    private const int TraderBZen = 20_000;
    private const int TradeZenOffer = 500;
    private const int SellerZen = 5_000;
    private const int BuyerZen = 15_000;
    private const int StorePrice = 1_500;
    private static readonly byte StoreSlot = InventoryConstants.FirstStoreItemSlotIndex;

    /// <summary>
    /// When saving a letter together with the sender's Zen deduction fails,
    /// <see cref="LetterSendAction.SendLetterAsync"/> refunds the fee, leaves no persisted letter,
    /// does not forward the letter, and returns <c>TryAgain</c>.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LetterSendActionWithFailedSaveRefundsZenAndSendsTryAgainAsync()
    {
        var store = new SharedCopyOnSaveStore();
        var world = new PlayerWorld { PersistenceContextProvider = store.Provider };
        world.Configuration.MaximumInventoryMoney = HighMaxMoney;
        world.Configuration.LetterSendPrice = LetterPrice;
        world.Configuration.MaximumLetters = 5;

        await SeedAccountAndCharacterAsync(world, "Friend", isBot: false).ConfigureAwait(false);

        var senderChar = world.Character();
        senderChar.Id = Guid.NewGuid();
        senderChar.Name = "LetterSender";
        senderChar.Inventory!.Money = InitialSenderZen;
        store.SeedCharacter(senderChar);

        var liveSender = store.LoadCharacter(senderChar.Id, world.Configuration);
        var (sender, views) = await world.EnterAsync(liveSender).ConfigureAwait(false);
        await using var senderScope = sender.ConfigureAwait(false);
        store.WatchPlayer(sender);

        views.TakeLog();
        world.Servers.TakeLog();
        store.FailNextSave();

        await new LetterSendAction().SendLetterAsync(sender, "Friend", "hello", "subject", 5, 6, 70000).ConfigureAwait(false);

        var log = views.TakeLog();
        var serverLog = world.Servers.TakeLog();
        using var verifyContext = world.PersistenceContextProvider.CreateNewPlayerContext(world.Configuration);
        var persistedLetters = await verifyContext.GetAsync<LetterHeader>().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(sender.Money, Is.EqualTo(InitialSenderZen), "Sender Zen must be refunded when saving the letter fails.");
            Assert.That(store.CompletedSaves, Is.EqualTo(0), "Failed save must not commit.");
            Assert.That(persistedLetters, Is.Empty, "No letter should remain persisted after a failed save.");
            Assert.That(serverLog.Any(x => x.StartsWith("ForwardLetterAsync", StringComparison.Ordinal)), Is.False, "Letter must not be forwarded when save fails.");
            Assert.That(log, Does.Contain("letter 70000 TryAgain"));
            Assert.That(log, Does.Contain("BlueNormal: The letter couldn't be sent."));
        });
    }

    /// <summary>
    /// When a trade save returns <see cref="TradeSaveResult.NotSaved"/>,
    /// <see cref="TradeButtonAction.TradeButtonChangedAsync"/> sends a clear message to both players
    /// and rolls back both sides' items and Zen.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TradeButtonActionOnNotSavedShowsMessageAndRollsBackBothSidesAsync()
    {
        var store = new SharedCopyOnSaveStore();
        var world = new PlayerWorld { PersistenceContextProvider = store.Provider };
        world.Configuration.MaximumInventoryMoney = HighMaxMoney;

        var kind = ModelBuilder.Definition();
        (kind.Width, kind.Height, kind.Name, kind.Value) = (1, 1, "TradeGem", 0);
        kind.QualifiedCharacters.Add(world.Class);
        world.Configuration.Items.Add(kind);

        var charA = world.Character();
        charA.Id = Guid.NewGuid();
        charA.Name = "TraderA";
        charA.Inventory!.Money = TraderAZen;
        var itemA = CreateUniqueItem(kind, Bag);
        var serialA = itemA.Serial!.Value;
        charA.Inventory.Items.Add(itemA);
        store.SeedCharacter(charA);

        var charB = world.Character();
        charB.Id = Guid.NewGuid();
        charB.Name = "TraderB";
        charB.Inventory!.Money = TraderBZen;
        var itemB = CreateUniqueItem(kind, Bag);
        var serialB = itemB.Serial!.Value;
        charB.Inventory.Items.Add(itemB);
        store.SeedCharacter(charB);

        var (playerA, viewsA) = await world.EnterAsync(store.LoadCharacter(charA.Id, world.Configuration)).ConfigureAwait(false);
        await using var scopeA = playerA.ConfigureAwait(false);
        var (playerB, viewsB) = await world.EnterAsync(store.LoadCharacter(charB.Id, world.Configuration)).ConfigureAwait(false);
        await using var scopeB = playerB.ConfigureAwait(false);
        store.WatchPlayer(playerA);
        store.WatchPlayer(playerB);

        Assert.That(await new TradeRequestAction().RequestTradeAsync(playerA, playerB).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(playerB, true).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(playerA, Bag, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(playerB, Bag, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
        await new TradeMoneyAction().TradeMoneyAsync(playerA, TradeZenOffer).ConfigureAwait(false);

        viewsA.TakeLog();
        viewsB.TakeLog();
        store.FailNextSave();

        var buttonAction = new TradeButtonAction();
        await buttonAction.TradeButtonChangedAsync(playerA, TradeButtonState.Checked).ConfigureAwait(false);
        await buttonAction.TradeButtonChangedAsync(playerB, TradeButtonState.Checked).ConfigureAwait(false);

        var logA = viewsA.TakeLog();
        var logB = viewsB.TakeLog();
        Assert.Multiple(() =>
        {
            Assert.That(store.CompletedTrades, Is.EqualTo(0), "Failed trade save must not commit.");
            Assert.That(logA.Any(x => x.Contains("Trade couldn't be saved. Nothing was exchanged.", StringComparison.Ordinal)), Is.True, $"TraderA missing error message. Log: [{string.Join(" | ", logA)}]");
            Assert.That(logB.Any(x => x.Contains("Trade couldn't be saved. Nothing was exchanged.", StringComparison.Ordinal)), Is.True, $"TraderB missing error message. Log: [{string.Join(" | ", logB)}]");
            Assert.That(playerA.Money, Is.EqualTo(TraderAZen), "TraderA Zen must be restored.");
            Assert.That(playerB.Money, Is.EqualTo(TraderBZen), "TraderB Zen must be restored.");
            Assert.That(playerA.Inventory!.Items.Any(i => i.Serial == serialA), Is.True, "TraderA must keep original item.");
            Assert.That(playerB.Inventory!.Items.Any(i => i.Serial == serialB), Is.True, "TraderB must keep original item.");
        });
    }

    /// <summary>
    /// When a personal store purchase save returns <see cref="TradeSaveResult.NotSaved"/>,
    /// <see cref="BuyRequestAction.BuyItemAsync"/> sends a clear message to both buyer and seller
    /// and rolls back both sides' item and Zen.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BuyRequestActionOnNotSavedShowsMessageAndRollsBackBothSidesAsync()
    {
        var store = new SharedCopyOnSaveStore();
        var world = new PlayerWorld { PersistenceContextProvider = store.Provider };
        world.Configuration.MaximumInventoryMoney = HighMaxMoney;
        world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(10, ModelBuilder.Stored(Stats.Level)) { Id = Guid.NewGuid() });

        var kind = ModelBuilder.Definition();
        (kind.Width, kind.Height, kind.Name, kind.Value) = (1, 1, "StoreGem", 0);
        kind.QualifiedCharacters.Add(world.Class);
        world.Configuration.Items.Add(kind);

        var sellerChar = world.Character();
        sellerChar.Id = Guid.NewGuid();
        sellerChar.Name = "StoreSeller";
        sellerChar.Inventory!.Money = SellerZen;
        var item = CreateUniqueItem(kind, Bag);
        var itemSerial = item.Serial!.Value;
        sellerChar.Inventory.Items.Add(item);
        store.SeedCharacter(sellerChar);

        var buyerChar = world.Character();
        buyerChar.Id = Guid.NewGuid();
        buyerChar.Name = "StoreBuyer";
        buyerChar.Inventory!.Money = BuyerZen;
        store.SeedCharacter(buyerChar);

        var (seller, sellerViews) = await world.EnterAsync(store.LoadCharacter(sellerChar.Id, world.Configuration)).ConfigureAwait(false);
        await using var sellerScope = seller.ConfigureAwait(false);
        var (buyer, buyerViews) = await world.EnterAsync(store.LoadCharacter(buyerChar.Id, world.Configuration)).ConfigureAwait(false);
        await using var buyerScope = buyer.ConfigureAwait(false);
        store.WatchPlayer(seller);
        store.WatchPlayer(buyer);

        var sellerItem = seller.Inventory!.GetItem(Bag)!;
        Assert.That(await seller.Inventory.RemoveItemAsync(sellerItem).ConfigureAwait(false), Is.True);
        Assert.That(await seller.ShopStorage!.AddItemAsync(StoreSlot, sellerItem).ConfigureAwait(false), Is.True);
        Assert.That(await new SetItemPriceAction().TrySetPriceAsync(seller, StoreSlot, new ShopPrice(StorePrice)).ConfigureAwait(false), Is.EqualTo(ItemPriceResult.Success));
        await new OpenStoreAction().OpenStoreAsync(seller, "Shop").ConfigureAwait(false);
        Assert.That(seller.ShopStorage.StoreOpen, Is.True);
        await new StoreItemListRequestAction().RequestStoreItemListAsync(buyer, seller).ConfigureAwait(false);

        buyerViews.TakeLog();
        sellerViews.TakeLog();
        store.FailNextSave();

        await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);

        var buyerLog = buyerViews.TakeLog();
        var sellerLog = sellerViews.TakeLog();
        Assert.Multiple(() =>
        {
            Assert.That(store.CompletedTrades, Is.EqualTo(0), "Failed store purchase save must not commit.");
            Assert.That(buyerLog.Any(x => x.Contains("Purchase couldn't be saved. Nothing was exchanged.", StringComparison.Ordinal)), Is.True, $"Buyer missing error message. Log: [{string.Join(" | ", buyerLog)}]");
            Assert.That(sellerLog.Any(x => x.Contains("Purchase couldn't be saved. Nothing was exchanged.", StringComparison.Ordinal)), Is.True, $"Seller missing error message. Log: [{string.Join(" | ", sellerLog)}]");
            Assert.That(buyer.Money, Is.EqualTo(BuyerZen), "Buyer Zen must be restored.");
            Assert.That(seller.Money, Is.EqualTo(SellerZen), "Seller Zen must be unchanged.");
            Assert.That(seller.ShopStorage!.GetItem(StoreSlot)?.Serial, Is.EqualTo(itemSerial), "Item must remain in seller's store.");
            Assert.That(buyer.Inventory!.Items.Any(i => i.Serial == itemSerial), Is.False, "Buyer must not receive the item.");
        });
    }

    /// <summary>
    /// When <c>FriendServer.FriendRequestAsync</c> returns <c>false</c>,
    /// <see cref="AddFriendAction.AddFriendAsync"/> displays a clear error message.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AddFriendActionWhenFriendRequestFailsShowsClearMessageAsync()
    {
        await SeedAccountAndCharacterAsync(this.World, "TargetFriend", isBot: false).ConfigureAwait(false);
        this.World.Servers.Answers["FriendRequestAsync"] = _ => false;
        this.Views.TakeLog();

        await new AddFriendAction().AddFriendAsync(this.Player, "TargetFriend").ConfigureAwait(false);

        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "BlueNormal: The friend request couldn't be sent. Please try again." }));
    }

    private static Model.Item CreateUniqueItem(Model.ItemDefinition definition, byte slot)
    {
        var item = ModelBuilder.Item(definition);
        item.Id = Guid.NewGuid();
        item.Durability = 1;
        item.Serial = Guid.NewGuid();
        item.ItemSlot = slot;
        return item;
    }

    private static async Task SeedAccountAndCharacterAsync(PlayerWorld world, string name, bool isBot)
    {
        using var context = world.PersistenceContextProvider.CreateNewContext();
        var account = context.CreateNew<Account>();
        (account.LoginName, account.IsBot) = (name, isBot);
        var character = context.CreateNew<Character>();
        (character.Name, character.CharacterClass) = (name, world.Class);
        account.Characters.Add(character);
        await context.SaveChangesAsync().ConfigureAwait(false);
    }
}

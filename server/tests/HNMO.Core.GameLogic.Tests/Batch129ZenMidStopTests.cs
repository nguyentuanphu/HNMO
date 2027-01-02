// <copyright file="Batch129ZenMidStopTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Messenger;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Batch 129 mid-stop tests verifying Zen conservation across open Zen-only trades,
/// post-commit letter forwarding failures, and personal store Zen sales.
/// </summary>
[TestFixture]
internal sealed class Batch129ZenMidStopTests : ActionTestBase
{
    private const int HighMaxMoney = 2_000_000_000;
    private const int TraderAStartingZen = 200_000;
    private const int TraderBStartingZen = 100_000;
    private const uint TradeZenOnlyOffer = 50_000;
    private const int LetterPrice = 200;
    private const int InitialSenderZen = 1_000;
    private const int SellerStartingZen = 5_000;
    private const int BuyerStartingZen = 15_000;
    private const int StoreItemPrice = 1_500;
    private static readonly byte StoreSlot = InventoryConstants.FirstStoreItemSlotIndex;

    /// <summary>
    /// When a player opens a trade and offers Zen with zero items in <see cref="Player.TemporaryStorage"/>,
    /// calling <see cref="Player.SaveProgressAsync"/> directly defers the save (because <see cref="Player.TradingMoney"/>
    /// is non-zero), does not commit the reduced <c>storage.Money</c>, and preserves full starting Zen on restart.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpenTradeZenOnlyOfferDirectSaveDefersAndPreservesZenOnRestartAsync()
    {
        var store = new SharedCopyOnSaveStore();
        var world = new PlayerWorld { PersistenceContextProvider = store.Provider };
        world.Configuration.MaximumInventoryMoney = HighMaxMoney;

        var charA = world.Character();
        charA.Id = Guid.NewGuid();
        charA.Name = "ZenTraderA";
        charA.Inventory!.Money = TraderAStartingZen;
        store.SeedCharacter(charA);

        var charB = world.Character();
        charB.Id = Guid.NewGuid();
        charB.Name = "ZenTraderB";
        charB.Inventory!.Money = TraderBStartingZen;
        store.SeedCharacter(charB);

        var (playerA, _) = await world.EnterAsync(store.LoadCharacter(charA.Id, world.Configuration)).ConfigureAwait(false);
        var (playerB, _) = await world.EnterAsync(store.LoadCharacter(charB.Id, world.Configuration)).ConfigureAwait(false);
        store.WatchPlayer(playerA);
        store.WatchPlayer(playerB);

        Assert.That(await new TradeRequestAction().RequestTradeAsync(playerA, playerB).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(playerB, true).ConfigureAwait(false);
        await new TradeMoneyAction().TradeMoneyAsync(playerA, TradeZenOnlyOffer).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(playerA.TemporaryStorage!.Items, Is.Empty, "Trade offer must contain zero items to exercise the Zen-only guard.");
            Assert.That(playerA.TradingMoney, Is.EqualTo((int)TradeZenOnlyOffer), "TradingMoney must hold the offered Zen.");
            Assert.That(playerA.Money, Is.EqualTo(TraderAStartingZen - (int)TradeZenOnlyOffer), "Live bag Zen should reflect the in-flight offer.");
        });

        // Direct save must defer rather than commit reduced storage.Money while TradingMoney > 0.
        var savesBeforeDirectSave = store.CompletedSaves;
        var saved = await playerA.SaveProgressAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(saved, Is.False, "Direct SaveProgressAsync must defer while TradingMoney > 0.");
            Assert.That(store.CompletedSaves, Is.EqualTo(savesBeforeDirectSave), "Deferred save must not commit to the store.");
            Assert.That(store.GetCommittedSnapshot(charA.Id)!.Money, Is.EqualTo(TraderAStartingZen), "Committed snapshot must keep starting Zen.");
        });

        // Simulate hard stop without allowing disconnect saves to overwrite the store.
        store.FailSavePredicate = _ => true;
        await playerA.DisposeAsync().ConfigureAwait(false);
        await playerB.DisposeAsync().ConfigureAwait(false);
        store.ClearWatched();

        store.FailSavePredicate = null;
        var restartWorld = new PlayerWorld { PersistenceContextProvider = store.Provider };
        restartWorld.Configuration.MaximumInventoryMoney = HighMaxMoney;
        var reloadedA = store.LoadCharacter(charA.Id, restartWorld.Configuration);

        Assert.That(reloadedA.Inventory!.Money, Is.EqualTo(TraderAStartingZen), "Persisted Zen after restart must equal starting Zen with zero loss.");
    }

    /// <summary>
    /// When <c>FriendServer.ForwardLetterAsync</c> throws after <c>SaveWithSenderProgressAsync</c>
    /// has already committed, sender Zen remains deducted exactly once, exactly one
    /// <see cref="LetterHeader"/> and one <see cref="LetterBody"/> remain stored, and no refund occurs.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LetterSendStopAfterCommitBeforeForwardKeepsFeeAndLetterWithoutDoubleChargeAsync()
    {
        var store = new SharedCopyOnSaveStore();
        var world = new PlayerWorld { PersistenceContextProvider = store.Provider };
        world.Configuration.MaximumInventoryMoney = HighMaxMoney;
        world.Configuration.LetterSendPrice = LetterPrice;
        world.Configuration.MaximumLetters = 5;

        await SeedAccountAndCharacterAsync(world, "Friend", isBot: false).ConfigureAwait(false);

        var senderChar = world.Character();
        senderChar.Id = Guid.NewGuid();
        senderChar.Name = "LetterMidStopSender";
        senderChar.Inventory!.Money = InitialSenderZen;
        store.SeedCharacter(senderChar);

        var (sender, _) = await world.EnterAsync(store.LoadCharacter(senderChar.Id, world.Configuration)).ConfigureAwait(false);
        store.WatchPlayer(sender);

        world.Servers.TakeLog();
        world.Servers.Answers["ForwardLetterAsync"] = _ => throw new InvalidOperationException("Simulated stop before live letter forward.");

        var ex = Assert.ThrowsAsync<InvalidOperationException>(
            async () => await new LetterSendAction().SendLetterAsync(sender, "Friend", "hello", "subject", 5, 6, 70001).ConfigureAwait(false));
        Assert.That(ex?.Message, Does.Contain("Simulated stop"));

        // SharedCopyOnSaveStore commits tracked character snapshots without flushing innerCtx to _fallback,
        // so query sender.PersistenceContext to verify the created LetterHeader/LetterBody were not deleted or rolled back.
        var headers = (await sender.PersistenceContext.GetAsync<LetterHeader>().ConfigureAwait(false)).ToList();
        var bodies = (await sender.PersistenceContext.GetAsync<LetterBody>().ConfigureAwait(false)).ToList();
        var serverLog = world.Servers.TakeLog();
        var liveSenderMoneyBeforeDispose = sender.Money;

        // Simulate hard stop and reload from the store to confirm persisted Zen balance.
        store.FailSavePredicate = _ => true;
        await sender.DisposeAsync().ConfigureAwait(false);
        store.ClearWatched();

        store.FailSavePredicate = null;
        var restartWorld = new PlayerWorld { PersistenceContextProvider = store.Provider };
        restartWorld.Configuration.MaximumInventoryMoney = HighMaxMoney;
        var reloadedSender = store.LoadCharacter(senderChar.Id, restartWorld.Configuration);
        var expectedZen = InitialSenderZen - LetterPrice;

        Assert.Multiple(() =>
        {
            Assert.That(serverLog.Any(entry => entry.StartsWith("ForwardLetterAsync", StringComparison.Ordinal)), Is.True, "Failure must happen at live forwarding after commit.");
            Assert.That(store.CompletedSaves, Is.EqualTo(1), "Letter and Zen deduction must commit exactly once.");
            Assert.That(liveSenderMoneyBeforeDispose, Is.EqualTo(expectedZen), "Sender Zen must remain deducted once with no refund.");
            Assert.That(store.GetCommittedSnapshot(senderChar.Id)!.Money, Is.EqualTo(expectedZen), "Committed snapshot must reflect exact single fee deduction.");
            Assert.That(reloadedSender.Inventory!.Money, Is.EqualTo(expectedZen), "Reloaded sender Zen must match single fee deduction.");
            Assert.That(headers, Has.Count.EqualTo(1), "Exactly one LetterHeader must exist in the store.");
            Assert.That(bodies, Has.Count.EqualTo(1), "Exactly one LetterBody must exist in the store.");
        });
    }

    /// <summary>
    /// After a personal store Zen purchase commits its atomic pair save, a hard stop and reload
    /// from <see cref="SharedCopyOnSaveStore"/> preserves the exact buyer Zen deduction, seller
    /// Zen gain, and single item transfer with zero rollback or duplication.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PersonalStoreZenSaleStopAfterAtomicSavePreservesBothBalancesAndItemAsync()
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
        sellerChar.Name = "MidStopSeller";
        sellerChar.Inventory!.Money = SellerStartingZen;
        var item = CreateUniqueItem(kind, Bag);
        var itemSerial = item.Serial!.Value;
        sellerChar.Inventory.Items.Add(item);
        store.SeedCharacter(sellerChar);

        var buyerChar = world.Character();
        buyerChar.Id = Guid.NewGuid();
        buyerChar.Name = "MidStopBuyer";
        buyerChar.Inventory!.Money = BuyerStartingZen;
        store.SeedCharacter(buyerChar);

        var (seller, _) = await world.EnterAsync(store.LoadCharacter(sellerChar.Id, world.Configuration)).ConfigureAwait(false);
        var (buyer, _) = await world.EnterAsync(store.LoadCharacter(buyerChar.Id, world.Configuration)).ConfigureAwait(false);
        store.WatchPlayer(seller);
        store.WatchPlayer(buyer);

        var sellerItem = seller.Inventory!.GetItem(Bag)!;
        Assert.That(await seller.Inventory.RemoveItemAsync(sellerItem).ConfigureAwait(false), Is.True);
        Assert.That(await seller.ShopStorage!.AddItemAsync(StoreSlot, sellerItem).ConfigureAwait(false), Is.True);
        Assert.That(await new SetItemPriceAction().TrySetPriceAsync(seller, StoreSlot, new ShopPrice(StoreItemPrice)).ConfigureAwait(false), Is.EqualTo(ItemPriceResult.Success));
        await new OpenStoreAction().OpenStoreAsync(seller, "MidStopShop").ConfigureAwait(false);
        Assert.That(seller.ShopStorage.StoreOpen, Is.True);
        await new StoreItemListRequestAction().RequestStoreItemListAsync(buyer, seller).ConfigureAwait(false);

        await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(store.CompletedTrades, Is.EqualTo(1), "Personal store purchase must commit via atomic pair save.");
            Assert.That(buyer.Money, Is.EqualTo(BuyerStartingZen - StoreItemPrice), "Live buyer Zen must reflect exact purchase deduction.");
            Assert.That(seller.Money, Is.EqualTo(SellerStartingZen + StoreItemPrice), "Live seller Zen must reflect exact sale credit.");
            Assert.That(buyer.Inventory!.Items.Count(i => i.Serial == itemSerial), Is.EqualTo(1), "Buyer must receive the sold item once.");
            Assert.That(seller.ShopStorage!.GetItem(StoreSlot), Is.Null, "Sold item must be removed from seller's store.");
        });

        // Simulate hard stop without allowing disconnect saves to overwrite the atomic pair snapshot.
        store.FailSavePredicate = _ => true;
        await buyer.DisposeAsync().ConfigureAwait(false);
        await seller.DisposeAsync().ConfigureAwait(false);
        store.ClearWatched();

        store.FailSavePredicate = null;
        var restartWorld = new PlayerWorld { PersistenceContextProvider = store.Provider };
        restartWorld.Configuration.MaximumInventoryMoney = HighMaxMoney;
        restartWorld.Configuration.Items.Add(kind);

        var reloadedBuyer = store.LoadCharacter(buyerChar.Id, restartWorld.Configuration);
        var reloadedSeller = store.LoadCharacter(sellerChar.Id, restartWorld.Configuration);
        var allReloadedSerials = reloadedBuyer.Inventory!.Items.Concat(reloadedSeller.Inventory!.Items)
            .Select(i => i.Serial)
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(reloadedBuyer.Inventory.Money, Is.EqualTo(BuyerStartingZen - StoreItemPrice), "Reloaded buyer Zen must preserve exact deduction.");
            Assert.That(reloadedSeller.Inventory.Money, Is.EqualTo(SellerStartingZen + StoreItemPrice), "Reloaded seller Zen must preserve exact gain.");
            Assert.That((long)reloadedBuyer.Inventory.Money + reloadedSeller.Inventory.Money, Is.EqualTo(BuyerStartingZen + SellerStartingZen), "Total Zen must be conserved across hard stop.");
            Assert.That(reloadedBuyer.Inventory.Items.Count(i => i.Serial == itemSerial), Is.EqualTo(1), "Reloaded buyer must own the item exactly once.");
            Assert.That(reloadedSeller.Inventory.Items.Any(i => i.Serial == itemSerial), Is.False, "Reloaded seller must not retain a duplicate copy of the item.");
            Assert.That(allReloadedSerials, Is.EqualTo(new Guid?[] { itemSerial }), "Exact item serial must survive hard stop with zero loss or duplication.");
        });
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

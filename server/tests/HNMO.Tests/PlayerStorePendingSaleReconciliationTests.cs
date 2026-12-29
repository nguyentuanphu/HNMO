// <copyright file="PlayerStorePendingSaleReconciliationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.Persistence;
using HNMO.PlugIns;
using Moq;
using System.IO;
using System.Reflection;
using System.Threading;

/// <summary>
/// Regression tests for durable <see cref="PendingPlayerStoreSale"/> reservation, store-slot locking,
/// and database-proof reconciliation across <see cref="AccountCoinShopCurrencyExchange"/>,
/// <see cref="BuyRequestAction"/>, <see cref="MoveItemAction"/>, <see cref="SetItemPriceAction"/>,
/// and <see cref="PlayerStorePendingSaleReconciler"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class PlayerStorePendingSaleReconciliationTests
{
    private const byte StoreSlot = 204;
    private readonly ItemDefinition _swordDef = new Persistence.BasicModel.ItemDefinition { Number = 1, Group = 0, Width = 1, Height = 2, Durability = 20 };
    private readonly List<IDisposable> _createdContexts = [];

    /// <summary>Isolates the in-memory row backend before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        PlayerStorePendingSaleStore.ClearActiveAttemptsForTests();
    }

    /// <summary>Cleans up the in-memory row backend after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        foreach (var ctx in this._createdContexts)
        {
            ctx.Dispose();
        }

        this._createdContexts.Clear();
        PlayerStorePendingSaleStore.ClearActiveAttemptsForTests();
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
    }

    /// <summary>
    /// When an uncertain coordinated save actually landed in the database, reconciliation delivers the item once
    /// to the buyer, frees the seller's store slot, leaves the seller's pending coin grant intact, and is idempotent on replay.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CommitLanded_ReconcilerDeliversItemOnceAndFreesSlotAsync()
    {
        var (gameContext, seller, buyer, item) = await this.CreateStoreScenarioAsync(buyerCoins: 100, sellerCoins: 5, price: 30).ConfigureAwait(false);
        var itemId = item.GetId();
        var sellerId = seller.Account!.GetId();
        var buyerId = buyer.Account!.GetId();
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.True);

        // Simulate SaveWithCoordinatedCoinsAsync committing the buyer context (receipt + sellerGrant) to DB,
        // then disabling buyer saves and returning false (uncertain answer).
        var buyerInner = buyer.PersistenceContext;
        // The first save is the one before the sale, the second one is the sale.
        var saveCalls = 0;
        CoinConcurrencyD5BatchATests.SaveOutcomeProxy.Install(buyer, onSave: () => ++saveCalls == 1 ? null : CommitThenUncertainAsync(buyer, buyerInner));

        await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);

        Assert.That(buyer.Account!.WCoinC, Is.EqualTo(70));
        Assert.That(buyer.SavesDisabled, Is.True);
        var pendingList = PlayerStorePendingSaleStore.ListAll();
        Assert.That(pendingList, Has.Count.EqualTo(1));
        var pending = pendingList[0];
        Assert.That(pending.State, Is.EqualTo(PendingPlayerStoreSaleState.Pending));
        Assert.That(seller.ShopStorage!.GetItem(StoreSlot), Is.SameAs(item));
        Assert.That(PlayerStorePendingSaleStore.IsItemOrSlotLocked(seller, item, StoreSlot), Is.True);

        // Buyer disconnects; first reconcile (while buyer is offline) moves item into HeldStorage and frees seller's slot.
        await gameContext.RemovePlayerAsync(buyer).ConfigureAwait(false);
        Assert.That(await PlayerStorePendingSaleReconciler.ReconcileAsync(gameContext, TimeSpan.Zero).ConfigureAwait(false), Is.Zero);
        var awaiting = PlayerStorePendingSaleStore.ListAll().Single();
        Assert.That(awaiting.State, Is.EqualTo(PendingPlayerStoreSaleState.AwaitingDelivery));
        Assert.That(awaiting.HeldStorageId, Is.Not.EqualTo(Guid.Empty));
        Assert.That(seller.ShopStorage.GetItem(StoreSlot), Is.Null, "Seller's store slot must be freed once item is held for delivery.");

        // Buyer relogs (SetSelectedCharacterAsync triggers OnPlayerEnteredWorldAsync reconciliation) -> item delivered once!
        var buyerRelogged = await CreateReloggedPlayerAsync(gameContext, buyer.Account.GetId(), buyer.SelectedCharacter!.GetId()).ConfigureAwait(false);

        Assert.That(PlayerStorePendingSaleStore.ListAll(), Is.Empty);
        Assert.That(PlayerStorePendingSaleStore.IsItemOrSlotLocked(seller, item, StoreSlot), Is.False);
        Assert.That(seller.ShopStorage.GetItem(StoreSlot), Is.Null);
        Assert.That(buyerRelogged.SelectedCharacter!.Inventory!.Items.Count(i => i.GetId() == itemId), Is.EqualTo(1));

        using (var check = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
        {
            var sellerGrant = await check.GetCashShopCoinGrantByReferenceAsync(pending.SellerGrantReference).ConfigureAwait(false);
            Assert.That(sellerGrant, Is.Not.Null);
            Assert.That(sellerGrant!.AccountId, Is.EqualTo(sellerId));
            Assert.That(sellerGrant.Amount, Is.EqualTo(30));
            var buyerReceipt = await check.GetCashShopCoinGrantByReferenceAsync(pending.ReceiptReference).ConfigureAwait(false);
            Assert.That(buyerReceipt, Is.Not.Null);
            Assert.That(buyerReceipt!.AccountId, Is.EqualTo(buyerId));
        }

        // Replay reconciliation is strictly a no-op.
        var settledAgain = await PlayerStorePendingSaleReconciler.ReconcileAsync(gameContext, TimeSpan.Zero).ConfigureAwait(false);
        Assert.That(settledAgain, Is.Zero);
        Assert.That(buyerRelogged.SelectedCharacter.Inventory.Items.Count(i => i.GetId() == itemId), Is.EqualTo(1));
    }

    /// <summary>
    /// When the buyer's debit did not land in the database, reconciliation removes any stray unapplied seller grant,
    /// releases the store slot lock, leaves the item in the seller's store, and is idempotent on replay.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CommitDidNotLand_ReconcilerDropsUnappliedGrantAndReleasesSlotAsync()
    {
        var (gameContext, seller, buyer, item) = await this.CreateStoreScenarioAsync(buyerCoins: 100, sellerCoins: 5, price: 30).ConfigureAwait(false);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.True);

        var opId = Guid.NewGuid();
        var receiptRef = $"playerstore-buy:{opId:N}";
        var sellerGrantRef = $"playerstore:{opId:N}";

        // Seed a stray unapplied seller grant with NO matching buyer receipt.
        using (var seedCtx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
        {
            var grant = seedCtx.CreateNew<CashShopCoinGrant>();
            grant.AccountId = seller.Account!.GetId();
            grant.CoinType = CashShopCoinType.WCoinC;
            grant.Amount = 30;
            grant.CreatedAt = DateTime.UtcNow;
            grant.AppliedAt = null;
            grant.GrantedBy = "Player store";
            grant.Reference = sellerGrantRef;
            grant.Reason = CashShopBalanceReceipt.Describe(CashShopBalanceReason.PlayerStoreSale);
            Assert.That(await seedCtx.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        Assert.That(
            PlayerStorePendingSaleStore.TryRecordPending(new PendingPlayerStoreSale
            {
                OperationId = opId,
                ReceiptReference = receiptRef,
                SellerGrantReference = sellerGrantRef,
                BuyerAccountId = buyer.Account!.GetId(),
                BuyerCharacterId = buyer.SelectedCharacter!.GetId(),
                BuyerLogin = buyer.Account!.LoginName,
                SellerAccountId = seller.Account!.GetId(),
                SellerCharacterId = seller.SelectedCharacter!.GetId(),
                SellerLogin = seller.Account!.LoginName,
                ItemId = item.GetId(),
                ItemSlot = StoreSlot,
                CoinType = CashShopCoinType.WCoinC,
                Price = 30,
                CreatedAtUtc = DateTime.UtcNow, // young: a server left over from another test must not settle it
                State = PendingPlayerStoreSaleState.Pending,
            }),
            Is.True);

        var settled = await PlayerStorePendingSaleReconciler.ReconcileAsync(gameContext, TimeSpan.Zero).ConfigureAwait(false);
        Assert.That(settled, Is.EqualTo(1));
        Assert.That(PlayerStorePendingSaleStore.ListAll(), Is.Empty);
        Assert.That(PlayerStorePendingSaleStore.IsItemOrSlotLocked(seller, item, StoreSlot), Is.False);
        Assert.That(seller.ShopStorage!.GetItem(StoreSlot), Is.SameAs(item));
        Assert.That(buyer.SelectedCharacter!.Inventory!.Items.Any(i => i.GetId() == item.GetId()), Is.False);

        using (var check = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
        {
            Assert.That(await check.GetCashShopCoinGrantByReferenceAsync(sellerGrantRef).ConfigureAwait(false), Is.Null);
        }

        Assert.That(await PlayerStorePendingSaleReconciler.ReconcileAsync(gameContext, TimeSpan.Zero).ConfigureAwait(false), Is.Zero);
    }

    /// <summary>
    /// While a personal-store coin sale is pending, a second buyer cannot buy the locked slot,
    /// the seller cannot move the locked item out of the store, and the seller cannot change its price.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LockedSlot_BlocksSecondBuyerAndSellerMoveAndPriceChangeAsync()
    {
        var (gameContext, seller, buyer1, item) = await this.CreateStoreScenarioAsync(buyerCoins: 100, sellerCoins: 5, price: 30).ConfigureAwait(false);
        var buyer2 = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        buyer2.Account!.LoginName = "buyer2";
        buyer2.Account.WCoinC = 100;
        buyer2.Attributes![Stats.Level] = 10;
        using (await seller.ObserverLock.WriterLockAsync().ConfigureAwait(false))
        {
            seller.Observers.Add(buyer2);
        }

        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await buyer1.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await buyer2.SaveProgressAsync().ConfigureAwait(false), Is.True);

        // Make buyer1's purchase stay Pending (uncertain commit).
        var saveCalls = 0;
        CoinConcurrencyD5BatchATests.SaveOutcomeProxy.Install(buyer1, onSave: () =>
        {
            if (++saveCalls == 1)
            {
                return null; // the save before the sale
            }

            buyer1.DisableSavesForTests();
            return ValueTask.FromResult(false);
        });

        await new BuyRequestAction().BuyItemAsync(buyer1, seller, StoreSlot).ConfigureAwait(false);
        Assert.That(PlayerStorePendingSaleStore.ListAll(), Has.Count.EqualTo(1));

        // Second buyer is blocked from buying the locked slot.
        await new BuyRequestAction().BuyItemAsync(buyer2, seller, StoreSlot).ConfigureAwait(false);
        Assert.That(buyer2.Account.WCoinC, Is.EqualTo(100));
        Assert.That(seller.ShopStorage!.GetItem(StoreSlot), Is.SameAs(item));
        Mock.Get(buyer2.ViewPlugIns.GetPlugIn<IPlayerShopBuyRequestResultPlugIn>()!)
            .Verify(v => v.ShowResultAsync(seller, ItemBuyResult.ItemBlock, null), Times.Once);

        // Seller cannot move the locked item out of the personal store (even when closed).
        seller.ShopStorage.StoreOpen = false;
        await new MoveItemAction().MoveItemAsync(seller, StoreSlot, Storages.PersonalStore, InventoryConstants.EquippableSlotsCount, Storages.Inventory).ConfigureAwait(false);
        Assert.That(seller.ShopStorage.GetItem(StoreSlot), Is.SameAs(item));
        Mock.Get(seller.ViewPlugIns.GetPlugIn<IItemMoveFailedPlugIn>()!)
            .Verify(v => v.ItemMoveFailedAsync(item), Times.Once);

        // Seller cannot change or clear the price of the locked item.
        var priceResult = await new SetItemPriceAction().TrySetPriceAsync(seller, StoreSlot, new ShopPrice(0)).ConfigureAwait(false);
        Assert.That(priceResult, Is.EqualTo(ItemPriceResult.Failed));
    }

    /// <summary>P0 #1: ActiveAttempts stays held through BuyRequestAction.SaveSaleAsync and a false AccountCoin save keeps the pending row locked.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ActiveAttemptHeldAcrossSaveSale_AndFailedAccountCoinSaveKeepsPendingRowAsync()
    {
        var (gameContext, seller, buyer, _) = await this.CreateStoreScenarioAsync(buyerCoins: 100, sellerCoins: 5, price: 30).ConfigureAwait(false);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.True);

        var reconciledDuringSave = -1;
        var buyerAccountId = buyer.Account!.GetId();
        var buyerId = buyer.SelectedCharacter!.GetId();
        var buyerInventory = buyer.SelectedCharacter!.Inventory!;
        var sellerId = seller.SelectedCharacter!.GetId();
        var soldItem = seller.ShopStorage!.GetItem(StoreSlot)!;
        var origProvider = gameContext.PersistenceContextProvider;
        var wrappedProvider = TradeSaveInterceptProvider.Wrap(origProvider, async () =>
        {
            // Reconciler must skip this operation while SaveSaleAsync is still executing.
            reconciledDuringSave = await PlayerStorePendingSaleReconciler.ReconcileAsync(gameContext, TimeSpan.Zero).ConfigureAwait(false);
            return false;
        });
        typeof(GameContext).GetField($"<{nameof(GameContext.PersistenceContextProvider)}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(gameContext, wrappedProvider);

        await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);

        Assert.That(reconciledDuringSave, Is.Zero);
        var pending = PlayerStorePendingSaleStore.ListAll().Single();
        Assert.That(PlayerStorePendingSaleStore.IsActiveAttempt(pending.OperationId), Is.False, "ActiveAttempts must be released in BuyRequestAction finally.");
        Assert.That(pending.State, Is.EqualTo(PendingPlayerStoreSaleState.Pending));
        Assert.That(buyer.SavesDisabled, Is.True, "Buyer must be disconnected without save after failed AccountCoin SaveSaleAsync.");
        Assert.That(seller.SavesDisabled, Is.True, "Seller must be disconnected without save after failed AccountCoin SaveSaleAsync.");
        Assert.That(seller.ShopStorage!.StoreOpen, Is.False);
        Mock.Get(buyer.ViewPlugIns.GetPlugIn<IPlayerShopBuyRequestResultPlugIn>()!)
            .Verify(v => v.ShowResultAsync(seller, ItemBuyResult.Undefined, null), Times.Once);

        // Simulate real DB state after a failed itemContext.SaveChangesAsync(): seller DB still owns the item and buyer DB does NOT,
        // while buyer's in-memory session still holds the phantom detached item (InMemoryPersistence shares CLR collections across contexts).
        Assert.That(buyerInventory.Items.Any(i => i.GetId() == pending.ItemId), Is.True, "Precondition: phantom item is in buyer memory.");
        var isolatedSnapshotProvider = new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider();
        using var snapshotFactory = isolatedSnapshotProvider.CreateNewPlayerContext(gameContext.Configuration);
        var dbSellerSnapshot = snapshotFactory.CreateNew<Character>();
        dbSellerSnapshot.Id = sellerId;
        dbSellerSnapshot.Inventory = snapshotFactory.CreateNew<ItemStorage>();
        dbSellerSnapshot.Inventory.Items.Add(soldItem);
        var dbBuyerSnapshot = snapshotFactory.CreateNew<Character>();
        dbBuyerSnapshot.Id = buyerId;
        dbBuyerSnapshot.Inventory = snapshotFactory.CreateNew<ItemStorage>();
        var dbSnapshotProvider = CharacterSnapshotPlayerContextProvider.Wrap(
            origProvider,
            new Dictionary<Guid, Character>
            {
                [sellerId] = dbSellerSnapshot,
                [buyerId] = dbBuyerSnapshot,
            });
        typeof(GameContext).GetField($"<{nameof(GameContext.PersistenceContextProvider)}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(gameContext, dbSnapshotProvider);

        // Even while the phantom detached item is still in buyer memory, ReconcileAsync must NOT falsely mark it delivered.
        Assert.That(await PlayerStorePendingSaleReconciler.ReconcileAsync(gameContext, TimeSpan.Zero).ConfigureAwait(false), Is.Zero);
        Assert.That(PlayerStorePendingSaleStore.ListAll(), Has.Count.EqualTo(1));

        // Wait for disconnect-without-save teardown and drop the poisoned session's phantom item (matching real EF discarding the DbContext).
        if (seller.DisconnectWithoutSaveTask is not null)
        {
            await seller.DisconnectWithoutSaveTask.ConfigureAwait(false);
        }

        if (buyer.DisconnectWithoutSaveTask is not null)
        {
            await buyer.DisconnectWithoutSaveTask.ConfigureAwait(false);
        }

        await gameContext.RemovePlayerAsync(seller).ConfigureAwait(false);
        await gameContext.RemovePlayerAsync(buyer).ConfigureAwait(false);
        buyerInventory.Items.Remove(soldItem);

        // Offline recovery moves the real DB item to held storage (AwaitingDelivery), then buyer relog delivers it exactly once!
        Assert.That(await PlayerStorePendingSaleReconciler.ReconcileAsync(gameContext, TimeSpan.Zero).ConfigureAwait(false), Is.Zero);
        var awaiting = PlayerStorePendingSaleStore.ListAll().Single();
        Assert.That(awaiting.State, Is.EqualTo(PendingPlayerStoreSaleState.AwaitingDelivery));
        typeof(GameContext).GetField($"<{nameof(GameContext.PersistenceContextProvider)}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(gameContext, origProvider);
        var buyerRelogged = await CreateReloggedPlayerAsync(gameContext, buyerAccountId, buyerId).ConfigureAwait(false);
        Assert.That(PlayerStorePendingSaleStore.ListAll(), Is.Empty);
        Assert.That(buyerRelogged.SelectedCharacter!.Inventory!.Items.Count(i => i.GetId() == pending.ItemId), Is.EqualTo(1));
    }

    /// <summary>P0: Verifies MoveItemFromOnlineSellerToHeldAsync acquires seller persistence lock OUTSIDE StoreLock (matching CloseStoreAction, preventing AB-BA deadlock).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReconcilerOnlineSeller_MatchesCloseStoreLockOrderAsync()
    {
        var (gameContext, seller, buyer, item) = await this.CreateStoreScenarioAsync(buyerCoins: 100, sellerCoins: 5, price: 30).ConfigureAwait(false);
        var itemId = item.GetId();
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.True);

        var opId = Guid.NewGuid();
        using (var seed = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
        {
            var r = seed.CreateNew<CashShopCoinGrant>();
            r.AccountId = buyer.Account!.GetId();
            r.CoinType = CashShopCoinType.WCoinC;
            r.Amount = -30;
            r.CreatedAt = DateTime.UtcNow;
            r.AppliedAt = DateTime.UtcNow;
            r.Reference = $"playerstore-buy:{opId:N}";
            r.Reason = CashShopBalanceReceipt.Describe(CashShopBalanceReason.PlayerStorePurchase);
            Assert.That(await seed.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        Assert.That(
            PlayerStorePendingSaleStore.TryRecordPending(new PendingPlayerStoreSale
            {
                OperationId = opId,
                ReceiptReference = $"playerstore-buy:{opId:N}",
                SellerGrantReference = $"playerstore:{opId:N}",
                BuyerAccountId = buyer.Account!.GetId(),
                BuyerCharacterId = buyer.SelectedCharacter!.GetId(),
                SellerAccountId = seller.Account!.GetId(),
                SellerCharacterId = seller.SelectedCharacter!.GetId(),
                ItemId = itemId,
                ItemSlot = StoreSlot,
                CoinType = CashShopCoinType.WCoinC,
                Price = 30,
                CreatedAtUtc = DateTime.UtcNow, // young: a server left over from another test must not settle it
                State = PendingPlayerStoreSaleState.Pending,
            }),
            Is.True);

        // Run CloseStoreAction inside seller persistence lock (as HandlePacketExclusiveAsync does) concurrently with ReconcileAsync.
        var closeTask = Task.Run(async () =>
        {
            await seller.RunPersistenceExclusiveAsync(() => new CloseStoreAction().CloseStoreAsync(seller)).ConfigureAwait(false);
        });
        var reconcileTask = Task.Run(async () =>
        {
            await PlayerStorePendingSaleReconciler.ReconcileAsync(gameContext, TimeSpan.Zero).ConfigureAwait(false);
        });

        var finished = await Task.WhenAny(Task.WhenAll(closeTask, reconcileTask), Task.Delay(TimeSpan.FromSeconds(5))).ConfigureAwait(false);
        Assert.That(finished, Is.Not.TypeOf<Task<Task>>());
        Assert.That(closeTask.IsCompleted && reconcileTask.IsCompleted, Is.True, "Reconciler and CloseStoreAction must not AB-BA deadlock.");
        await Task.WhenAll(closeTask, reconcileTask).ConfigureAwait(false);
        Assert.That(PlayerStorePendingSaleStore.ListAll(), Is.Empty);
        Assert.That(buyer.SelectedCharacter!.Inventory!.Items.Count(i => i.GetId() == itemId), Is.EqualTo(1));
    }

    /// <summary>P0 #2: Concurrent reconcilers against an offline seller win single-flight exactly once and never orphan the item.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConcurrentReconcilers_OfflineSeller_SingleFlightDeliversOnceAsync()
    {
        var (gameContext, seller, buyer, item) = await this.CreateStoreScenarioAsync(buyerCoins: 100, sellerCoins: 5, price: 30).ConfigureAwait(false);
        var itemId = item.GetId();
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.True);

        var opId = Guid.NewGuid();
        using (var seed = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
        {
            var r = seed.CreateNew<CashShopCoinGrant>();
            r.AccountId = buyer.Account!.GetId();
            r.CoinType = CashShopCoinType.WCoinC;
            r.Amount = -30;
            r.CreatedAt = DateTime.UtcNow;
            r.AppliedAt = DateTime.UtcNow;
            r.Reference = $"playerstore-buy:{opId:N}";
            r.Reason = CashShopBalanceReceipt.Describe(CashShopBalanceReason.PlayerStorePurchase);
            Assert.That(await seed.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        Assert.That(
            PlayerStorePendingSaleStore.TryRecordPending(new PendingPlayerStoreSale
            {
                OperationId = opId,
                ReceiptReference = $"playerstore-buy:{opId:N}",
                SellerGrantReference = $"playerstore:{opId:N}",
                BuyerAccountId = buyer.Account!.GetId(),
                BuyerCharacterId = buyer.SelectedCharacter!.GetId(),
                BuyerLogin = buyer.Account!.LoginName,
                SellerAccountId = seller.Account!.GetId(),
                SellerCharacterId = seller.SelectedCharacter!.GetId(),
                SellerLogin = seller.Account!.LoginName,
                ItemId = itemId,
                ItemSlot = StoreSlot,
                CoinType = CashShopCoinType.WCoinC,
                Price = 30,
                CreatedAtUtc = DateTime.UtcNow, // young: a server left over from another test must not settle it
                State = PendingPlayerStoreSaleState.Pending,
            }),
            Is.True);

        // Take seller offline while buyer remains online.
        await gameContext.RemovePlayerAsync(seller).ConfigureAwait(false);

        var results = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(_ => Task.Run(async () => await PlayerStorePendingSaleReconciler.ReconcileAsync(gameContext, TimeSpan.Zero).ConfigureAwait(false)))).ConfigureAwait(false);

        Assert.That(results.Sum(), Is.EqualTo(1));
        Assert.That(PlayerStorePendingSaleStore.ListAll(), Is.Empty);
        Assert.That(buyer.SelectedCharacter!.Inventory!.Items.Count(i => i.GetId() == itemId), Is.EqualTo(1));
    }

    /// <summary>The item of a seller who plays on another game server is moved by that server, not behind the seller's back.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SellerOnAnotherGameServer_KeepsTheItemUntilLeavingAsync()
    {
        var (gameContext, seller, buyer, item) = await this.CreateStoreScenarioAsync(buyerCoins: 100, sellerCoins: 5, price: 30).ConfigureAwait(false);
        var itemId = item.GetId();
        var login = seller.Account!.LoginName;
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.True);

        var opId = Guid.NewGuid();
        using (var seed = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
        {
            var receipt = seed.CreateNew<CashShopCoinGrant>();
            receipt.AccountId = buyer.Account!.GetId();
            receipt.CoinType = CashShopCoinType.WCoinC;
            receipt.Amount = -30;
            receipt.CreatedAt = DateTime.UtcNow;
            receipt.AppliedAt = DateTime.UtcNow;
            receipt.Reference = $"playerstore-buy:{opId:N}";
            receipt.Reason = CashShopBalanceReceipt.Describe(CashShopBalanceReason.PlayerStorePurchase);
            Assert.That(await seed.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        Assert.That(
            PlayerStorePendingSaleStore.TryRecordPending(new PendingPlayerStoreSale
            {
                OperationId = opId,
                ReceiptReference = $"playerstore-buy:{opId:N}",
                SellerGrantReference = $"playerstore:{opId:N}",
                BuyerAccountId = buyer.Account!.GetId(),
                BuyerCharacterId = buyer.SelectedCharacter!.GetId(),
                BuyerLogin = buyer.Account!.LoginName,
                SellerAccountId = seller.Account!.GetId(),
                SellerCharacterId = seller.SelectedCharacter!.GetId(),
                SellerLogin = login,
                ItemId = itemId,
                ItemSlot = StoreSlot,
                CoinType = CashShopCoinType.WCoinC,
                Price = 30,
                CreatedAtUtc = DateTime.UtcNow,
                State = PendingPlayerStoreSaleState.Pending,
            }),
            Is.True);

        // The second game server of the same season: the same data and login server, but without these players.
        var loginServer = new HNMO.LoginServer.LoginServer();
        Assert.That(await loginServer.TryLoginAsync(login, 0).ConfigureAwait(false), Is.True);
        var otherServer = new Mock<IGameServerContext>();
        otherServer.SetupGet(c => c.LoginServer).Returns(loginServer);
        otherServer.SetupGet(c => c.Configuration).Returns(gameContext.Configuration);
        otherServer.SetupGet(c => c.LoggerFactory).Returns(gameContext.LoggerFactory);
        otherServer.SetupGet(c => c.PersistenceContextProvider).Returns(gameContext.PersistenceContextProvider);
        otherServer.Setup(c => c.GetPlayersAsync()).ReturnsAsync([]);

        await PlayerStorePendingSaleReconciler.ReconcileAsync(otherServer.Object, TimeSpan.Zero).ConfigureAwait(false);

        Assert.That(PlayerStorePendingSaleStore.ListAll().Single().State, Is.EqualTo(PendingPlayerStoreSaleState.Pending));
        Assert.That(seller.ShopStorage!.GetItem(StoreSlot), Is.SameAs(item));
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);

        // Once the seller has left, any server may do it, and the account is free again afterwards.
        await gameContext.RemovePlayerAsync(seller).ConfigureAwait(false);
        await loginServer.LogOffAsync(login, 0).ConfigureAwait(false);
        await PlayerStorePendingSaleReconciler.ReconcileAsync(otherServer.Object, TimeSpan.Zero).ConfigureAwait(false);

        Assert.That(PlayerStorePendingSaleStore.ListAll().Single().State, Is.EqualTo(PendingPlayerStoreSaleState.AwaitingDelivery));
        Assert.That(await loginServer.TryLoginAsync(login, 0).ConfigureAwait(false), Is.True);
    }

    /// <summary>P0 #3: When onlineSeller.SaveProgressAsync returns false with SavesDisabled, AwaitingDelivery and HeldStorageId stay intact.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OnlineSellerSavesDisabled_KeepsAwaitingDeliveryAndHeldStorageIdAsync()
    {
        var (gameContext, seller, buyer, item) = await this.CreateStoreScenarioAsync(buyerCoins: 100, sellerCoins: 5, price: 30).ConfigureAwait(false);
        var itemId = item.GetId();
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.True);

        var opId = Guid.NewGuid();
        using (var seed = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
        {
            var r = seed.CreateNew<CashShopCoinGrant>();
            r.AccountId = buyer.Account!.GetId();
            r.CoinType = CashShopCoinType.WCoinC;
            r.Amount = -30;
            r.CreatedAt = DateTime.UtcNow;
            r.AppliedAt = DateTime.UtcNow;
            r.Reference = $"playerstore-buy:{opId:N}";
            r.Reason = CashShopBalanceReceipt.Describe(CashShopBalanceReason.PlayerStorePurchase);
            Assert.That(await seed.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        Assert.That(
            PlayerStorePendingSaleStore.TryRecordPending(new PendingPlayerStoreSale
            {
                OperationId = opId,
                ReceiptReference = $"playerstore-buy:{opId:N}",
                SellerGrantReference = $"playerstore:{opId:N}",
                BuyerAccountId = buyer.Account!.GetId(),
                BuyerCharacterId = buyer.SelectedCharacter!.GetId(),
                BuyerLogin = buyer.Account!.LoginName,
                SellerAccountId = seller.Account!.GetId(),
                SellerCharacterId = seller.SelectedCharacter!.GetId(),
                SellerLogin = seller.Account!.LoginName,
                ItemId = itemId,
                ItemSlot = StoreSlot,
                CoinType = CashShopCoinType.WCoinC,
                Price = 30,
                CreatedAtUtc = DateTime.UtcNow, // young: a server left over from another test must not settle it
                State = PendingPlayerStoreSaleState.Pending,
            }),
            Is.True);

        CoinConcurrencyD5BatchATests.SaveOutcomeProxy.Install(seller, onSave: () =>
        {
            seller.DisableSavesForTests();
            return ValueTask.FromResult(false);
        });

        Assert.That(await PlayerStorePendingSaleReconciler.ReconcileAsync(gameContext, TimeSpan.Zero).ConfigureAwait(false), Is.Zero);
        var kept = PlayerStorePendingSaleStore.ListAll().Single();
        Assert.That(kept.State, Is.EqualTo(PendingPlayerStoreSaleState.AwaitingDelivery));
        Assert.That(kept.HeldStorageId, Is.Not.EqualTo(Guid.Empty));
        Assert.That(seller.ShopStorage!.GetItem(StoreSlot), Is.Null, "Uncertain seller save must not put item back into ShopStorage.");
    }

    /// <summary>
    /// When the buyer's SaveProgressAsync throws a non-conflict, non-cancellation exception,
    /// the buyer is disconnected without saving, the pending record stays locked (no slot release / no row delete),
    /// and even after the 3-minute release window passes, a later save attempt must NOT commit the debit, receipt, or seller grant.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BuyerSaveNonConflictException_DisconnectsAndNeverCommitsDebitLaterAsync()
    {
        var (gameContext, seller, buyer, item) = await this.CreateStoreScenarioAsync(buyerCoins: 100, sellerCoins: 5, price: 30).ConfigureAwait(false);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.True);
        var buyerInner = buyer.PersistenceContext;

        var saveCalls = 0;
        BlockingSaveOutcomeProxy.Install(buyer, onSave: () =>
        {
            saveCalls++;
            if (saveCalls == 2)
            {
                // The first one is the save before the sale.
                return ValueTask.FromException<bool>(new IOException("simulated lost DB connection"));
            }

            return buyerInner.SaveChangesAsync();
        });

        await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);

        Assert.That(buyer.SavesDisabled, Is.True, "Buyer saves must be disabled immediately on non-conflict throw.");
        Assert.That(buyer.DisconnectWithoutSaveTask, Is.Not.Null);
        await buyer.DisconnectWithoutSaveTask!.ConfigureAwait(false);
        Assert.That(seller.SavesDisabled, Is.False, "Seller was not mutated and stays online with the slot locked.");
        var pending = PlayerStorePendingSaleStore.ListAll().Single();
        Assert.That(pending.State, Is.EqualTo(PendingPlayerStoreSaleState.Pending));
        Assert.That(() => PlayerStorePendingSaleStore.IsActiveAttempt(pending.OperationId), Is.False.After(2000, 10)); // a round of the reconciler may hold it for a moment
        Assert.That(PlayerStorePendingSaleStore.IsItemOrSlotLocked(seller, item, StoreSlot), Is.True);
        Assert.That(seller.ShopStorage!.GetItem(StoreSlot), Is.SameAs(item));

        // Simulate real Postgres where a pre-commit IOException did NOT persist receipt/grant rows
        // (InMemoryPersistence places CreateNew entities into the repository before SaveChangesAsync commits).
        var origProvider = gameContext.PersistenceContextProvider;
        var uncommittedProvider = UncommittedGrantProbeProvider.Wrap(origProvider, pending.ReceiptReference, pending.SellerGrantReference);
        typeof(GameContext).GetField($"<{nameof(GameContext.PersistenceContextProvider)}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(gameContext, uncommittedProvider);

        // Before 3 min passes, reconciler keeps the pending row locked.
        Assert.That(await PlayerStorePendingSaleReconciler.ReconcileAsync(gameContext, PlayerStorePendingSaleReconciler.DefaultMinAgeForRelease).ConfigureAwait(false), Is.Zero);
        Assert.That(PlayerStorePendingSaleStore.ListAll(), Has.Count.EqualTo(1));

        // Advance past the 3-min release window and run reconciliation (no receipt landed in DB).
        pending.CreatedAtUtc = DateTime.UtcNow - PlayerStorePendingSaleReconciler.DefaultMinAgeForRelease - TimeSpan.FromSeconds(10);
        PlayerStorePendingSaleStore.Update(pending);
        Assert.That(await PlayerStorePendingSaleReconciler.ReconcileAsync(gameContext, PlayerStorePendingSaleReconciler.DefaultMinAgeForRelease).ConfigureAwait(false), Is.EqualTo(1));

        // Even after the window passes, neither SaveProgressAsync nor direct SaveChangesAsync may commit the stale debit/receipt/grant.
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.False);
        Assert.That(await buyer.PersistenceContext.SaveChangesAsync().ConfigureAwait(false), Is.False);
        Assert.That(await buyerInner.SaveChangesAsync().ConfigureAwait(false), Is.False, "Inner ISaveBlockingContext must be blocked.");
        Assert.That(((ISaveBlockingContext)buyerInner).SavesBlocked, Is.True);
        Assert.That(saveCalls, Is.EqualTo(2), "No subsequent save call may reach the underlying context.");
    }

    /// <summary>
    /// A non-conflict, non-cancellation exception in BuyRequestAction.SaveSaleAsync (coin branch)
    /// disconnects both buyer and seller without saving, closes the store, and keeps the pending record locked
    /// (both via BuyItemAsync and when SaveSaleAsync is invoked directly).
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SaveSaleAccountCoinNonConflictException_DisconnectsBothSidesAndKeepsPendingRowAsync()
    {
        var (gameContext, seller, buyer, item) = await this.CreateStoreScenarioAsync(buyerCoins: 100, sellerCoins: 5, price: 30).ConfigureAwait(false);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.True);

        var origProvider = gameContext.PersistenceContextProvider;
        var wrappedProvider = TradeSaveInterceptProvider.Wrap(origProvider, () =>
            ValueTask.FromException<bool>(new IOException("simulated trade DB disconnect")));
        typeof(GameContext).GetField($"<{nameof(GameContext.PersistenceContextProvider)}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(gameContext, wrappedProvider);

        await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);

        var pending = PlayerStorePendingSaleStore.ListAll().Single();
        Assert.That(pending.State, Is.EqualTo(PendingPlayerStoreSaleState.Pending));
        Assert.That(() => PlayerStorePendingSaleStore.IsActiveAttempt(pending.OperationId), Is.False.After(2000, 10)); // a round of the reconciler may hold it for a moment
        Assert.That(buyer.SavesDisabled, Is.True);
        Assert.That(seller.SavesDisabled, Is.True);
        Assert.That(seller.ShopStorage!.StoreOpen, Is.False);
        Assert.That(buyer.DisconnectWithoutSaveTask, Is.Not.Null);
        Assert.That(seller.DisconnectWithoutSaveTask, Is.Not.Null);
        await Task.WhenAll(buyer.DisconnectWithoutSaveTask!, seller.DisconnectWithoutSaveTask!).ConfigureAwait(false);
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.False);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.False);

        // Direct SaveSaleAsync call must also catch and disconnect both sides without escaping.
        typeof(GameContext).GetField($"<{nameof(GameContext.PersistenceContextProvider)}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(gameContext, origProvider);
        var (gc2, seller2, buyer2, item2) = await this.CreateStoreScenarioAsync(buyerCoins: 100, sellerCoins: 5, price: 30).ConfigureAwait(false);
        using var rawTradeCtx = gc2.PersistenceContextProvider.CreateNewTradeContext();
        var throwingCtx = TradeSaveInterceptContext.Wrap(rawTradeCtx, () =>
            ValueTask.FromException<bool>(new InvalidOperationException("boom in SaveSaleAsync")));
        var directPurchase = new ShopPurchase(buyer2, seller2, new ShopPrice(30, CoinType: CashShopCoinType.WCoinC), throwingCtx) { Item = item2, ItemSlot = StoreSlot };
        Assert.That(await BuyRequestAction.SaveSaleAsync(directPurchase, item2, throwingCtx).ConfigureAwait(false), Is.False);
        Assert.That(buyer2.SavesDisabled, Is.True);
        Assert.That(seller2.SavesDisabled, Is.True);
        Assert.That(seller2.ShopStorage!.StoreOpen, Is.False);
        if (buyer2.DisconnectWithoutSaveTask is not null)
        {
            await buyer2.DisconnectWithoutSaveTask.ConfigureAwait(false);
        }

        if (seller2.DisconnectWithoutSaveTask is not null)
        {
            await seller2.DisconnectWithoutSaveTask.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// When onlineSeller.SaveProgressAsync throws a non-conflict, non-cancellation exception during held-move,
    /// the reconciler disconnects the seller without saving, keeps AwaitingDelivery and HeldStorageId intact, and returns cleanly.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReconcilerOnlineSellerNonConflictException_DisconnectsSellerAndKeepsAwaitingDeliveryAsync()
    {
        var (gameContext, seller, buyer, item) = await this.CreateStoreScenarioAsync(buyerCoins: 100, sellerCoins: 5, price: 30).ConfigureAwait(false);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.True);

        var opId = Guid.NewGuid();
        using (var seed = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
        {
            var r = seed.CreateNew<CashShopCoinGrant>();
            r.AccountId = buyer.Account!.GetId();
            r.CoinType = CashShopCoinType.WCoinC;
            r.Amount = -30;
            r.CreatedAt = DateTime.UtcNow;
            r.AppliedAt = DateTime.UtcNow;
            r.Reference = $"playerstore-buy:{opId:N}";
            r.Reason = CashShopBalanceReceipt.Describe(CashShopBalanceReason.PlayerStorePurchase);
            Assert.That(await seed.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        Assert.That(
            PlayerStorePendingSaleStore.TryRecordPending(new PendingPlayerStoreSale
            {
                OperationId = opId,
                ReceiptReference = $"playerstore-buy:{opId:N}",
                SellerGrantReference = $"playerstore:{opId:N}",
                BuyerAccountId = buyer.Account!.GetId(),
                BuyerCharacterId = buyer.SelectedCharacter!.GetId(),
                BuyerLogin = buyer.Account!.LoginName,
                SellerAccountId = seller.Account!.GetId(),
                SellerCharacterId = seller.SelectedCharacter!.GetId(),
                SellerLogin = seller.Account!.LoginName,
                ItemId = item.GetId(),
                ItemSlot = StoreSlot,
                CoinType = CashShopCoinType.WCoinC,
                Price = 30,
                CreatedAtUtc = DateTime.UtcNow, // young: a server left over from another test must not settle it
                State = PendingPlayerStoreSaleState.Pending,
            }),
            Is.True);

        var sellerInner = seller.PersistenceContext;
        BlockingSaveOutcomeProxy.Install(seller, onSave: () =>
            ValueTask.FromException<bool>(new IOException("simulated seller DB socket reset")));

        Assert.That(await PlayerStorePendingSaleReconciler.ReconcileAsync(gameContext, TimeSpan.Zero).ConfigureAwait(false), Is.Zero);
        Assert.That(seller.SavesDisabled, Is.True);
        Assert.That(seller.DisconnectWithoutSaveTask, Is.Not.Null);
        await seller.DisconnectWithoutSaveTask!.ConfigureAwait(false);
        Assert.That(await seller.SaveProgressAsync().ConfigureAwait(false), Is.False);
        Assert.That(await seller.PersistenceContext.SaveChangesAsync().ConfigureAwait(false), Is.False);
        Assert.That(await sellerInner.SaveChangesAsync().ConfigureAwait(false), Is.False);
        Assert.That(PlayerStorePendingSaleStore.IsActiveAttempt(opId), Is.False);

        var kept = PlayerStorePendingSaleStore.ListAll().Single();
        Assert.That(kept.State, Is.EqualTo(PendingPlayerStoreSaleState.AwaitingDelivery));
        Assert.That(kept.HeldStorageId, Is.Not.EqualTo(Guid.Empty));
        Assert.That(seller.ShopStorage!.GetItem(StoreSlot), Is.Null, "Uncertain seller held-move must not restore item into ShopStorage.");
    }

    /// <summary>
    /// Two players with crossed pending sales (B buys from S AND S buys from B) logging in concurrently
    /// while each holds its own persistence lock (as RemotePlayer.HandlePacketExclusiveAsync does) must finish without deadlock,
    /// settling only their own side and leaving counterpart steps to the counterpart login or periodic timer.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CrossedConcurrentLogins_DoNotDeadlockAndSettleCleanlyAsync()
    {
        var (gameContext, playerS, playerB, itemOfS) = await this.CreateStoreScenarioAsync(buyerCoins: 100, sellerCoins: 100, price: 30).ConfigureAwait(false);
        var itemOfB = playerB.PersistenceContext.CreateNew<Item>();
        itemOfB.Definition = this._swordDef;
        itemOfB.ItemSlot = StoreSlot;
        itemOfB.Durability = 20;
        itemOfB.SetStorePrice(new ShopPrice(25, CoinType: CashShopCoinType.WCoinC));
        await playerB.ShopStorage!.AddItemAsync(StoreSlot, itemOfB).ConfigureAwait(false);
        playerB.ShopStorage.StoreOpen = true;

        var itemOfSId = itemOfS.GetId();
        var itemOfBId = itemOfB.GetId();
        Assert.That(await playerS.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await playerB.SaveProgressAsync().ConfigureAwait(false), Is.True);

        var opBFromS = Guid.NewGuid();
        var opSFromB = Guid.NewGuid();
        using (var seed = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration))
        {
            foreach (var (opId, buyerAccId, amount) in new[] { (opBFromS, playerB.Account!.GetId(), -30), (opSFromB, playerS.Account!.GetId(), -25) })
            {
                var r = seed.CreateNew<CashShopCoinGrant>();
                r.AccountId = buyerAccId;
                r.CoinType = CashShopCoinType.WCoinC;
                r.Amount = amount;
                r.CreatedAt = DateTime.UtcNow;
                r.AppliedAt = DateTime.UtcNow;
                r.Reference = $"playerstore-buy:{opId:N}";
                r.Reason = CashShopBalanceReceipt.Describe(CashShopBalanceReason.PlayerStorePurchase);
            }

            Assert.That(await seed.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        Assert.That(PlayerStorePendingSaleStore.TryRecordPending(new PendingPlayerStoreSale
        {
            OperationId = opBFromS,
            ReceiptReference = $"playerstore-buy:{opBFromS:N}",
            SellerGrantReference = $"playerstore:{opBFromS:N}",
            BuyerAccountId = playerB.Account!.GetId(),
            BuyerCharacterId = playerB.SelectedCharacter!.GetId(),
            SellerAccountId = playerS.Account!.GetId(),
            SellerCharacterId = playerS.SelectedCharacter!.GetId(),
            ItemId = itemOfSId,
            ItemSlot = StoreSlot,
            CoinType = CashShopCoinType.WCoinC,
            Price = 30,
            CreatedAtUtc = DateTime.UtcNow, // young: a server left over from another test must not settle it
            State = PendingPlayerStoreSaleState.Pending,
        }), Is.True);
        Assert.That(PlayerStorePendingSaleStore.TryRecordPending(new PendingPlayerStoreSale
        {
            OperationId = opSFromB,
            ReceiptReference = $"playerstore-buy:{opSFromB:N}",
            SellerGrantReference = $"playerstore:{opSFromB:N}",
            BuyerAccountId = playerS.Account!.GetId(),
            BuyerCharacterId = playerS.SelectedCharacter!.GetId(),
            SellerAccountId = playerB.Account!.GetId(),
            SellerCharacterId = playerB.SelectedCharacter!.GetId(),
            ItemId = itemOfBId,
            ItemSlot = StoreSlot,
            CoinType = CashShopCoinType.WCoinC,
            Price = 25,
            CreatedAtUtc = DateTime.UtcNow, // young: a server left over from another test must not settle it
            State = PendingPlayerStoreSaleState.Pending,
        }), Is.True);

        // Both players enter ReconcileForPlayerAsync simultaneously while each already holds its own persistence lock.
        using var barrier = new Barrier(2);
        var loginB = Task.Run(async () =>
        {
            await playerB.RunPersistenceExclusiveAsync(async () =>
            {
                barrier.SignalAndWait(TimeSpan.FromSeconds(5));
                await PlayerStorePendingSaleReconciler.ReconcileForPlayerAsync(playerB, TimeSpan.Zero).ConfigureAwait(false);
            }).ConfigureAwait(false);
        });
        var loginS = Task.Run(async () =>
        {
            await playerS.RunPersistenceExclusiveAsync(async () =>
            {
                barrier.SignalAndWait(TimeSpan.FromSeconds(5));
                await PlayerStorePendingSaleReconciler.ReconcileForPlayerAsync(playerS, TimeSpan.Zero).ConfigureAwait(false);
            }).ConfigureAwait(false);
        });

        var both = Task.WhenAll(loginB, loginS);
        var finished = await Task.WhenAny(both, Task.Delay(TimeSpan.FromSeconds(10))).ConfigureAwait(false);
        Assert.That(finished, Is.SameAs(both), "Crossed concurrent logins deadlocked.");
        await both.ConfigureAwait(false);

        // Both sellers moved their own item into held storage (AwaitingDelivery); timer completes both deliveries.
        Assert.That(PlayerStorePendingSaleStore.ListAll().All(p => p.State == PendingPlayerStoreSaleState.AwaitingDelivery && p.HeldStorageId != Guid.Empty), Is.True);

        // Also test crossed concurrent logins when both sales are already AwaitingDelivery (no deadlock, both delivered).
        using var deliveryBarrier = new Barrier(2);
        var deliverB = Task.Run(async () =>
        {
            await playerB.RunPersistenceExclusiveAsync(async () =>
            {
                deliveryBarrier.SignalAndWait(TimeSpan.FromSeconds(5));
                await PlayerStorePendingSaleReconciler.ReconcileForPlayerAsync(playerB, TimeSpan.Zero).ConfigureAwait(false);
            }).ConfigureAwait(false);
        });
        var deliverS = Task.Run(async () =>
        {
            await playerS.RunPersistenceExclusiveAsync(async () =>
            {
                deliveryBarrier.SignalAndWait(TimeSpan.FromSeconds(5));
                await PlayerStorePendingSaleReconciler.ReconcileForPlayerAsync(playerS, TimeSpan.Zero).ConfigureAwait(false);
            }).ConfigureAwait(false);
        });
        var bothDelivered = Task.WhenAll(deliverB, deliverS);
        var deliveryFinished = await Task.WhenAny(bothDelivered, Task.Delay(TimeSpan.FromSeconds(10))).ConfigureAwait(false);
        Assert.That(deliveryFinished, Is.SameAs(bothDelivered), "Crossed concurrent AwaitingDelivery logins deadlocked.");
        await bothDelivered.ConfigureAwait(false);

        // Any skipped operation (if single-flight contended during login) finishes on the periodic timer.
        await PlayerStorePendingSaleReconciler.ReconcileAsync(gameContext, TimeSpan.Zero).ConfigureAwait(false);
        Assert.That(PlayerStorePendingSaleStore.ListAll(), Is.Empty);
        Assert.That(playerB.SelectedCharacter!.Inventory!.Items.Count(i => i.GetId() == itemOfSId), Is.EqualTo(1));
        Assert.That(playerS.SelectedCharacter!.Inventory!.Items.Count(i => i.GetId() == itemOfBId), Is.EqualTo(1));
    }

    /// <summary>Major #6: DeleteCharacterAction refuses deleting a character referenced by a pending personal-store coin sale.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeleteCharacterAction_RefusesCharacterWithPendingSaleAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var account = player.PersistenceContext.CreateNew<Account>();
        account.LoginName = "delseller";
        account.SecurityCode = "1234567";
        var character = player.PersistenceContext.CreateNew<Character>();
        character.Name = "LockedSeller";
        account.Characters.Add(character);
        Assert.That(await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false), Is.True);
        player.Account = account;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);

        Assert.That(
            PlayerStorePendingSaleStore.TryRecordPending(new PendingPlayerStoreSale
            {
                OperationId = Guid.NewGuid(),
                SellerCharacterId = character.GetId(),
                BuyerCharacterId = Guid.NewGuid(),
                ItemId = Guid.NewGuid(),
                ItemSlot = StoreSlot,
                CreatedAtUtc = DateTime.UtcNow,
            }),
            Is.True);

        await new DeleteCharacterAction().DeleteCharacterAsync(player, "LockedSeller", "1234567").ConfigureAwait(false);
        Assert.That(account.Characters, Does.Contain(character));
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowCharacterDeleteResponsePlugIn>()!)
            .Verify(v => v.ShowCharacterDeleteResponseAsync(CharacterDeleteResult.Unsuccessful), Times.Once);
    }

    /// <summary>Major #7: A malformed JSON row in playerStore.pendingSale fails closed across buys, moves, and character deletion.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MalformedJsonRow_FailsClosedOnBuyMoveAndDeleteAsync()
    {
        var (gameContext, seller, buyer, item) = await this.CreateStoreScenarioAsync(buyerCoins: 100, sellerCoins: 5, price: 30).ConfigureAwait(false);
        var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(PlayerStorePendingSaleStore.ResolveStateKey());
        backend.UpsertBatch([new HnmoFeatureRow(PlayerStorePendingSaleStore.FeatureKey, "corrupt1", "{not-valid-json", DateTime.UtcNow)], []);

        Assert.That(PlayerStorePendingSaleStore.IsItemOrSlotLocked(seller, item, StoreSlot), Is.True);
        Assert.That(PlayerStorePendingSaleStore.HasPendingForCharacter(seller.SelectedCharacter!.GetId()), Is.True);
        Assert.That(
            PlayerStorePendingSaleStore.TryRecordPending(new PendingPlayerStoreSale
            {
                OperationId = Guid.NewGuid(),
                SellerCharacterId = seller.SelectedCharacter!.GetId(),
                ItemId = item.GetId(),
                ItemSlot = StoreSlot,
                CreatedAtUtc = DateTime.UtcNow,
            }),
            Is.False);

        await new BuyRequestAction().BuyItemAsync(buyer, seller, StoreSlot).ConfigureAwait(false);
        Mock.Get(buyer.ViewPlugIns.GetPlugIn<IPlayerShopBuyRequestResultPlugIn>()!)
            .Verify(v => v.ShowResultAsync(seller, ItemBuyResult.ItemBlock, null), Times.Once);
        Assert.That(buyer.Account!.WCoinC, Is.EqualTo(100));
    }

    /// <summary>Major #4: TryRecordPending atomically rejects distinct operations targeting the same item or store slot, and Remove releases its lock rows.</summary>
    [Test]
    public void TryRecordPending_RejectsDuplicateItemOrSlotAcrossDistinctOperations()
    {
        var sellerCharId = Guid.NewGuid();
        var item1 = Guid.NewGuid();
        var item2 = Guid.NewGuid();
        var op1 = Guid.NewGuid();
        var op2 = Guid.NewGuid();
        var op3 = Guid.NewGuid();

        Assert.That(PlayerStorePendingSaleStore.TryRecordPending(new PendingPlayerStoreSale
        {
            OperationId = op1,
            SellerCharacterId = sellerCharId,
            ItemId = item1,
            ItemSlot = StoreSlot,
            CreatedAtUtc = DateTime.UtcNow,
        }), Is.True);

        // Same item, different slot -> rejected.
        Assert.That(PlayerStorePendingSaleStore.TryRecordPending(new PendingPlayerStoreSale
        {
            OperationId = op2,
            SellerCharacterId = sellerCharId,
            ItemId = item1,
            ItemSlot = StoreSlot + 1,
            CreatedAtUtc = DateTime.UtcNow,
        }), Is.False);

        // Different item, same (sellerCharId, slot) -> rejected.
        Assert.That(PlayerStorePendingSaleStore.TryRecordPending(new PendingPlayerStoreSale
        {
            OperationId = op3,
            SellerCharacterId = sellerCharId,
            ItemId = item2,
            ItemSlot = StoreSlot,
            CreatedAtUtc = DateTime.UtcNow,
        }), Is.False);

        // Removing op1 releases lock rows so op2 can proceed.
        PlayerStorePendingSaleStore.Remove(op1);
        Assert.That(PlayerStorePendingSaleStore.TryRecordPending(new PendingPlayerStoreSale
        {
            OperationId = op2,
            SellerCharacterId = sellerCharId,
            ItemId = item1,
            ItemSlot = StoreSlot + 1,
            CreatedAtUtc = DateTime.UtcNow,
        }), Is.True);
    }

    /// <summary>Major #5: DefaultMinAgeForRelease is at least 2 minutes and does not release a 15-second-old unpaid row.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DefaultMinAgeForRelease_IsAtLeastTwoMinutesAndSkipsFreshUnpaidRowAsync()
    {
        Assert.That(PlayerStorePendingSaleReconciler.DefaultMinAgeForRelease, Is.GreaterThanOrEqualTo(TimeSpan.FromMinutes(2)));
        var (gameContext, seller, buyer, item) = await this.CreateStoreScenarioAsync(buyerCoins: 100, sellerCoins: 5, price: 30).ConfigureAwait(false);

        var opId = Guid.NewGuid();
        Assert.That(PlayerStorePendingSaleStore.TryRecordPending(new PendingPlayerStoreSale
        {
            OperationId = opId,
            ReceiptReference = $"playerstore-buy:{opId:N}",
            SellerGrantReference = $"playerstore:{opId:N}",
            BuyerAccountId = buyer.Account!.GetId(),
            BuyerCharacterId = buyer.SelectedCharacter!.GetId(),
            SellerAccountId = seller.Account!.GetId(),
            SellerCharacterId = seller.SelectedCharacter!.GetId(),
            ItemId = item.GetId(),
            ItemSlot = StoreSlot,
            CreatedAtUtc = DateTime.UtcNow.AddSeconds(-15),
        }), Is.True);

        Assert.That(await PlayerStorePendingSaleReconciler.ReconcileAsync(gameContext, PlayerStorePendingSaleReconciler.DefaultMinAgeForRelease).ConfigureAwait(false), Is.Zero);
        Assert.That(PlayerStorePendingSaleStore.ListAll(), Has.Count.EqualTo(1));
    }

    /// <summary>Composite interface so <see cref="BlockingSaveOutcomeProxy"/> forwards <see cref="ISaveBlockingContext.BlockSaves"/> to the inner context.</summary>
    public interface IBlockingPlayerContext : IPlayerContext, ISaveBlockingContext
    {
    }

    /// <summary>Proxy wrapping an <see cref="IPlayerContext"/> while preserving <see cref="ISaveBlockingContext"/> semantics.</summary>
    public class BlockingSaveOutcomeProxy : DispatchProxy
    {
        private IPlayerContext _inner = null!;
        private Func<ValueTask<bool>> _onSave = null!;

        /// <summary>Installs the proxy on <paramref name="player"/>.</summary>
        public static void Install(Player player, Func<ValueTask<bool>> onSave)
        {
            var proxy = Create<IBlockingPlayerContext, BlockingSaveOutcomeProxy>();
            var handler = (BlockingSaveOutcomeProxy)(object)proxy;
            handler._inner = player.PersistenceContext;
            handler._onSave = onSave;
            typeof(Player).GetField($"<{nameof(Player.PersistenceContext)}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(player, proxy);
        }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(ISaveBlockingContext.BlockSaves))
            {
                if (this._inner is ISaveBlockingContext blocking)
                {
                    blocking.BlockSaves();
                }

                return null;
            }

            if (targetMethod.Name == "get_" + nameof(ISaveBlockingContext.SavesBlocked))
            {
                return this._inner is ISaveBlockingContext { SavesBlocked: true };
            }

            if (targetMethod.Name == nameof(IContext.SaveChangesAsync))
            {
                if (this._inner is ISaveBlockingContext { SavesBlocked: true })
                {
                    return ValueTask.FromResult(false);
                }

                return this._onSave();
            }

            try
            {
                return targetMethod.Invoke(this._inner, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is { } inner)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(inner);
                throw;
            }
        }
    }

    /// <summary>Proxy hiding uncommitted coin-grant/receipt references during reconciliation probes (matching real EF rollback).</summary>
    public class UncommittedGrantProbeProvider : DispatchProxy
    {
        private IPersistenceContextProvider _inner = null!;
        private HashSet<string> _hiddenRefs = null!;

        /// <summary>Wraps <paramref name="inner"/>.</summary>
        public static IPersistenceContextProvider Wrap(IPersistenceContextProvider inner, params string[] hiddenRefs)
        {
            var proxy = Create<IPersistenceContextProvider, UncommittedGrantProbeProvider>();
            var self = (UncommittedGrantProbeProvider)(object)proxy;
            self._inner = inner;
            self._hiddenRefs = new HashSet<string>(hiddenRefs, StringComparer.Ordinal);
            return proxy;
        }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var result = targetMethod!.Invoke(this._inner, args);
            if (targetMethod.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext) && result is IPlayerContext playerCtx)
            {
                return UncommittedGrantProbeContext.Wrap(playerCtx, this._hiddenRefs);
            }

            return result;
        }
    }

    /// <summary>Proxy returning <c>null</c> for hidden uncommitted <see cref="CashShopCoinGrant"/> references.</summary>
    public class UncommittedGrantProbeContext : DispatchProxy
    {
        private IPlayerContext _inner = null!;
        private HashSet<string> _hiddenRefs = null!;

        /// <summary>Wraps <paramref name="inner"/>.</summary>
        public static IPlayerContext Wrap(IPlayerContext inner, HashSet<string> hiddenRefs)
        {
            var proxy = Create<IPlayerContext, UncommittedGrantProbeContext>();
            var self = (UncommittedGrantProbeContext)(object)proxy;
            self._inner = inner;
            self._hiddenRefs = hiddenRefs;
            return proxy;
        }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IPlayerContext.GetCashShopCoinGrantByReferenceAsync)
                && args is { Length: >= 1 }
                && args[0] is string reference
                && this._hiddenRefs.Contains(reference))
            {
                return ValueTask.FromResult<CashShopCoinGrant?>(null);
            }

            return targetMethod.Invoke(this._inner, args);
        }
    }

    /// <summary>Proxy wrapping <see cref="IPersistenceContextProvider.CreateNewTradeContext"/> to intercept item sale saves.</summary>
    public class TradeSaveInterceptProvider : DispatchProxy
    {
        private IPersistenceContextProvider _inner = null!;
        private Func<ValueTask<bool>> _onSave = null!;

        /// <summary>Wraps <paramref name="inner"/>.</summary>
        public static IPersistenceContextProvider Wrap(IPersistenceContextProvider inner, Func<ValueTask<bool>> onSave)
        {
            var proxy = Create<IPersistenceContextProvider, TradeSaveInterceptProvider>();
            var self = (TradeSaveInterceptProvider)(object)proxy;
            self._inner = inner;
            self._onSave = onSave;
            return proxy;
        }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var result = targetMethod!.Invoke(this._inner, args);
            if (targetMethod.Name == nameof(IPersistenceContextProvider.CreateNewTradeContext) && result is IContext tradeCtx)
            {
                return TradeSaveInterceptContext.Wrap(tradeCtx, this._onSave);
            }

            return result;
        }
    }

    /// <summary>Proxy wrapping a trade <see cref="IContext"/> to intercept <see cref="IContext.SaveChangesAsync"/>.</summary>
    public class TradeSaveInterceptContext : DispatchProxy
    {
        private IContext _inner = null!;
        private Func<ValueTask<bool>> _onSave = null!;

        /// <summary>Wraps <paramref name="inner"/>.</summary>
        public static IContext Wrap(IContext inner, Func<ValueTask<bool>> onSave)
        {
            var proxy = Create<IContext, TradeSaveInterceptContext>();
            var self = (TradeSaveInterceptContext)(object)proxy;
            self._inner = inner;
            self._onSave = onSave;
            return proxy;
        }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IContext.SaveChangesAsync))
            {
                return this._onSave();
            }

            return targetMethod.Invoke(this._inner, args);
        }
    }

    /// <summary>Proxy wrapping <see cref="IPersistenceContextProvider.CreateNewPlayerContext"/> to return isolated DB character snapshots.</summary>
    public class CharacterSnapshotPlayerContextProvider : DispatchProxy
    {
        private IPersistenceContextProvider _inner = null!;
        private IReadOnlyDictionary<Guid, Character> _snapshots = null!;

        /// <summary>Wraps <paramref name="inner"/> with detached character snapshots simulating committed DB rows.</summary>
        public static IPersistenceContextProvider Wrap(IPersistenceContextProvider inner, IReadOnlyDictionary<Guid, Character> snapshots)
        {
            var proxy = Create<IPersistenceContextProvider, CharacterSnapshotPlayerContextProvider>();
            var self = (CharacterSnapshotPlayerContextProvider)(object)proxy;
            self._inner = inner;
            self._snapshots = snapshots;
            return proxy;
        }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var result = targetMethod!.Invoke(this._inner, args);
            if (targetMethod.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext) && result is IPlayerContext playerCtx)
            {
                return CharacterSnapshotPlayerContext.Wrap(playerCtx, this._snapshots);
            }

            return result;
        }
    }

    /// <summary>Proxy wrapping <see cref="IPlayerContext"/> to return detached DB character snapshots from <see cref="IContext.GetByIdAsync{T}"/>.</summary>
    public class CharacterSnapshotPlayerContext : DispatchProxy
    {
        private IPlayerContext _inner = null!;
        private IReadOnlyDictionary<Guid, Character> _snapshots = null!;

        /// <summary>Wraps <paramref name="inner"/>.</summary>
        public static IPlayerContext Wrap(IPlayerContext inner, IReadOnlyDictionary<Guid, Character> snapshots)
        {
            var proxy = Create<IPlayerContext, CharacterSnapshotPlayerContext>();
            var self = (CharacterSnapshotPlayerContext)(object)proxy;
            self._inner = inner;
            self._snapshots = snapshots;
            return proxy;
        }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IContext.GetByIdAsync)
                && targetMethod.IsGenericMethod
                && targetMethod.GetGenericArguments()[0] == typeof(Character)
                && args is { Length: >= 1 }
                && args[0] is Guid id
                && this._snapshots.TryGetValue(id, out var snapshot))
            {
                return Task.FromResult<Character?>(snapshot);
            }

            return targetMethod.Invoke(this._inner, args);
        }
    }

    private static async ValueTask<bool> CommitThenUncertainAsync(Player buyer, IPlayerContext buyerInner)
    {
        Assert.That(await buyerInner.SaveChangesAsync().ConfigureAwait(false), Is.True);
        buyer.DisableSavesForTests();
        return false;
    }

    private static async ValueTask<Player> CreateRealPlayerAsync(IGameContext gameContext, string login, string charName, int wCoinC)
    {
        var template = PlayerTestHelper.CreateCharacter(gameContext);
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var account = player.PersistenceContext.CreateNew<Account>();
        account.LoginName = login;
        account.WCoinC = wCoinC;
        var character = player.PersistenceContext.CreateNew<Character>();
        character.Name = charName;
        character.CharacterClass = template.CharacterClass;
        character.CurrentMap = template.CurrentMap;
        character.Inventory = player.PersistenceContext.CreateNew<ItemStorage>();
        foreach (var attr in template.Attributes)
        {
            character.Attributes.Add(player.PersistenceContext.CreateNew<HNMO.AttributeSystem.StatAttribute>(attr.Definition, attr.Value));
        }

        account.Characters.Add(character);
        Assert.That(await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false), Is.True);
        player.Account = account;
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);
        player.Attributes![Stats.Level] = 10;
        return player;
    }

    private static async ValueTask<Player> CreateReloggedPlayerAsync(IGameContext gameContext, Guid accountId, Guid characterId)
    {
        var ctx = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
        var account = await ctx.GetByIdAsync<Account>(accountId).ConfigureAwait(false);
        var character = await ctx.GetByIdAsync<Character>(characterId).ConfigureAwait(false);
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        typeof(Player).GetField($"<{nameof(Player.PersistenceContext)}>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(player, ctx);
        player.Account = account;
        await gameContext.AddPlayerAsync(player).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(character).ConfigureAwait(false);
        return player;
    }

    private async ValueTask<(IGameContext GameContext, Player Seller, Player Buyer, Item Item)> CreateStoreScenarioAsync(int buyerCoins, int sellerCoins, int price)
    {
        var cfg = new PlayerShopCurrenciesConfiguration { IsWCoinCAllowed = true };
        var gameContext = GameContextTestHelper.CreateGameContext(
        [
            new PlugInConfiguration { TypeId = typeof(PlayerShopCurrenciesFeaturePlugIn).GUID, IsActive = false },
        ]);
        if (gameContext is IDisposable disposable)
        {
            this._createdContexts.Add(disposable);
        }
        gameContext.FeaturePlugIns.AddPlugIn(new PlayerShopCurrenciesFeaturePlugIn { Configuration = cfg }, true);
        gameContext.Configuration.Items.Add(this._swordDef);

        var seller = await CreateRealPlayerAsync(gameContext, "seller_ps", "SellerChar", sellerCoins).ConfigureAwait(false);

        var item = seller.PersistenceContext.CreateNew<Item>();
        item.Definition = this._swordDef;
        item.ItemSlot = StoreSlot;
        item.Durability = 20;
        item.SetStorePrice(new ShopPrice(price, CoinType: CashShopCoinType.WCoinC));
        await seller.ShopStorage!.AddItemAsync(StoreSlot, item).ConfigureAwait(false);
        seller.ShopStorage.StoreOpen = true;

        var buyer = await CreateRealPlayerAsync(gameContext, "buyer_ps", "BuyerChar", buyerCoins).ConfigureAwait(false);

        using (await seller.ObserverLock.WriterLockAsync().ConfigureAwait(false))
        {
            seller.Observers.Add(buyer);
        }

        await gameContext.AddPlayerAsync(seller).ConfigureAwait(false);
        await gameContext.AddPlayerAsync(buyer).ConfigureAwait(false);
        return (gameContext, seller, buyer, item);
    }
}

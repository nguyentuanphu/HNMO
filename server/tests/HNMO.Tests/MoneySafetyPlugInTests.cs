// <copyright file="MoneySafetyPlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.ItemStacks;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// 1.0.9 Money Safety tests (M2, M3, M4, M5) across <see cref="MarketPlugIn"/>,
/// <see cref="JewelBankPlugIn"/>, <see cref="ItemStackPlugIn"/>, <see cref="MultiVaultPlugIn"/>,
/// <see cref="AccountCoinShopCurrencyExchange"/>, <see cref="GiftCodeRewards"/>, and <see cref="GiftCodesPlugIn"/>.
/// </summary>
[TestFixture]
[NonParallelizable]
[Category("MoneyAudit")]
public sealed class MoneySafetyPlugInTests
{
    private string _dir = string.Empty;

    /// <summary>Creates an isolated temp folder.</summary>
    [SetUp]
    public void SetUp()
    {
        this._dir = Path.Combine(Path.GetTempPath(), $"hnmo-ms-plugin-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._dir);
    }

    /// <summary>Cleans up the temp folder.</summary>
    [TearDown]
    public void TearDown()
    {
        PlayerStorePendingSaleStore.ClearActiveAttemptsForTests();
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        if (Directory.Exists(this._dir))
        {
            Directory.Delete(this._dir, recursive: true);
        }
    }

    /// <summary>M2: Failed immediate seller coin payout queues a durable retry record reconciled automatically on tick/login.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarketPlugIn_SellerCoinPayoutFailureQueuesDurableRetryAndReconcilesOnLoginAsync()
    {
        var stateFile = Path.Combine(this._dir, "hnmo-state.json");
        var cfg = new MarketConfiguration { FileName = stateFile, FeePercent = 10, AllowWCoinC = true, SafeZoneOnly = false, AccessFee = 0, BuyerAccessFee = 0 };
        var plugInCfg = new PlugInConfiguration { TypeId = typeof(MarketPlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(cfg) };
        var context = GameContextTestHelper.CreateGameContext([plugInCfg]);
        var market = MarketPlugIn.Get(context)!;

        // Seller doesn't exist in DB yet -> immediate MissionCoinGranter.GrantOnceAsync fails with NoAccount -> queued durably!
        var engine = market.GetEngine();
        engine.CreateListing("lateSeller", "LateSellerChar", new MarketItemSnapshot { Group = 14, Number = 13, NameEn = "Bless", NameVi = "Ước Nguyện" }, MarketCurrency.WCoinC, 200, DateTime.UtcNow, out var listing);

        var buyer = await CreateOnlinePlayerAsync(context, "buyer1", "BuyerChar", wCoinC: 500).ConfigureAwait(false);
        await market.BuyAsync(buyer, listing!.Id).ConfigureAwait(false);

        Assert.That(buyer.Account!.WCoinC, Is.EqualTo(300));
        var owed = engine.PeekPendingCoinPayouts("lateSeller");
        Assert.That(owed, Has.Count.EqualTo(1));
        Assert.That(owed[0].NetAmount, Is.EqualTo(180));

        // Now seller account exists and logs in -> PlayerStateChangedAsync reconciles the queued coin payout once!
        var seller = await CreateOnlinePlayerAsync(context, "lateSeller", "LateSellerChar", wCoinC: 0).ConfigureAwait(false);
        await market.PlayerStateChangedAsync(seller, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        await seller.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);

        Assert.That(engine.PeekPendingCoinPayouts("lateSeller"), Is.Empty);
        Assert.That(seller.Account!.WCoinC, Is.EqualTo(180));
    }

    /// <summary>M3 + M5: Uncertain Zen buy leaves PendingPurchase and reconciles cleanly via AssetOperation proof without double debit or stuck listing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarketPlugIn_UncertainZenPurchaseReconcilesViaAssetOperationProofOnTickAsync()
    {
        var stateFile = Path.Combine(this._dir, "hnmo-state.json");
        var cfg = new MarketConfiguration { FileName = stateFile, FeePercent = 10, AllowZen = true, SafeZoneOnly = false, AccessFee = 0, BuyerAccessFee = 0 };
        var plugInCfg = new PlugInConfiguration { TypeId = typeof(MarketPlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(cfg) };
        var context = GameContextTestHelper.CreateGameContext([plugInCfg]);
        var market = MarketPlugIn.Get(context)!;

        var engine = market.GetEngine();
        engine.CreateListing("seller1", "SellerChar", new MarketItemSnapshot { Group = 14, Number = 13, NameEn = "Bless", NameVi = "Ước Nguyện" }, MarketCurrency.Zen, 1000, DateTime.UtcNow, out var listing);

        var buyer = await CreateOnlinePlayerAsync(context, "buyer1", "BuyerChar", zen: 5000).ConfigureAwait(false);
        market.CommitForTests = async (p, req) =>
        {
            await p.PersistenceContext.SaveChangesWithAssetOperationAsync(req).ConfigureAwait(false);
            return null; // Simulate lost DB answer after commit!
        };

        await market.BuyAsync(buyer, listing!.Id).ConfigureAwait(false);
        market.CommitForTests = null;

        Assert.That(buyer.SavesDisabled, Is.True);
        Assert.That(engine.ListPendingPurchases(), Has.Count.EqualTo(1));
        var pending = engine.ListPendingPurchases().Single();
        await buyer.DisconnectWithoutSaveTask!.ConfigureAwait(false);

        // Age the pending record and run tick reconciliation.
        engine.Store.Mutate(d =>
        {
            d.PendingPurchases.Single().CreatedAtUtc = DateTime.UtcNow.AddMinutes(-5);
            return (true, true);
        });
        market.ForceStart();
        await market.ExecuteTaskAsync((GameContext)context).ConfigureAwait(false);

        Assert.That(engine.ListPendingPurchases(), Is.Empty);
        Assert.That(engine.PeekDeliveries("buyer1"), Has.Count.EqualTo(1));
        Assert.That(engine.PeekZenPayouts("seller1").Single().NetZen, Is.EqualTo(900));
        using var check = context.PersistenceContextProvider.CreateNewPlayerContext(context.Configuration);
        Assert.That(await check.GetAssetOperationAsync(pending.AttemptId).ConfigureAwait(false), Is.Not.Null);
    }

    /// <summary>M5 + H2: Coin buy pre-commit <see cref="PersistenceConflictException"/> rolls back exact price and restores listing; unknown-outcome <see cref="InvalidOperationException"/> propagates without refunding or restoring the listing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarketPlugIn_CoinBuySaveThrowsRollsBackExactPriceAndRestoresListingAsync()
    {
        var stateFile = Path.Combine(this._dir, "hnmo-state.json");
        var cfg = new MarketConfiguration { FileName = stateFile, FeePercent = 10, AllowWCoinC = true, SafeZoneOnly = false, AccessFee = 0, BuyerAccessFee = 0 };
        var plugInCfg = new PlugInConfiguration { TypeId = typeof(MarketPlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(cfg) };
        var hook = new SaveFailHook();
        var context = CreateGameContextWithProvider(hook.Provider, [plugInCfg]);
        var market = MarketPlugIn.Get(context)!;

        var engine = market.GetEngine();
        engine.CreateListing("seller1", "SellerChar", new MarketItemSnapshot { Group = 14, Number = 13, NameEn = "Bless", NameVi = "Ước Nguyện" }, MarketCurrency.WCoinC, 200, DateTime.UtcNow, out var listing);

        var buyer = await CreateOnlinePlayerAsync(context, "buyer1", "BuyerChar", wCoinC: 500).ConfigureAwait(false);
        var unknownBuyer = await CreateOnlinePlayerAsync(context, "buyer2", "BuyerChar2", wCoinC: 500).ConfigureAwait(false);

        // 1) Pre-commit PersistenceConflictException rolls back buyer coins, deletes receipt, and restores listing.
        hook.ShouldThrowOnSave = true;
        hook.ExceptionFactory = () => new PersistenceConflictException(new InvalidOperationException("Simulated pre-commit conflict"));

        await market.BuyAsync(buyer, listing!.Id).ConfigureAwait(false);

        Assert.That(buyer.Account!.WCoinC, Is.EqualTo(500), "Exact debited price must be rolled back.");
        Assert.That(engine.ListPendingPurchases(), Is.Empty);
        Assert.That(engine.Store.Read(d => d.Listings.Any(l => l.Id == listing.Id)), Is.True, "Claimed listing must be restored.");
        hook.ShouldThrowOnSave = false;
        hook.ExceptionFactory = null;
        Assert.That(await buyer.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await buyer.PersistenceContext.GetLatestCashShopCoinGrantsAsync(buyer.Account.GetId(), 10).ConfigureAwait(false), Is.Empty);

        // 2) Unknown-outcome InvalidOperationException propagates without refunding coins or restoring the listing.
        hook.ShouldThrowOnSave = true;
        Assert.ThrowsAsync<InvalidOperationException>(async () => await market.BuyAsync(unknownBuyer, listing.Id).ConfigureAwait(false));
        Assert.That(unknownBuyer.Account!.WCoinC, Is.EqualTo(300), "Unknown commit outcome must not refund buyer coins.");
        Assert.That(engine.ListPendingPurchases(), Has.Count.EqualTo(1), "PendingPurchase must stay for reconciliation.");
        Assert.That(engine.Store.Read(d => d.Listings.Any(l => l.Id == listing.Id)), Is.False, "Listing must not be restored after unknown payment outcome.");
        Assert.That(await unknownBuyer.PersistenceContext.GetPendingCashShopCoinGrantsAsync(unknownBuyer.Account.GetId()).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>M5 + H2: ListItemAsync rolls back on pre-commit <see cref="PersistenceConflictException"/>, tells the seller about an unknown outcome without rollback, and keeps listing/held item/fee on <c>SavesDisabled</c>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarketPlugIn_ListItemSaveThrows_RollsBackListingHeldItemAndZenFeeAsync()
    {
        var stateFile = Path.Combine(this._dir, "mkt-list.json");
        var cfg = new MarketConfiguration { FileName = stateFile, ListingZenFee = 150, AllowWCoinC = true, SafeZoneOnly = false, AccessFee = 0, BuyerAccessFee = 0 };
        var hook = new SaveFailHook();
        var context = CreateGameContextWithProvider(hook.Provider, [new PlugInConfiguration { TypeId = typeof(MarketPlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(cfg) }]);
        var bless = new BasicModel.ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1, IsActive = true };
        context.Configuration.Items.Add(bless);

        var sellerConflict = await CreateOnlinePlayerAsync(context, "seller1", "Seller1", zen: 1000).ConfigureAwait(false);
        var item1 = sellerConflict.PersistenceContext.CreateNew<Item>();
        item1.Definition = bless;
        item1.Durability = 1;
        await sellerConflict.Inventory!.AddItemAsync(InventoryConstants.EquippableSlotsCount, item1).ConfigureAwait(false);

        var market = MarketPlugIn.Get(context)!;
        hook.ShouldThrowOnSave = true;
        hook.ExceptionFactory = () => new PersistenceConflictException(new InvalidOperationException("Simulated pre-commit conflict"));

        await market.ListItemAsync(sellerConflict, InventoryConstants.EquippableSlotsCount, MarketCurrency.WCoinC, 200).ConfigureAwait(false);

        Assert.That(sellerConflict.Money, Is.EqualTo(1000), "Listing Zen fee must be rolled back on pre-commit conflict.");
        Assert.That(market.GetEngine().Store.Read(d => d.Listings), Is.Empty, "Listing must be withdrawn on pre-commit conflict.");
        Assert.That(sellerConflict.Inventory.GetItem(InventoryConstants.EquippableSlotsCount), Is.Not.Null, "Held item must be returned to bag on pre-commit conflict.");

        // Unknown-outcome exception is told to the seller without withdrawing listing, releasing held item, or refunding fee.
        hook.ShouldThrowOnSave = false;
        hook.ExceptionFactory = null;
        var sellerUnknown = await CreateOnlinePlayerAsync(context, "seller2", "Seller2", zen: 1000).ConfigureAwait(false);
        var item2 = sellerUnknown.PersistenceContext.CreateNew<Item>();
        item2.Definition = bless;
        item2.Durability = 1;
        await sellerUnknown.Inventory!.AddItemAsync(InventoryConstants.EquippableSlotsCount, item2).ConfigureAwait(false);
        hook.ShouldThrowOnSave = true;

        await market.ListItemAsync(sellerUnknown, InventoryConstants.EquippableSlotsCount, MarketCurrency.WCoinC, 200).ConfigureAwait(false);
        Moq.Mock.Get(sellerUnknown.ViewPlugIns.GetPlugIn<HNMO.GameLogic.Views.IShowMessagePlugIn>()!).Verify(
            p => p.ShowMessageAsync(Moq.It.Is<string>(m => m.Contains("relog", StringComparison.Ordinal)), Moq.It.IsAny<HNMO.Interfaces.MessageType>()),
            Moq.Times.Once,
            "The seller is told that the outcome isn't known.");
        Assert.That(sellerUnknown.Money, Is.EqualTo(850), "Zen fee must not be refunded on unknown save outcome.");
        Assert.That(market.GetEngine().Store.Read(d => d.Listings.Count(l => l.SellerLogin == "seller2")), Is.EqualTo(1), "Listing must stay on unknown save outcome.");
        Assert.That(sellerUnknown.Inventory.GetItem(InventoryConstants.EquippableSlotsCount), Is.Null, "Held item must not be returned to bag on unknown save outcome.");

        // Uncertain coordinated save (false + SavesDisabled) leaves listing, held item, and fee intact.
        hook.ShouldThrowOnSave = false;
        var sellerDisabled = await CreateOnlinePlayerAsync(context, "seller3", "Seller3", zen: 1000).ConfigureAwait(false);
        var item3 = sellerDisabled.PersistenceContext.CreateNew<Item>();
        item3.Definition = bless;
        item3.Durability = 1;
        await sellerDisabled.Inventory!.AddItemAsync(InventoryConstants.EquippableSlotsCount, item3).ConfigureAwait(false);
        CoinConcurrencyD5BatchATests.SaveOutcomeProxy.Install(sellerDisabled, onSave: () =>
        {
            sellerDisabled.DisableSavesForTests();
            return ValueTask.FromResult(false);
        });

        await market.ListItemAsync(sellerDisabled, InventoryConstants.EquippableSlotsCount, MarketCurrency.WCoinC, 200).ConfigureAwait(false);
        Assert.That(sellerDisabled.Money, Is.EqualTo(850), "Zen fee must not be refunded when SavesDisabled is set.");
        Assert.That(market.GetEngine().Store.Read(d => d.Listings.Count(l => l.SellerLogin == "seller3")), Is.EqualTo(1), "Listing must stay when SavesDisabled is set.");
        Assert.That(sellerDisabled.Inventory.GetItem(InventoryConstants.EquippableSlotsCount), Is.Null, "Held item must not be returned to bag when SavesDisabled is set.");
    }

    /// <summary>PR #766 review #4: <see cref="MarketReconciler.DefaultMinAgeForRelease"/> is at least 3 minutes and skips a 15-second-old website pending purchase.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarketReconciler_DefaultMinAgeForRelease_IsAtLeastThreeMinutesAndSkipsFifteenSecondRowAsync()
    {
        Assert.That(MarketReconciler.DefaultMinAgeForRelease, Is.GreaterThanOrEqualTo(TimeSpan.FromMinutes(3)));
        var cfg = new MarketConfiguration { FileName = Path.Combine(this._dir, "mkt-age.json"), AllowWCoinC = true, AllowWebsite = true };
        var engine = new MarketEngine(cfg, MarketStore.Open(cfg.FileName), enabled: true);
        engine.CreateListing("seller", "S1", new MarketItemSnapshot { Group = 14, Number = 13, NameEn = "Bless", NameVi = "Ước Nguyện" }, MarketCurrency.WCoinC, 100, DateTime.UtcNow, out var listing);
        var (claim, pending) = engine.TryClaimAndRecordPendingPurchase(Guid.NewGuid(), "buyer", listing!.Id, "website", DateTime.UtcNow.AddSeconds(-15));
        Assert.That(claim.Result, Is.EqualTo(MarketClaimResult.Claimed));
        Assert.That(pending, Is.Not.Null);

        var provider = new InMemoryPersistenceContextProvider();
        var resolved = await MarketReconciler.ReconcilePendingPurchasesAsync(
            engine,
            provider,
            null,
            new GameConfiguration(),
            NullLogger.Instance,
            MarketReconciler.DefaultMinAgeForRelease).ConfigureAwait(false);

        Assert.That(resolved, Is.Zero);
        Assert.That(engine.ListPendingPurchases(), Has.Count.EqualTo(1));
    }

    /// <summary>PR #766 review #8: <see cref="MarketPlugIn"/> refuses upfront when <c>player.SavesDisabled</c> is set on access and coin purchase branches.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarketPlugIn_UpfrontSavesDisabled_RefusesAccessAndBuyerCoinPaymentAsync()
    {
        var cfg = new MarketConfiguration { FileName = Path.Combine(this._dir, "mkt-sd.json"), AccessFee = 50, AccessFeeCoinType = CashShopCoinType.WCoinC, BuyerAccessFee = 0, AllowWCoinC = true, SafeZoneOnly = false };
        var context = GameContextTestHelper.CreateGameContext([new PlugInConfiguration { TypeId = typeof(MarketPlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(cfg) }]);
        var buyer = await CreateOnlinePlayerAsync(context, "sd_buyer", "SdBuyer", wCoinC: 500).ConfigureAwait(false);
        var market = MarketPlugIn.Get(context)!;
        market.GetEngine().CreateListing("other", "O1", new MarketItemSnapshot { Group = 14, Number = 13, NameEn = "Bless", NameVi = "Ước Nguyện" }, MarketCurrency.WCoinC, 100, DateTime.UtcNow, out var listing);
        buyer.DisableSavesForTests();

        await market.PayAccessAsync(buyer, seller: true).ConfigureAwait(false);
        Assert.That(buyer.Account!.WCoinC, Is.EqualTo(500));
        Assert.That(market.GetEngine().HasAccess("sd_buyer"), Is.False);

        await market.BuyAsync(buyer, listing!.Id).ConfigureAwait(false);
        Assert.That(buyer.Account.WCoinC, Is.EqualTo(500));
        Assert.That(market.GetEngine().Store.Read(d => d.Listings.Any(l => l.Id == listing.Id)), Is.True);
        Assert.That(market.GetEngine().ListPendingPurchases(), Is.Empty);
    }

    /// <summary>PR #766 review #1: <see cref="EscrowContractsPlugIn"/> keeps contract/held item/Zen/coins on <c>SavesDisabled</c> in create and Direct VND reserve.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EscrowContractsPlugIn_SavesDisabledOnCreateAndDirectVndReserve_DoesNotRollbackAsync()
    {
        var cfg = new EscrowConfiguration
        {
            Enabled = true,
            DirectVndEnabled = true,
            DirectVndComplianceAcknowledged = true,
            DirectVndServiceFeeCoins = 25,
            DirectVndServiceFeeCurrency = EscrowCurrency.WCoinC,
            DirectVndFeePayer = EscrowFeePayer.Buyer,
            RequireSecondPassword = false,
            MinAccountAgeDays = 0,
            FileName = Path.Combine(this._dir, "escrow-sd.json"),
        };
        var context = GameContextTestHelper.CreateGameContext([new PlugInConfiguration { TypeId = typeof(EscrowContractsPlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(cfg) }]);
        var escrow = EscrowContractsPlugIn.Get(context)!;

        // 1) CreateContractCoreAsync with uncertain save (false + SavesDisabled) must NOT withdraw contract or refund Zen.
        var seller = await CreateOnlinePlayerAsync(context, "esc_s1", "EscS1", wCoinC: 500, zen: 50_000).ConfigureAwait(false);
        seller.Account!.RegistrationDate = DateTime.UtcNow.AddYears(-1);
        CoinConcurrencyD5BatchATests.SaveOutcomeProxy.Install(seller, onSave: () =>
        {
            seller.DisableSavesForTests();
            return ValueTask.FromResult(false);
        });
        var createPayload = JsonSerializer.Serialize(new
        {
            escrowedZen = 10_000,
            priceCurrency = "WCoinC",
            priceAmount = 100,
            confirmHighValue = true,
        });
        await escrow.HandlePacketAsync(seller, 1, createPayload).ConfigureAwait(false);
        Assert.That(escrow.GetEngine().Store.Read(d => d.Contracts.Count(c => c.SellerLogin == "esc_s1")), Is.EqualTo(1), "Contract must NOT be withdrawn when SavesDisabled is set.");
        Assert.That(seller.Money, Is.EqualTo(40_000), "Zen must NOT be refunded when SavesDisabled is set.");

        // 2) ReserveDirectVndFromPlayerAsync with uncertain save (false + SavesDisabled) must NOT release reservation or refund fee coins.
        var direct = escrow.GetDirectEngine();
        var vndContract = direct.CreateDirectVndContract("other_s", "OtherS", string.Empty, null, 1_000, null, 300_000, "970436", "VCB", "123456", "OTHER", 0, null, 24, true, DateTime.UtcNow).Contract!;
        var buyer = await CreateOnlinePlayerAsync(context, "esc_b1", "EscB1", wCoinC: 200, zen: 5_000).ConfigureAwait(false);
        buyer.Account!.RegistrationDate = DateTime.UtcNow.AddYears(-1);
        CoinConcurrencyD5BatchATests.SaveOutcomeProxy.Install(buyer, onSave: () =>
        {
            buyer.DisableSavesForTests();
            return ValueTask.FromResult(false);
        });
        var reservePayload = JsonSerializer.Serialize(new { contractId = vndContract.ContractId });
        await escrow.HandlePacketAsync(buyer, 6, reservePayload).ConfigureAwait(false);
        var after = escrow.GetEngine().Store.Read(d => d.Contracts.Single(c => c.ContractId == vndContract.ContractId));
        Assert.That(after.Status, Is.EqualTo(EscrowContractStatus.ReservedForPayment), "Reservation must NOT be released when SavesDisabled is set.");
        Assert.That(after.AcceptedByLogin, Is.EqualTo("esc_b1"));
        Assert.That(buyer.Account.WCoinC, Is.EqualTo(175), "Service fee coins must NOT be refunded when SavesDisabled is set.");
    }

    /// <summary>M5 + H2: All 5 economy mutations roll back exact price on pre-commit <see cref="PersistenceConflictException"/> and refuse to refund coins or undo state on unknown-outcome <see cref="InvalidOperationException"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task M5_AllEconomyMutationsRollBackExactPriceOnSaveFailureAsync()
    {
        var hook = new SaveFailHook();
        var marketCfg = new MarketConfiguration { FileName = Path.Combine(this._dir, "mkt.json"), AccessFee = 50, AccessFeeCoinType = CashShopCoinType.WCoinC };
        var stackCfg = new ItemStackConfiguration { Enabled = true, UnlockCoinType = CashShopCoinType.WCoinC, Kinds = [new ItemStackKind { Key = "bless", NameEn = "Bless", NameVi = "Ước Nguyện", UnlockPrice = 80, Limit = 30 }] };
        var vaultCfg = new MultiVaultConfiguration { Enabled = true, PurchaseExtraVaultCost = 120, PurchaseCoinType = CashShopCoinType.WCoinC, MaxVaultsPerAccount = 5, FileName = Path.Combine(this._dir, "vault.json") };
        var jewelCfg = new JewelBankConfiguration { AllowClearMasterSkills = true, ClearMasterCoins = 90, ClearMasterZen = 500, ClearMasterCoinType = CashShopCoinType.WCoinC, FileName = Path.Combine(this._dir, "jb.json") };

        var context = CreateGameContextWithProvider(hook.Provider, [
            new PlugInConfiguration { TypeId = typeof(MarketPlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(marketCfg) },
            new PlugInConfiguration { TypeId = typeof(ItemStackPlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(stackCfg) },
            new PlugInConfiguration { TypeId = typeof(MultiVaultPlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(vaultCfg) },
            new PlugInConfiguration { TypeId = typeof(JewelBankPlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(jewelCfg) },
        ]);

        var player = await CreateOnlinePlayerAsync(context, "p1", "Hero1", wCoinC: 1000, zen: 2000).ConfigureAwait(false);
        var masterSkillDef = player.PersistenceContext.CreateNew<Skill>();
        masterSkillDef.Number = 300;
        masterSkillDef.MasterDefinition = player.PersistenceContext.CreateNew<MasterSkillDefinition>();
        var learned = player.PersistenceContext.CreateNew<SkillEntry>();
        learned.Skill = masterSkillDef;
        learned.Level = 5;
        player.SelectedCharacter!.LearnedSkills.Add(learned);

        var seller = await CreateOnlinePlayerAsync(context, "p2", "Seller2", wCoinC: 10).ConfigureAwait(false);
        var marketUnknown = await CreateOnlinePlayerAsync(context, "p3", "Hero3", wCoinC: 1000, zen: 2000).ConfigureAwait(false);
        var stackUnknown = await CreateOnlinePlayerAsync(context, "p4", "Hero4", wCoinC: 1000, zen: 2000).ConfigureAwait(false);
        var vaultUnknown = await CreateOnlinePlayerAsync(context, "p5", "Hero5", wCoinC: 1000, zen: 2000).ConfigureAwait(false);
        var jewelUnknown = await CreateOnlinePlayerAsync(context, "p6", "Hero6", wCoinC: 1000, zen: 2000).ConfigureAwait(false);
        var learnedUnknown = jewelUnknown.PersistenceContext.CreateNew<SkillEntry>();
        learnedUnknown.Skill = masterSkillDef;
        learnedUnknown.Level = 5;
        jewelUnknown.SelectedCharacter!.LearnedSkills.Add(learnedUnknown);
        var storeUnknown = await CreateOnlinePlayerAsync(context, "p7", "Hero7", wCoinC: 1000, zen: 2000).ConfigureAwait(false);

        // (a) Pre-commit PersistenceConflictException rolls back cleanly on all 5 mutations.
        hook.ShouldThrowOnSave = true;
        hook.ExceptionFactory = () => new PersistenceConflictException(new InvalidOperationException("Simulated pre-commit conflict"));

        // 1) MarketPlugIn.PayAccessAsync
        await MarketPlugIn.Get(context)!.PayAccessAsync(player, seller: true).ConfigureAwait(false);
        Assert.That(player.Account!.WCoinC, Is.EqualTo(1000));
        Assert.That(MarketPlugIn.Get(context)!.GetEngine().HasAccess("p1"), Is.False);

        // 2) ItemStackPlugIn.UnlockAsync
        var stackRes = await ItemStackPlugIn.Get(context)!.UnlockAsync(player, "bless").ConfigureAwait(false);
        Assert.That(stackRes.Success, Is.False);
        Assert.That(player.Account.WCoinC, Is.EqualTo(1000));
        Assert.That(ItemStackRules.IsUnlocked("p1", "bless"), Is.False);

        // 3) MultiVaultPlugIn.BuyExtraVaultAsync
        var vaultRes = await MultiVaultPlugIn.Get(context)!.BuyExtraVaultAsync(player).ConfigureAwait(false);
        Assert.That(vaultRes.Success, Is.False);
        Assert.That(player.Account.WCoinC, Is.EqualTo(1000));
        Assert.That(MultiVaultPlugIn.Get(context)!.GetUnlockedVaultCount(player), Is.EqualTo(vaultCfg.DefaultVaultCount));

        // 4) JewelBankPlugIn.ClearMasterSkillsAsync
        await JewelBankPlugIn.Get(context)!.ClearMasterSkillsAsync(player).ConfigureAwait(false);
        Assert.That(player.Account.WCoinC, Is.EqualTo(1000));
        Assert.That(player.Money, Is.EqualTo(2000));
        Assert.That(player.SelectedCharacter.LearnedSkills.Count, Is.EqualTo(1));

        // 5) AccountCoinShopCurrencyExchange.TryPayAsync
        var exchange = new AccountCoinShopCurrencyExchange();
        var purchase = new ShopPurchase(player, seller, new ShopPrice(60, CoinType: CashShopCoinType.WCoinC), player.PersistenceContext);
        Assert.That(await exchange.TryPayAsync(purchase).ConfigureAwait(false), Is.EqualTo(ShopPaymentResult.Failed));
        Assert.That(player.Account.WCoinC, Is.EqualTo(1000));
        Assert.That(seller.Account!.WCoinC, Is.EqualTo(10));

        // (b) H2 fail-safe: unknown-outcome InvalidOperationException never refunds coins, queues refunds, or deletes receipts.
        // AccountCoinShopCurrencyExchange additionally catches it, disconnects the buyer without saving, keeps the pending sale, and returns Pending.
        hook.ExceptionFactory = null;

        Assert.ThrowsAsync<InvalidOperationException>(async () => await MarketPlugIn.Get(context)!.PayAccessAsync(marketUnknown, seller: true).ConfigureAwait(false));
        Assert.That(marketUnknown.Account!.WCoinC, Is.EqualTo(950));
        Assert.That(await marketUnknown.PersistenceContext.GetPendingCashShopCoinGrantsAsync(marketUnknown.Account.GetId()).ConfigureAwait(false), Is.Empty);
        Assert.That(await marketUnknown.PersistenceContext.GetLatestCashShopCoinGrantsAsync(marketUnknown.Account.GetId(), 10).ConfigureAwait(false), Has.Count.EqualTo(1));

        Assert.ThrowsAsync<InvalidOperationException>(async () => await ItemStackPlugIn.Get(context)!.UnlockAsync(stackUnknown, "bless").ConfigureAwait(false));
        Assert.That(stackUnknown.Account!.WCoinC, Is.EqualTo(920));
        Assert.That(await stackUnknown.PersistenceContext.GetPendingCashShopCoinGrantsAsync(stackUnknown.Account.GetId()).ConfigureAwait(false), Is.Empty);
        Assert.That(await stackUnknown.PersistenceContext.GetLatestCashShopCoinGrantsAsync(stackUnknown.Account.GetId(), 10).ConfigureAwait(false), Has.Count.EqualTo(1));

        Assert.ThrowsAsync<InvalidOperationException>(async () => await MultiVaultPlugIn.Get(context)!.BuyExtraVaultAsync(vaultUnknown).ConfigureAwait(false));
        Assert.That(vaultUnknown.Account!.WCoinC, Is.EqualTo(880));
        Assert.That(await vaultUnknown.PersistenceContext.GetPendingCashShopCoinGrantsAsync(vaultUnknown.Account.GetId()).ConfigureAwait(false), Is.Empty);
        Assert.That(await vaultUnknown.PersistenceContext.GetLatestCashShopCoinGrantsAsync(vaultUnknown.Account.GetId(), 10).ConfigureAwait(false), Has.Count.EqualTo(1));

        var jewelChar = jewelUnknown.SelectedCharacter!;
        hook.ExceptionFactory = () => new TimeoutException("Simulated lost commit acknowledgement.");
        await JewelBankPlugIn.Get(context)!.ClearMasterSkillsAsync(jewelUnknown).ConfigureAwait(false);
        hook.ExceptionFactory = null;
        Assert.That(jewelUnknown.SavesDisabled, Is.True);
        if (jewelUnknown.DisconnectWithoutSaveTask is not null)
        {
            await jewelUnknown.DisconnectWithoutSaveTask.ConfigureAwait(false);
        }

        Assert.That(jewelUnknown.Account!.WCoinC, Is.EqualTo(910));
        Assert.That(jewelChar.Inventory!.Money, Is.EqualTo(1500));
        Assert.That(jewelChar.LearnedSkills.Count, Is.Zero, "Master skills must not be restored on unknown save outcome.");
        Assert.That(await jewelUnknown.PersistenceContext.GetPendingCashShopCoinGrantsAsync(jewelUnknown.Account.GetId()).ConfigureAwait(false), Is.Empty);
        Assert.That(await jewelUnknown.PersistenceContext.GetLatestCashShopCoinGrantsAsync(jewelUnknown.Account.GetId(), 10).ConfigureAwait(false), Has.Count.EqualTo(1));

        var unknownPurchase = new ShopPurchase(storeUnknown, seller, new ShopPrice(60, CoinType: CashShopCoinType.WCoinC), storeUnknown.PersistenceContext);
        Assert.That(await exchange.TryPayAsync(unknownPurchase).ConfigureAwait(false), Is.EqualTo(ShopPaymentResult.Pending));
        Assert.That(storeUnknown.SavesDisabled, Is.True);
        if (storeUnknown.DisconnectWithoutSaveTask is not null)
        {
            await storeUnknown.DisconnectWithoutSaveTask.ConfigureAwait(false);
        }

        Assert.That(PlayerStorePendingSaleStore.ListAll().Any(p => p.OperationId == unknownPurchase.OperationId), Is.True);
        Assert.That(storeUnknown.Account!.WCoinC, Is.EqualTo(940));
        Assert.That(await storeUnknown.PersistenceContext.GetPendingCashShopCoinGrantsAsync(storeUnknown.Account.GetId()).ConfigureAwait(false), Is.Empty);
        Assert.That(await storeUnknown.PersistenceContext.GetLatestCashShopCoinGrantsAsync(storeUnknown.Account.GetId(), 10).ConfigureAwait(false), Has.Count.EqualTo(1));
    }

    /// <summary>Fix 4: Retrying <see cref="MultiVaultPlugIn.BuyExtraVaultAsync"/> on the same player after an unknown-outcome save failure fails closed without debiting coins a second time or creating a second receipt.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MultiVaultPlugIn_RetryAfterUnknownSaveOutcomeDoesNotDoubleChargeAsync()
    {
        var hook = new SaveFailHook();
        var vaultCfg = new MultiVaultConfiguration
        {
            Enabled = true,
            DefaultVaultCount = 2,
            MaxVaultsPerAccount = 5,
            PurchaseExtraVaultCost = 50,
            PurchaseCoinType = CashShopCoinType.WCoinC,
            FileName = Path.Combine(this._dir, "vault-retry.json"),
        };
        var context = CreateGameContextWithProvider(hook.Provider, [
            new PlugInConfiguration { TypeId = typeof(MultiVaultPlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(vaultCfg) },
        ]);
        var plugIn = MultiVaultPlugIn.Get(context)!;
        var player = await CreateOnlinePlayerAsync(context, "retryvault", "RetryVault", wCoinC: 200).ConfigureAwait(false);

        hook.ShouldThrowOnSave = true;
        Assert.ThrowsAsync<InvalidOperationException>(async () => await plugIn.BuyExtraVaultAsync(player).ConfigureAwait(false));
        Assert.That(player.Account!.WCoinC, Is.EqualTo(150));
        Assert.That(await player.PersistenceContext.GetLatestCashShopCoinGrantsAsync(player.Account.GetId(), 10).ConfigureAwait(false), Has.Count.EqualTo(1));

        // Retry before relog even when DB saves start succeeding again: must refuse without second debit or second receipt.
        hook.ShouldThrowOnSave = false;
        var (ok, _) = await plugIn.BuyExtraVaultAsync(player).ConfigureAwait(false);
        Assert.That(ok, Is.False);
        Assert.That(player.Account.WCoinC, Is.EqualTo(150), "Must not debit coins a second time before relog.");
        Assert.That(await player.PersistenceContext.GetLatestCashShopCoinGrantsAsync(player.Account.GetId(), 10).ConfigureAwait(false), Has.Count.EqualTo(1));
    }

    /// <summary>M4: GiftCode goods delivery persists an AssetOperation proof in the same DB save, keeps Owed on failure, and reconciles without duplicating items or Zen.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GiftCodesPlugIn_CommitsAssetOperationProofWithItemsAndZenAndReconcilesIdempotentlyAsync()
    {
        var giftFile = Path.Combine(this._dir, "gift.json");
        var store = GiftCodeStore.Open(giftFile);
        lock (store.Lock)
        {
            store.Data.Codes.Add(new GiftCodeDefinition
            {
                Id = "gc1",
                Code = "PROVEIT",
                Reward = new GiftCodeReward
                {
                    Zen = 5000,
                    Items = [new GiftCodeItem { Group = 14, Number = 13, Count = 2 }],
                },
            });
            store.CodesChanged();
        }

        var plugInCfg = new PlugInConfiguration { TypeId = typeof(GiftCodesPlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(new GiftCodesConfiguration { FileName = giftFile }) };
        var context = GameContextTestHelper.CreateGameContext([plugInCfg]);
        var bless = new BasicModel.ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1, IsActive = true };
        context.Configuration.Items.Add(bless);

        var player = await CreateOnlinePlayerAsync(context, "ann", "AnnHero", zen: 100).ConfigureAwait(false);
        var giftPlugIn = GiftCodesPlugIn.Get(context)!;

        // 1) Refused DB save keeps Owed intact and leaves bag/Zen untouched.
        giftPlugIn.CommitForTests = (_, _) => ValueTask.FromResult<AssetCommitStatus?>(AssetCommitStatus.Refused);
        var outcome = await giftPlugIn.RedeemAsync(player, "PROVEIT", fromWindow: true).ConfigureAwait(false);
        Assert.That(outcome?.Result, Is.EqualTo(GiftCodeResult.Ok));

        Assert.That(player.Money, Is.EqualTo(100));
        Assert.That(player.Inventory!.Items.Count(i => i.Definition == bless), Is.Zero);
        Assert.That(giftPlugIn.GetEngine().Owed(player.SelectedCharacter!.Id.ToString()), Has.Count.EqualTo(1));

        // 2) Successful commit writes items + Zen + AssetOperation proof in the same save and clears Owed.
        giftPlugIn.CommitForTests = null;
        await giftPlugIn.ClaimAsync(player).ConfigureAwait(false);

        Assert.That(player.Money, Is.EqualTo(5100));
        Assert.That(player.Inventory.Items.Count(i => i.Definition == bless), Is.EqualTo(2));
        Assert.That(giftPlugIn.GetEngine().Owed(player.SelectedCharacter.Id.ToString()), Is.Empty);

        var opId = EscrowContractsPlugIn.DeterministicOperationId("giftcode:goods:giftcode:gc1:a:ann:goods");
        using (var check = context.PersistenceContextProvider.CreateNewPlayerContext(context.Configuration))
        {
            Assert.That(await check.GetAssetOperationAsync(opId).ConfigureAwait(false), Is.Not.Null);
        }

        // 3) Simulate crash before hnmo-state.json flushed Owed removal: re-insert Owed and re-run ClaimAsync -> idempotent, zero duplicate items/Zen!
        giftPlugIn.GetEngine().ReturnOwed(player.SelectedCharacter.Id.ToString(), [
            new GiftCodeOwedReward
            {
                Reference = "giftcode:gc1:a:ann:goods",
                CodeId = "gc1",
                Code = "PROVEIT",
                Zen = 5000,
                IsGiftCode = true,
                Items = [new GiftCodeItem { Group = 14, Number = 13, Count = 2 }],
            },
        ]);
        await giftPlugIn.ClaimAsync(player).ConfigureAwait(false);

        Assert.That(player.Money, Is.EqualTo(5100), "Zen must not be duplicated on crash replay.");
        Assert.That(player.Inventory.Items.Count(i => i.Definition == bless), Is.EqualTo(2), "Items must not be duplicated on crash replay.");
        Assert.That(giftPlugIn.GetEngine().Owed(player.SelectedCharacter.Id.ToString()), Is.Empty);
    }

    /// <summary>Audit 5: GiftCodeRewards defers GiftItemRegistry writes until commit succeeds, uses a deterministic payload hash, and does not treat Conflict as Given.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GiftCodeRewards_CommitFailureLeavesNoOrphanedGiftTagAndUsesDeterministicPayloadHashAsync()
    {
        var countingStore = new CountingGiftItemStore();
        GiftItemRegistry.Configure(countingStore);
        try
        {
            var context = GameContextTestHelper.CreateGameContext([]);
            var bless = new BasicModel.ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1, IsActive = true };
            context.Configuration.Items.Add(bless);
            var player = await CreateOnlinePlayerAsync(context, "giftp", "GiftHero", zen: 100).ConfigureAwait(false);
            var reward = new GiftCodeOwedReward
            {
                Reference = "giftcode:det1:a:giftp:goods",
                CodeId = "det1",
                Code = "DETCODE",
                Zen = 2500,
                IsGiftCode = true,
                Bound = true,
                Items = [new GiftCodeItem { Group = 14, Number = 13, Count = 1 }],
            };

            string? hash1 = null;
            var refused = await GiftCodeRewards.GiveGoodsOnceAsync(player, reward, (_, req) =>
            {
                hash1 = req.PayloadHash;
                return ValueTask.FromResult<AssetCommitStatus?>(AssetCommitStatus.Refused);
            }).ConfigureAwait(false);
            Assert.That(refused, Is.EqualTo(GiveOutcome.NotGiven));
            Assert.That(countingStore.UpsertCount, Is.EqualTo(0));
            Assert.That(player.Money, Is.EqualTo(100));
            Assert.That(player.Inventory!.Items.Count(i => i.Definition == bless), Is.Zero);

            string? hash2 = null;
            var conflict = await GiftCodeRewards.GiveGoodsOnceAsync(player, reward, (_, req) =>
            {
                hash2 = req.PayloadHash;
                return ValueTask.FromResult<AssetCommitStatus?>(AssetCommitStatus.Conflict);
            }).ConfigureAwait(false);
            Assert.That(conflict, Is.EqualTo(GiveOutcome.NotGiven));
            Assert.That(hash2, Is.EqualTo(hash1));
            Assert.That(countingStore.UpsertCount, Is.EqualTo(0));
            Assert.That(player.Money, Is.EqualTo(100));
            Assert.That(player.Inventory.Items.Count(i => i.Definition == bless), Is.Zero);

            var committed = await GiftCodeRewards.GiveGoodsOnceAsync(player, reward, async (p, req) =>
            {
                Assert.That(req.PayloadHash, Is.EqualTo(hash1));
                return await p.PersistenceContext.SaveChangesWithAssetOperationAsync(req).ConfigureAwait(false);
            }).ConfigureAwait(false);
            Assert.That(committed, Is.EqualTo(GiveOutcome.Given));
            Assert.That(countingStore.UpsertCount, Is.EqualTo(1));
            var item = player.Inventory.Items.Single(i => i.Definition == bless);
            Assert.That(GiftItemRegistry.IsBound(item.Serial), Is.True);
        }
        finally
        {
            GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>Audit 6: MarketReconciler logs an error and marks the retry attempt on CoinGrantResult.Invalid.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarketReconciler_InvalidCoinPayoutLogsAndMarksAttemptAsync()
    {
        var stateFile = Path.Combine(this._dir, "mkt-invalid.json");
        var cfg = new MarketConfiguration { FileName = stateFile, AllowWCoinC = true };
        var context = GameContextTestHelper.CreateGameContext([]);
        var engine = new MarketEngine(cfg, MarketStore.Open(stateFile), enabled: true);
        engine.Store.Mutate(d =>
        {
            d.PendingCoinPayouts.Add(new MarketPendingCoinPayout
            {
                Id = "coin:invalid1",
                ListingId = "invalid1",
                SellerLogin = "seller1",
                CoinType = CashShopCoinType.WCoinC,
                NetAmount = 0,
                GrantReference = "market:invalid1",
                CreatedAtUtc = DateTime.UtcNow,
            });
            return (true, true);
        });

        var logger = new CapturingLogger();
        var completed = await MarketReconciler.ReconcileCoinPayoutsInGameAsync(engine, context, logger).ConfigureAwait(false);

        Assert.That(completed, Is.EqualTo(0));
        var payout = engine.PeekPendingCoinPayouts().Single();
        Assert.That(payout.Attempts, Is.EqualTo(1));
        Assert.That(payout.LastError, Is.EqualTo(nameof(HNMO.GameLogic.PlugIns.Missions.CoinGrantResult.Invalid)));
        Assert.That(logger.ErrorMessages, Is.Not.Empty);
    }

    private sealed class CountingGiftItemStore : IGiftItemStore
    {
        private readonly Dictionary<Guid, GiftItemTag> _tags = [];

        public int UpsertCount { get; private set; }

        public void Upsert(GiftItemTag tag)
        {
            this.UpsertCount++;
            this._tags[tag.Serial] = tag;
        }

        public GiftItemTag? TryGet(Guid serial) => this._tags.GetValueOrDefault(serial);
    }

    private sealed class CapturingLogger : Microsoft.Extensions.Logging.ILogger
    {
        public List<string> ErrorMessages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= Microsoft.Extensions.Logging.LogLevel.Error)
            {
                this.ErrorMessages.Add(formatter(state, exception));
            }
        }
    }

    private static IGameContext CreateGameContextWithProvider(IPersistenceContextProvider provider, IEnumerable<PlugInConfiguration> configs)
    {
        var setup = provider.CreateNewContext();
        var gameConfig = setup.CreateNew<BasicModel.GameConfiguration>();
        var mapDef = setup.CreateNew<BasicModel.GameMapDefinition>();
        mapDef.Number = 0;
        mapDef.TerrainData = new byte[ushort.MaxValue + 3];
        gameConfig.Maps.Add(mapDef);
        gameConfig.MaximumPartySize = 5;
        gameConfig.RecoveryInterval = int.MaxValue;
        gameConfig.MaximumInventoryMoney = int.MaxValue;
        gameConfig.ItemDropDuration = TimeSpan.FromMinutes(1);

        var mapInitializer = new MapInitializer(gameConfig, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugInManager = new PlugInManager(configs.ToList(), new NullLoggerFactory(), null, null);
        var gameContext = new GameContext(gameConfig, provider, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        return gameContext;
    }

    private static async Task<Player> CreateOnlinePlayerAsync(IGameContext context, string login, string charName, int wCoinC = 0, int zen = 0)
    {
        var charId = Guid.NewGuid();
        var player = await PlayerTestHelper.CreatePlayerAsync(context, charId).ConfigureAwait(false);
        var account = player.PersistenceContext.CreateNew<Account>();
        account.LoginName = login;
        account.WCoinC = wCoinC;
        await player.SetAccountAsync(account).ConfigureAwait(false);
        player.SelectedCharacter!.Id = charId;
        player.SelectedCharacter.Name = charName;
        if (zen > 0)
        {
            player.TryAddMoney(zen);
        }

        await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);
        return player;
    }

    private sealed class SaveFailHook
    {
        private readonly InMemoryPersistenceContextProvider _inner = new();

        public SaveFailHook()
        {
            this.Provider = SaveFailProviderProxy.Wrap(this._inner, () => this.ShouldThrowOnSave, () => this.ExceptionFactory?.Invoke());
        }

        public bool ShouldThrowOnSave { get; set; }

        public Func<Exception>? ExceptionFactory { get; set; }

        public IPersistenceContextProvider Provider { get; }
    }

    /// <summary>Proxy intercepting <see cref="IPersistenceContextProvider.CreateNewPlayerContext"/>.</summary>
    public class SaveFailProviderProxy : System.Reflection.DispatchProxy
    {
        private IPersistenceContextProvider _inner = null!;
        private Func<bool> _shouldThrow = null!;
        private Func<Exception?> _exceptionFactory = null!;

        /// <summary>Wraps an <see cref="IPersistenceContextProvider"/>.</summary>
        public static IPersistenceContextProvider Wrap(IPersistenceContextProvider inner, Func<bool> shouldThrow, Func<Exception?>? exceptionFactory = null)
        {
            var proxy = Create<IPersistenceContextProvider, SaveFailProviderProxy>();
            var self = (SaveFailProviderProxy)(object)proxy;
            self._inner = inner;
            self._shouldThrow = shouldThrow;
            self._exceptionFactory = exceptionFactory ?? (() => null);
            return proxy;
        }

        /// <inheritdoc />
        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            try
            {
                var result = targetMethod!.Invoke(this._inner, args);
                if (targetMethod.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext) && result is IPlayerContext playerCtx)
                {
                    return SaveFailProxy.Wrap(playerCtx, this._shouldThrow, this._exceptionFactory);
                }

                return result;
            }
            catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is not null)
            {
                throw ex.InnerException;
            }
        }
    }

    /// <summary>Proxy intercepting persistence save calls to simulate DB save exceptions.</summary>
    public class SaveFailProxy : System.Reflection.DispatchProxy
    {
        private IPlayerContext _inner = null!;
        private Func<bool> _shouldThrow = null!;
        private Func<Exception?> _exceptionFactory = null!;

        /// <summary>Wraps an <see cref="IPlayerContext"/> with simulated save failures.</summary>
        public static IPlayerContext Wrap(IPlayerContext inner, Func<bool> shouldThrow, Func<Exception?>? exceptionFactory = null)
        {
            var proxy = Create<IPlayerContext, SaveFailProxy>();
            var self = (SaveFailProxy)(object)proxy;
            self._inner = inner;
            self._shouldThrow = shouldThrow;
            self._exceptionFactory = exceptionFactory ?? (() => null);
            return proxy;
        }

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IContext.SaveChangesAsync) && this._shouldThrow())
            {
                throw this._exceptionFactory() ?? new InvalidOperationException("Simulated DB save failure");
            }

            if (targetMethod?.Name == nameof(IPlayerContext.SaveChangesWithAssetOperationAsync) && this._shouldThrow())
            {
                throw this._exceptionFactory() ?? new InvalidOperationException("Simulated DB asset save failure");
            }

            try
            {
                return targetMethod!.Invoke(this._inner, args);
            }
            catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is not null)
            {
                throw ex.InnerException;
            }
        }
    }
}
